#Requires -Version 5.1
<#
.SYNOPSIS
Imports a protected local business-data package into the owned server deployment.
.NOTES
Run on the destination server as Administrator. The transfer tool backs up all six
PostgreSQL databases and MongoDB before importing. Existing server administrator,
login sessions, operational message queues, and unrelated IIS applications remain
under their original server configuration. Cross-database commit progress is recorded
in the private backup directory; any failure requires inspection before retrying.
#>
[CmdletBinding(SupportsShouldProcess=$true)]
param(
    [Parameter(Mandatory=$true)][string]$PackagePath,
    [ValidatePattern('^[A-Za-z][A-Za-z0-9-]{0,59}$')][string]$SitePrefix='CareAcademy-Services',
    [string]$BackupRoot='C:\ProgramData\CareAcademy\data-transfer-backups'
)
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
function Assert-NoLinks([string]$Path){
    $cursor=[IO.Path]::GetFullPath($Path)
    while($cursor){
        if((Test-Path -LiteralPath $cursor) -and ((Get-Item -LiteralPath $cursor -Force).Attributes -band [IO.FileAttributes]::ReparsePoint)){throw 'Transfer paths cannot contain links or junctions.'}
        $parent=[IO.Directory]::GetParent($cursor);$cursor=if($parent){$parent.FullName}else{$null}
    }
}
function Get-ReadOnlySha256([string]$Path){
    $stream=$null;$algorithm=$null
    try{
        # Get-FileHash can inherit WhatIf from this wrapper in Windows PowerShell.
        # Direct read-only .NET APIs always calculate the validation hash.
        $stream=[IO.File]::OpenRead($Path)
        $algorithm=[Security.Cryptography.SHA256]::Create()
        return ([BitConverter]::ToString($algorithm.ComputeHash($stream))).Replace('-','')
    }finally{
        if($algorithm){$algorithm.Dispose()}
        if($stream){$stream.Dispose()}
    }
}
function Protect-TransferDirectory([string]$Path){
    Assert-NoLinks $Path
    [IO.Directory]::CreateDirectory($Path)|Out-Null
    $acl=New-Object Security.AccessControl.DirectorySecurity
    $acl.SetAccessRuleProtection($true,$false)
    foreach($sid in @('S-1-5-18','S-1-5-32-544',[Security.Principal.WindowsIdentity]::GetCurrent().User.Value)|Select-Object -Unique){
        $acl.AddAccessRule([Security.AccessControl.FileSystemAccessRule]::new([Security.Principal.SecurityIdentifier]::new($sid),'FullControl','ContainerInherit,ObjectInherit','None','Allow'))
    }
    Set-Acl -LiteralPath $Path -AclObject $acl
}
if(-not [Environment]::Is64BitProcess -or -not([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)){throw 'Use 64-bit Administrator PowerShell on the target server.'}
$PackagePath=[IO.Path]::GetFullPath($PackagePath).TrimEnd('\')
$BackupRoot=[IO.Path]::GetFullPath($BackupRoot).TrimEnd('\')
foreach($path in @($PackagePath,$BackupRoot)){Assert-NoLinks $path}
if($BackupRoot -eq [IO.Path]::GetPathRoot($BackupRoot).TrimEnd('\')){throw 'Choose a dedicated private backup directory.'}
$tool=Join-Path $PackagePath 'Coaching.DemoTransfer.exe'
foreach($file in @($tool,(Join-Path $PackagePath 'business-data.json'),(Join-Path $PackagePath 'manifest.json'))){Assert-NoLinks $file;if(-not(Test-Path -LiteralPath $file -PathType Leaf)){throw 'The transfer package is incomplete.'}}
try{$manifest=[IO.File]::ReadAllText((Join-Path $PackagePath 'manifest.json'))|ConvertFrom-Json}catch{throw 'The transfer manifest is invalid.'}
$expectedHash=[string]$manifest.sha256
if($expectedHash -notmatch '^[A-Fa-f0-9]{64}$' -or (Get-ReadOnlySha256 (Join-Path $PackagePath 'business-data.json')) -cne $expectedHash.ToUpperInvariant()){throw 'The transferred business data does not match its manifest.'}
Add-Type -Path (Join-Path $env:SystemRoot 'System32\inetsrv\Microsoft.Web.Administration.dll')
$manager=New-Object Microsoft.Web.Administration.ServerManager
$entries=@();$changed=$false;$importStarted=$false;$importSucceeded=$false
try{
    foreach($name in @('Gateway','Identity','Academic','Students','Attendance','Devices','Accounts','Exams','Web')){
        $siteName=$SitePrefix+'-'+$name
        $site=$manager.Sites[$siteName];$pool=$manager.ApplicationPools[$siteName]
        if(-not $site -or -not $pool){throw 'Finish the owned IIS deployment and administrator setup before importing data.'}
        if($site.Applications.Count -ne 1 -or $site.Applications['/'].ApplicationPoolName -ne $siteName){throw 'An application has unexpected pool ownership.'}
        foreach($otherSite in $manager.Sites){foreach($application in $otherSite.Applications){if($application.ApplicationPoolName -eq $siteName -and $otherSite.Name -ne $siteName){throw 'A transfer pool is shared with another application.'}}}
        $physical=[IO.Path]::GetFullPath([Environment]::ExpandEnvironmentVariables([string]$site.Applications['/'].VirtualDirectories['/'].PhysicalPath)).TrimEnd('\')
        Assert-NoLinks $physical
        $root=[IO.Directory]::GetParent($physical).FullName
        $ownerPath=Join-Path $root 'deployment-owner.json';Assert-NoLinks $ownerPath
        try{$owner=[IO.File]::ReadAllText($ownerPath)|ConvertFrom-Json}catch{throw 'The deployed release has no valid ownership marker.'}
        if($owner.schemaVersion -ne 1 -or $owner.sitePrefix -cne $SitePrefix){throw 'The deployed release belongs to another installer.'}
        if($entries.Count -and $root -ine $entries[0].Root){throw 'The nine applications must use one verified release.'}
        $entries += [pscustomobject]@{Name=$name;SiteName=$siteName;Root=$root;SiteStarted=([string]$site.State -eq 'Started');PoolStarted=([string]$pool.State -eq 'Started');Binding=$site.Bindings[0].BindingInformation;Protocol=$site.Bindings[0].Protocol}
    }
    if(-not $PSCmdlet.ShouldProcess($entries[0].Root,'Briefly stop the owned applications, back up databases, import local test records, then restart and verify')){return}
    Protect-TransferDirectory $PackagePath
    Protect-TransferDirectory $BackupRoot
    $backupSet=Join-Path $BackupRoot ([string]$manifest.PackageId)
    Protect-TransferDirectory $backupSet
    [IO.File]::WriteAllText((Join-Path $backupSet 'iis-start-state.json'),($entries|ConvertTo-Json -Depth 5),[Text.UTF8Encoding]::new($false))
    $changed=$true
    foreach($entry in $entries){$site=$manager.Sites[$entry.SiteName];if([string]$site.State -eq 'Started'){$site.Stop()|Out-Null}}
    foreach($entry in $entries){
        $pool=$manager.ApplicationPools[$entry.SiteName]
        if([string]$pool.State -eq 'Started'){$pool.Stop()|Out-Null}
        for($attempt=0;$attempt -lt 80 -and [string]$pool.State -ne 'Stopped';$attempt++){Start-Sleep -Milliseconds 250}
        if([string]$pool.State -ne 'Stopped'){throw 'An owned pool did not stop; import was not started.'}
    }
    $importStarted=$true
    & $tool import --config-root $entries[0].Root --package-root $PackagePath --backup-root $backupSet --apply
    if($LASTEXITCODE -ne 0){throw 'The transfer stopped. Inspect its protected status report and backups before retrying; affected applications remain stopped.'}
    $importSucceeded=$true
    foreach($name in @('Identity','Attendance','Academic','Students','Devices','Accounts','Exams','Gateway','Web')){
        $entry=@($entries|Where-Object Name -eq $name)[0]
        if($entry.PoolStarted){$manager.ApplicationPools[$entry.SiteName].Start()|Out-Null}
        if($entry.SiteStarted){$manager.Sites[$entry.SiteName].Start()|Out-Null}
        if(-not $entry.SiteStarted -or -not $entry.PoolStarted){continue}
        $binding=$manager.Sites[$entry.SiteName].Bindings[0]
        $hostAddress=$binding.EndPoint.Address.ToString();if($hostAddress -eq '0.0.0.0'){$hostAddress='127.0.0.1'}
        $path=if($name -eq 'Web'){'/'}else{'/health'}
        $uri=$binding.Protocol+'://'+$hostAddress+':'+$binding.EndPoint.Port+$path
        $healthy=$false
        for($attempt=0;$attempt -lt 30;$attempt++){try{$response=Invoke-WebRequest -Uri $uri -UseBasicParsing -TimeoutSec 10;if($response.StatusCode -eq 200){$healthy=$true;break}}catch{};Start-Sleep -Milliseconds 500}
        if(-not $healthy){throw ('Data was imported, but '+$name+' needs startup inspection.')}
        Write-Host ($name+' is healthy after data transfer.')
    }
    Write-Host ('Local dummy data transferred. Protected backups and counts: '+$backupSet)
}finally{
    if($changed -and -not $importStarted){
        foreach($entry in $entries){if($entry.PoolStarted){$manager.ApplicationPools[$entry.SiteName].Start()|Out-Null};if($entry.SiteStarted){$manager.Sites[$entry.SiteName].Start()|Out-Null}}
    }
    $manager.Dispose()
}
