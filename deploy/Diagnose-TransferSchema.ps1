#Requires -Version 5.1
<#
.SYNOPSIS
Reports safe source/target metadata differences for all six transfer databases.
.NOTES
Uses PostgreSQL catalog SELECTs with enforced read-only mode. Prints only service,
table, column, type names, flags, and counts. Does not change records or IIS states.
#>
[CmdletBinding()]
param(
    [string]$PackagePath='C:\ProgramData\CareAcademy\data-transfer\CareAcademy-DummyData-20261207-01',
    [ValidatePattern('^[A-Za-z][A-Za-z0-9-]{0,59}$')][string]$SitePrefix='CareAcademy-Services'
)
$ErrorActionPreference='Stop';Set-StrictMode -Version Latest
$manager=$null;$phase='package validation'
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
        if((Test-Path -LiteralPath $cursor) -and ((Get-Item -LiteralPath $cursor -Force).Attributes -band [IO.FileAttributes]::ReparsePoint)){throw 'Diagnostic paths cannot contain links or junctions.'}
        $parent=[IO.Directory]::GetParent($cursor);$cursor=if($parent){$parent.FullName}else{$null}
    }
}
function Read-PrivateJson([string]$Path){Assert-NoLinks $Path;try{return ([IO.File]::ReadAllText($Path)|ConvertFrom-Json)}catch{throw 'A required private diagnostic file is missing or invalid.'}}
function Get-ReadOnlySha256([string]$Path){
    $stream=$null;$algorithm=$null
    try{$stream=[IO.File]::OpenRead($Path);$algorithm=[Security.Cryptography.SHA256]::Create();return ([BitConverter]::ToString($algorithm.ComputeHash($stream))).Replace('-','')}
    finally{if($algorithm){$algorithm.Dispose()};if($stream){$stream.Dispose()}}
}
function Get-PrivateSchema([string]$Service,[string]$Connection,[string[]]$Tables,[string]$Psql){
    $saved=@{};foreach($key in @('PGPASSWORD','PGOPTIONS','PGCONNECT_TIMEOUT','PGCLIENTENCODING')){$saved[$key]=[Environment]::GetEnvironmentVariable($key,'Process')}
    try{
        $builder=New-Object System.Data.Common.DbConnectionStringBuilder;$builder.set_ConnectionString($Connection)
        $hostAddress=[string]$builder['Host'];$database=[string]$builder['Database']
        if($hostAddress -cnotin @('localhost','127.0.0.1','::1') -or $database -cne ($Service+'_db')){throw 'Only the dedicated local service database can be checked.'}
        $username=if($builder.ContainsKey('Username')){[string]$builder['Username']}elseif($builder.ContainsKey('User ID')){[string]$builder['User ID']}else{throw 'A database user is missing.'}
        $port=if($builder.ContainsKey('Port')){[int]$builder['Port']}else{5432}
        $env:PGPASSWORD=[string]$builder['Password'];$env:PGOPTIONS='-c default_transaction_read_only=on -c statement_timeout=30000 -c client_min_messages=warning'
        $env:PGCONNECT_TIMEOUT='10';$env:PGCLIENTENCODING='UTF8'
        $names=@($Tables|ForEach-Object{"'"+$_+"'"}) -join ','
        $sql=@'
SELECT json_build_object('readOnly',current_setting('transaction_read_only')='on',
'columns',COALESCE((SELECT json_agg(x) FROM (
 SELECT c.relname AS "Table",a.attname AS "Name",format_type(a.atttypid,a.atttypmod) AS "DataType",
 NOT a.attnotnull AS "Nullable",a.attgenerated<>'' AS "Generated",a.attidentity<>'' AS "Identity"
 FROM pg_attribute a JOIN pg_class c ON c.oid=a.attrelid JOIN pg_namespace n ON n.oid=c.relnamespace
 WHERE n.nspname='public' AND c.relname IN (__TABLE_NAMES__) AND c.relkind='r'
 AND a.attnum>0 AND NOT a.attisdropped ORDER BY c.relname,a.attnum) x),'[]'::json),
'keys',COALESCE((SELECT json_agg(x) FROM (
 SELECT c.relname AS "Table",a.attname AS "Name",k.ordinal AS "Ordinal"
 FROM pg_index i JOIN pg_class c ON c.oid=i.indrelid JOIN pg_namespace n ON n.oid=c.relnamespace
 CROSS JOIN LATERAL unnest(i.indkey) WITH ORDINALITY AS k(attnum,ordinal)
 JOIN pg_attribute a ON a.attrelid=c.oid AND a.attnum=k.attnum
 WHERE n.nspname='public' AND c.relname IN (__TABLE_NAMES__) AND i.indisprimary
 ORDER BY c.relname,k.ordinal) x),'[]'::json));
'@
        $sql=$sql.Replace('__TABLE_NAMES__',$names)
        $arguments=@('-X','-w','-q','-A','-t','-v','ON_ERROR_STOP=1','-P','pager=off','-h',$hostAddress,'-p',[string]$port,'-U',$username,'-d',$database)
        $lines=@($sql|& $Psql @arguments 2>$null)
        if($LASTEXITCODE -ne 0){throw 'A read-only schema query failed.'}
        $result=($lines -join [Environment]::NewLine)|ConvertFrom-Json
        if($result.readOnly -ne $true){throw 'PostgreSQL did not confirm read-only mode.'}
        return $result
    }catch{throw ('Read-only schema query failed for '+$Service+'. Connection settings were not displayed.')}
    finally{foreach($key in $saved.Keys){[Environment]::SetEnvironmentVariable($key,$saved[$key],'Process')}}
}
try{
    if(-not [Environment]::Is64BitProcess -or -not([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)){throw 'Use 64-bit Administrator PowerShell on the target server.'}
    $PackagePath=[IO.Path]::GetFullPath($PackagePath).TrimEnd('\');Assert-NoLinks $PackagePath
    $manifest=Read-PrivateJson (Join-Path $PackagePath 'manifest.json')
    $payload=Join-Path $PackagePath 'business-data.json';Assert-NoLinks $payload
    if([string]$manifest.sha256 -notmatch '^[A-Fa-f0-9]{64}$' -or (Get-ReadOnlySha256 $payload) -cne ([string]$manifest.sha256).ToUpperInvariant()){throw 'The package integrity check failed.'}
    $bundle=Read-PrivateJson $payload
    if(@($bundle.Databases.PSObject.Properties).Count -ne 6){throw 'The package database set is incomplete.'}
    $phase='owned IIS discovery'
    Add-Type -Path (Join-Path $env:SystemRoot 'System32\inetsrv\Microsoft.Web.Administration.dll');$manager=New-Object Microsoft.Web.Administration.ServerManager
    $connections=@{};$releaseRoot=$null
    foreach($service in $layout.Keys){
        $name=$service.Substring(0,1).ToUpperInvariant()+$service.Substring(1);$siteName=$SitePrefix+'-'+$name
        $site=$manager.Sites[$siteName];$pool=$manager.ApplicationPools[$siteName]
        if(-not $site -or -not $pool -or $site.Applications.Count -ne 1 -or $site.Applications['/'].VirtualDirectories.Count -ne 1 -or $site.Applications['/'].ApplicationPoolName -ine $siteName){throw 'A service has an unexpected owned IIS configuration.'}
        foreach($other in $manager.Sites){foreach($application in $other.Applications){if($application.ApplicationPoolName -ieq $siteName -and $other.Name -ine $siteName){throw 'A service pool is shared with another application.'}}}
        $physical=[IO.Path]::GetFullPath([Environment]::ExpandEnvironmentVariables([string]$site.Applications['/'].VirtualDirectories['/'].PhysicalPath)).TrimEnd('\');Assert-NoLinks $physical
        if([IO.Path]::GetFileName($physical) -cne $service){throw 'A service folder is unexpected.'}
        $root=[IO.Directory]::GetParent($physical).FullName;$owner=Read-PrivateJson (Join-Path $root 'deployment-owner.json')
        if($owner.schemaVersion -ne 1 -or $owner.sitePrefix -cne $SitePrefix -or ($releaseRoot -and $root -ine $releaseRoot)){throw 'The service releases do not share one verified owner.'}
        $releaseRoot=$root;$settings=Read-PrivateJson (Join-Path $physical 'appsettings.json');$connections[$service]=[string]$settings.ConnectionStrings.Default
    }
    $postgresRoot=Join-Path $env:ProgramFiles 'PostgreSQL';Assert-NoLinks $postgresRoot
    $clients=@(Get-ChildItem -LiteralPath $postgresRoot -Directory|Where-Object Name -Match '^\d+(\.\d+)*$'|Sort-Object @{Expression={[int]($_.Name.Split('.')[0])};Descending=$true}|ForEach-Object{Join-Path $_.FullName 'bin\psql.exe'}|Where-Object{Test-Path -LiteralPath $_ -PathType Leaf})
    if(-not $clients.Count){throw 'The PostgreSQL read-only client is missing.'};$psql=$clients[0];Assert-NoLinks $psql
    $differences=@();$summary=@()
    foreach($service in $layout.Keys){
        $phase='read-only schema comparison for '+$service
        $snapshot=$bundle.Databases.$service;$names=@($layout[$service])
        if($snapshot.Service -cne $service -or @($snapshot.Tables).Count -ne $names.Count -or @(Compare-Object -ReferenceObject $names -DifferenceObject @($snapshot.Tables|ForEach-Object{[string]$_.Name}) -CaseSensitive).Count){throw 'The package contains an unexpected table set.'}
        $metadata=Get-PrivateSchema $service $connections[$service] $names $psql;$before=$differences.Count
        foreach($name in $names){
            $source=@($snapshot.Tables|Where-Object Name -CEQ $name)[0];$target=@($metadata.columns|Where-Object Table -CEQ $name)
            foreach($column in $source.Columns){
                $actual=@($target|Where-Object Name -CEQ $column.Name)
                if($actual.Count -ne 1){$differences += [pscustomobject]@{Service=$service;Table=$name;Column=[string]$column.Name;Reason='target_column_missing';SourceType=[string]$column.DataType;TargetType='(missing)'};continue}
                foreach($field in @('DataType','Nullable','Generated','Identity')){
                    if($column.$field -cne $actual[0].$field){$differences += [pscustomobject]@{Service=$service;Table=$name;Column=[string]$column.Name;Reason=('column_'+$field.ToLowerInvariant()+'_mismatch');SourceType=[string]$column.DataType;TargetType=[string]$actual[0].DataType}}
                }
            }
            foreach($column in $target){if(@($source.Columns|Where-Object Name -CEQ $column.Name).Count -ne 1){$differences += [pscustomobject]@{Service=$service;Table=$name;Column=[string]$column.Name;Reason='unexpected_target_column';SourceType='(missing)';TargetType=[string]$column.DataType}}}
            $keys=@($metadata.keys|Where-Object Table -CEQ $name|Sort-Object Ordinal|ForEach-Object{[string]$_.Name})
            if(($keys -join '|') -cne (@($source.PrimaryKey) -join '|') -or -not $keys.Count){$differences += [pscustomobject]@{Service=$service;Table=$name;Column='(primary key)';Reason='primary_key_mismatch';SourceType='';TargetType=''}}
        }
        $summary += [pscustomobject]@{Service=$service;Tables=$names.Count;SourceColumns=@($snapshot.Tables|ForEach-Object{$_.Columns}).Count;TargetColumns=@($metadata.columns).Count;MetadataDifferences=($differences.Count-$before);ReadOnly=$true}
    }
    $summary|Format-Table -AutoSize|Out-String -Width 180|Write-Host
    if($differences.Count){$differences|Format-Table -AutoSize|Out-String -Width 240|Write-Host}else{Write-Host 'No column or primary-key metadata differences across all six databases.'}
    Write-Host 'Type variations are reported here even when the importer can prove they preserve all values. No records or IIS states were changed.'
}catch{throw ('Schema diagnostic stopped during '+$phase+'. Connection settings and record values were not displayed.')}
finally{if($manager){$manager.Dispose()}}
