#Requires -Version 5.1
<#
.SYNOPSIS
Restores only the originally started applications after an interrupted data transfer.
.NOTES
Checks the original nine owned IIS applications before starting anything. Preserves
the original protected start-state bytes and leaves originally stopped items alone.
#>
[CmdletBinding(SupportsShouldProcess=$true)]
param(
    [string]$PackagePath='C:\ProgramData\CareAcademy\data-transfer\CareAcademy-DummyData-20261207-01',
    [ValidatePattern('^[A-Za-z][A-Za-z0-9-]{0,59}$')][string]$SitePrefix='CareAcademy-Services',
    [string]$BackupRoot='C:\ProgramData\CareAcademy\data-transfer-backups'
)
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
$manager=$null
function Assert-NoLinks([string]$Path){
    $cursor=[IO.Path]::GetFullPath($Path)
    while($cursor){
        if((Test-Path -LiteralPath $cursor) -and ((Get-Item -LiteralPath $cursor -Force).Attributes -band [IO.FileAttributes]::ReparsePoint)){throw 'Recovery paths cannot contain links or junctions.'}
        $parent=[IO.Directory]::GetParent($cursor);$cursor=if($parent){$parent.FullName}else{$null}
    }
}
function Read-PrivateJson([string]$Path){
    Assert-NoLinks $Path
    try{return ([IO.File]::ReadAllText($Path)|ConvertFrom-Json)}catch{throw 'A required protected recovery file is missing or invalid.'}
}
if(-not [Environment]::Is64BitProcess -or -not([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)){throw 'Use 64-bit Administrator PowerShell on the target server.'}
$PackagePath=[IO.Path]::GetFullPath($PackagePath).TrimEnd('\')
$BackupRoot=[IO.Path]::GetFullPath($BackupRoot).TrimEnd('\')
foreach($path in @($PackagePath,$BackupRoot)){Assert-NoLinks $path}
$manifest=Read-PrivateJson (Join-Path $PackagePath 'manifest.json')
$packageId=[guid]$manifest.PackageId
if($packageId -eq [guid]::Empty){throw 'The package identifier is invalid.'}
$backupSet=Join-Path $BackupRoot $packageId.ToString('D')
$statePath=Join-Path $backupSet 'iis-start-state.json'
$originalPath=Join-Path $backupSet 'iis-start-state.original.json'
Assert-NoLinks $originalPath
$readPath=if([IO.File]::Exists($originalPath)){$originalPath}else{$statePath}
$entries=@(Read-PrivateJson $readPath)
$names=@('Gateway','Identity','Academic','Students','Attendance','Devices','Accounts','Exams','Web')
if($entries.Count -ne 9 -or @(Compare-Object -ReferenceObject $names -DifferenceObject @($entries|ForEach-Object{[string]$_.Name}) -CaseSensitive).Count){throw 'The protected start-state must contain exactly the nine expected applications.'}
Add-Type -Path (Join-Path $env:SystemRoot 'System32\inetsrv\Microsoft.Web.Administration.dll')
$manager=New-Object Microsoft.Web.Administration.ServerManager
try{
    $releaseRoot=$null
    foreach($entry in $entries){
        if($entry.SiteStarted -isnot [bool] -or $entry.PoolStarted -isnot [bool]){throw 'The protected start-state contains invalid state flags.'}
        $siteName=$SitePrefix+'-'+[string]$entry.Name
        if([string]$entry.SiteName -cne $siteName){throw 'A saved application name does not match its owner.'}
        $site=$manager.Sites[$siteName];$pool=$manager.ApplicationPools[$siteName]
        if(-not $site -or -not $pool -or $site.Applications.Count -ne 1 -or $site.Applications['/'].VirtualDirectories.Count -ne 1 -or $site.Applications['/'].ApplicationPoolName -ine $siteName){throw 'An owned application has an unexpected IIS configuration.'}
        foreach($other in $manager.Sites){foreach($application in $other.Applications){if($application.ApplicationPoolName -ieq $siteName -and $other.Name -ine $siteName){throw 'An owned pool is shared with another application.'}}}
        $physical=[IO.Path]::GetFullPath([Environment]::ExpandEnvironmentVariables([string]$site.Applications['/'].VirtualDirectories['/'].PhysicalPath)).TrimEnd('\')
        Assert-NoLinks $physical
        $folder=if($entry.Name -ceq 'Web'){'frontend'}else{([string]$entry.Name).ToLowerInvariant()}
        $root=[IO.Directory]::GetParent($physical).FullName
        $savedRoot=[IO.Path]::GetFullPath([string]$entry.Root).TrimEnd('\');Assert-NoLinks $savedRoot
        if([IO.Path]::GetFileName($physical) -cne $folder -or $root -ine $savedRoot -or ($releaseRoot -and $root -ine $releaseRoot)){throw 'An application no longer uses the original shared release.'}
        $owner=Read-PrivateJson (Join-Path $root 'deployment-owner.json')
        if($owner.schemaVersion -ne 1 -or $owner.sitePrefix -cne $SitePrefix){throw 'The release ownership marker does not match this deployment.'}
        $releaseRoot=$root
    }
    if(-not $PSCmdlet.ShouldProcess('the nine verified owned applications','Preserve the original start-state and restore only originally started pools and sites')){return}
    if(-not [IO.File]::Exists($originalPath)){
        # CreateNew keeps the first recovery snapshot immutable across later attempts.
        $bytes=[IO.File]::ReadAllBytes($statePath)
        $output=[IO.File]::Open($originalPath,[IO.FileMode]::CreateNew,[IO.FileAccess]::Write,[IO.FileShare]::None)
        try{$output.Write($bytes,0,$bytes.Length)}finally{$output.Dispose()}
    }
    foreach($name in @('Identity','Attendance','Academic','Students','Devices','Accounts','Exams','Gateway','Web')){
        $entry=@($entries|Where-Object Name -CEQ $name)[0]
        $pool=$manager.ApplicationPools[[string]$entry.SiteName];$site=$manager.Sites[[string]$entry.SiteName]
        if($entry.PoolStarted -and [string]$pool.State -ne 'Started'){$pool.Start()|Out-Null}
        if($entry.PoolStarted){
            for($attempt=0;$attempt -lt 80 -and [string]$pool.State -ne 'Started';$attempt++){Start-Sleep -Milliseconds 250}
            if([string]$pool.State -ne 'Started'){throw ('An originally started pool did not start: '+$name)}
        }
        if($entry.SiteStarted -and [string]$site.State -ne 'Started'){$site.Start()|Out-Null}
        if($entry.SiteStarted -and [string]$site.State -ne 'Started'){throw ('An originally started site did not start: '+$name)}
    }
    $states=foreach($entry in $entries){
        [pscustomobject]@{Service=[string]$entry.Name;OriginallyStartedSite=[bool]$entry.SiteStarted;OriginallyStartedPool=[bool]$entry.PoolStarted;Site=[string]$manager.Sites[[string]$entry.SiteName].State;Pool=[string]$manager.ApplicationPools[[string]$entry.SiteName].State}
    }
    $states|Format-Table -AutoSize|Out-String -Width 140|Write-Host
    Write-Host 'Restored the originally started owned applications. The original protected start-state was preserved.'
}finally{
    if($manager){$manager.Dispose()}
}
