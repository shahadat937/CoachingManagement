#Requires -Version 5.1
<#
.SYNOPSIS
Verifies a completed business-data transfer using read-only PostgreSQL counts.
.NOTES
Prints only service/table names, counts, and owned IIS states. It does not change
records, restart applications, or display connection settings or administrator data.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory=$true)][string]$PackagePath,
    [ValidatePattern('^[A-Za-z][A-Za-z0-9-]{0,59}$')][string]$SitePrefix='CareAcademy-Services',
    [string]$BackupRoot='C:\ProgramData\CareAcademy\data-transfer-backups'
)
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
$phase='initial validation'
$manager=$null
$layout=[ordered]@{
    academic=@('AcademicClasses','Subjects','AcademicBatches','BatchRoutineSlots')
    students=@('Students','StudentPhotos')
    attendance=@('Students','Sessions','Records')
    accounts=@('LedgerHeads','StaffMembers','StaffPayrolls','StaffPayrollPayments','TeacherClassAssignments','TeacherBatchAssignments','TeacherClassSessions','FeeInvoices','FeePayments','ExpenseVouchers','LedgerOpenings','OrgChartState','OrgPositions','OrgChartChanges')
    exams=@('Exams','ExamResults')
    identity=@('AccessRoles','AppUsers','UserNotifications','AuditLogs')
}
function Assert-NoLinks([string]$Path){
    $cursor=[IO.Path]::GetFullPath($Path)
    while($cursor){
        if((Test-Path -LiteralPath $cursor) -and ((Get-Item -LiteralPath $cursor -Force).Attributes -band [IO.FileAttributes]::ReparsePoint)){throw 'A verification path contains a link or junction.'}
        $parent=[IO.Directory]::GetParent($cursor);$cursor=if($parent){$parent.FullName}else{$null}
    }
}
function Assert-Names($Actual,$Expected){
    $actualNames=@($Actual);$expectedNames=@($Expected)
    if($actualNames.Count -ne $expectedNames.Count -or @(Compare-Object -ReferenceObject $expectedNames -DifferenceObject $actualNames -CaseSensitive).Count){throw 'Unexpected service or table set in the transfer reports.'}
}
function Read-PrivateJson([string]$Path){
    Assert-NoLinks $Path
    if(-not(Test-Path -LiteralPath $Path -PathType Leaf)){throw 'A required private verification file is missing.'}
    try{return ([IO.File]::ReadAllText($Path)|ConvertFrom-Json)}catch{throw 'A private verification file is invalid.'}
}
function Get-CountValue($Value){
    if($null -eq $Value -or [string]$Value -notmatch '^\d+$'){throw 'A transfer report contains an invalid count.'}
    return [long]$Value
}
function Get-ReadOnlyCounts([string]$Service,[string]$ReleaseRoot,[string[]]$Tables,[string]$Psql){
    $saved=@{}
    foreach($key in @('PGPASSWORD','PGOPTIONS','PGCONNECT_TIMEOUT','PGCLIENTENCODING')){$saved[$key]=[Environment]::GetEnvironmentVariable($key,'Process')}
    try{
        $settings=Read-PrivateJson (Join-Path (Join-Path $ReleaseRoot $Service) 'appsettings.json')
        $builder=New-Object System.Data.Common.DbConnectionStringBuilder
        # Calling the CLR setter avoids creating a literal dictionary key in Windows PowerShell.
        $builder.set_ConnectionString([string]$settings.ConnectionStrings.Default)
        $database=[string]$builder['Database'];$hostAddress=[string]$builder['Host']
        if($hostAddress -cnotin @('localhost','127.0.0.1','::1') -or $database -cne ($Service+'_db')){throw 'Only the dedicated local application databases can be verified.'}
        $username=if($builder.ContainsKey('Username')){[string]$builder['Username']}elseif($builder.ContainsKey('User ID')){[string]$builder['User ID']}else{throw 'A database user is missing.'}
        $port=if($builder.ContainsKey('Port')){[int]$builder['Port']}else{5432}
        $env:PGPASSWORD=[string]$builder['Password']
        $env:PGOPTIONS='-c default_transaction_read_only=on -c statement_timeout=30000 -c client_min_messages=warning'
        $env:PGCONNECT_TIMEOUT='10';$env:PGCLIENTENCODING='UTF8'
        $fields=@($Tables|ForEach-Object{"'"+$_+"',(SELECT count(*) FROM public.`""+$_+"`")"}) -join ','
        $admin=if($Service -ceq 'identity'){'(SELECT count(*) FROM public."AppUsers" WHERE "IsActive" AND ("Role"=''Admin'' OR "BaseRole"=''Admin''))'}else{'NULL'}
        $sql="SELECT json_build_object('readOnly',current_setting('transaction_read_only')='on','counts',json_build_object("+$fields+"),'activeAdministrators',"+$admin+");"
        $arguments=@('-X','-w','-q','-A','-t','-v','ON_ERROR_STOP=1','-P','pager=off','-h',$hostAddress,'-p',[string]$port,'-U',$username,'-d',$database)
        # SQL goes through stdin; quoted identifiers survive Windows PowerShell native argument handling.
        $lines=@($sql|& $Psql @arguments 2>$null)
        if($LASTEXITCODE -ne 0){throw 'The read-only database query failed.'}
        $result=($lines -join [Environment]::NewLine)|ConvertFrom-Json
        if($result.readOnly -ne $true){throw 'The database did not confirm read-only mode.'}
        return $result
    }catch{throw ('Read-only PostgreSQL count verification failed for '+$Service+'. No connection settings or row data were displayed.')}
    finally{
        foreach($key in $saved.Keys){[Environment]::SetEnvironmentVariable($key,$saved[$key],'Process')}
    }
}
try{
    if(-not [Environment]::Is64BitProcess -or -not([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)){throw 'Use 64-bit Administrator PowerShell on the target server.'}
    $PackagePath=[IO.Path]::GetFullPath($PackagePath).TrimEnd('\')
    $BackupRoot=[IO.Path]::GetFullPath($BackupRoot).TrimEnd('\')
    foreach($path in @($PackagePath,$BackupRoot)){Assert-NoLinks $path}
    $manifest=Read-PrivateJson (Join-Path $PackagePath 'manifest.json')
    $packageId=[guid]$manifest.PackageId
    if($packageId -eq [guid]::Empty){throw 'The package identifier is invalid.'}
    $payload=Join-Path $PackagePath 'business-data.json';Assert-NoLinks $payload
    $expectedHash=[string]$manifest.sha256
    if($expectedHash -notmatch '^[A-Fa-f0-9]{64}$' -or (Get-FileHash -LiteralPath $payload -Algorithm SHA256).Hash -cne $expectedHash.ToUpperInvariant()){throw 'The package manifest does not match its business-data file.'}
    $backupSet=Join-Path $BackupRoot $packageId.ToString('D')
    $status=Read-PrivateJson (Join-Path $backupSet 'transfer-status.json')
    if($status.phase -cne 'Complete' -or [guid]$status.details.PackageId -ne $packageId -or $status.details.serverAdministratorPreserved -ne $true){throw 'The transfer does not have a successful final status.'}
    Assert-Names @($status.details.committedDatabases) @($layout.Keys)
    Assert-Names @($status.details.postgres.PSObject.Properties.Name) @($layout.Keys)
    Assert-Names @($manifest.tables.PSObject.Properties.Name) @($layout.Keys)
    $phase='owned IIS discovery'
    Add-Type -Path (Join-Path $env:SystemRoot 'System32\inetsrv\Microsoft.Web.Administration.dll')
    $manager=New-Object Microsoft.Web.Administration.ServerManager
    $releaseRoot=$null;$iis=@()
    foreach($name in @('Gateway','Identity','Academic','Students','Attendance','Devices','Accounts','Exams','Web')){
        $siteName=$SitePrefix+'-'+$name
        $site=$manager.Sites[$siteName];$pool=$manager.ApplicationPools[$siteName]
        if(-not $site -or -not $pool -or $site.Applications.Count -ne 1 -or $site.Applications['/'].VirtualDirectories.Count -ne 1 -or $site.Applications['/'].ApplicationPoolName -cne $siteName){throw 'An owned application has an unexpected IIS configuration.'}
        foreach($other in $manager.Sites){foreach($application in $other.Applications){if($application.ApplicationPoolName -ceq $siteName -and $other.Name -cne $siteName){throw 'An owned pool is shared with another application.'}}}
        $physical=[IO.Path]::GetFullPath([Environment]::ExpandEnvironmentVariables([string]$site.Applications['/'].VirtualDirectories['/'].PhysicalPath)).TrimEnd('\')
        Assert-NoLinks $physical
        $root=[IO.Directory]::GetParent($physical).FullName
        $owner=Read-PrivateJson (Join-Path $root 'deployment-owner.json')
        if($owner.schemaVersion -ne 1 -or $owner.sitePrefix -cne $SitePrefix -or ($releaseRoot -and $root -ine $releaseRoot)){throw 'The applications do not share one verified owned release.'}
        $releaseRoot=$root
        $iis += [pscustomobject]@{Service=$name;Site=[string]$site.State;Pool=[string]$pool.State}
    }
    $phase='PostgreSQL client discovery'
    $postgresRoot=Join-Path $env:ProgramFiles 'PostgreSQL';Assert-NoLinks $postgresRoot
    $clients=@(Get-ChildItem -LiteralPath $postgresRoot -Directory|Where-Object Name -Match '^\d+(\.\d+)*$'|Sort-Object @{Expression={[int]($_.Name.Split('.')[0])};Descending=$true}|ForEach-Object{Join-Path $_.FullName 'bin\psql.exe'}|Where-Object{Test-Path -LiteralPath $_ -PathType Leaf})
    if(-not $clients.Count){throw 'The PostgreSQL read-only client is missing.'}
    $psql=$clients[0];Assert-NoLinks $psql
    $report=@();$adminCount=$null
    foreach($service in $layout.Keys){
        $phase='read-only verification for '+$service
        $tables=@($layout[$service]);$source=$manifest.tables.$service;$imported=$status.details.postgres.$service
        Assert-Names @($source.PSObject.Properties.Name) $tables
        Assert-Names @($imported.PSObject.Properties.Name) $tables
        $actual=Get-ReadOnlyCounts $service $releaseRoot $tables $psql
        Assert-Names @($actual.counts.PSObject.Properties.Name) $tables
        foreach($table in $tables){
            $expected=Get-CountValue $source.$table
            $added=Get-CountValue $imported.$table.Added;$skipped=Get-CountValue $imported.$table.Skipped;$updated=Get-CountValue $imported.$table.Updated
            $current=Get-CountValue $actual.counts.$table
            if($added+$skipped+$updated -ne $expected -or $current -lt $expected){throw 'The committed import counts do not reconcile with the current database.'}
            $report += [pscustomobject]@{Service=$service;Table=$table;Package=$expected;Added=$added;Existing=$skipped;Updated=$updated;Current=$current}
        }
        if($service -ceq 'identity'){
            $adminCount=Get-CountValue $actual.activeAdministrators
            if($adminCount -ne 1){throw 'Exactly one active server administrator was expected.'}
        }
    }
    Write-Host 'Verified: completed import, all six database commits, reconciled package counts, and one active server administrator.'
    Write-Host 'Database queries were read-only. Larger current counts retain existing server records.'
    $report|Format-Table -AutoSize|Out-String -Width 180|Write-Host
    $iis|Format-Table -AutoSize|Out-String -Width 100|Write-Host
    if(@($iis|Where-Object{$_.Site -cne 'Started' -or $_.Pool -cne 'Started'}).Count){throw 'Data verification passed, but an owned IIS site or pool is stopped.'}
    Write-Host 'All nine owned IIS sites and pools are started. HTTP health endpoints check startup only; database counts were checked directly.'
}catch{
    # Provider/parser errors can include configuration values. Keep console failures sanitized.
    throw ('Verification stopped during '+$phase+'. Inspect the protected transfer status and owned IIS applications. No credentials or record data were displayed.')
}finally{
    if($manager){$manager.Dispose()}
}
