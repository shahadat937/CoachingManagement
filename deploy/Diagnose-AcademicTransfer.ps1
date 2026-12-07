#Requires -Version 5.1
<#
.SYNOPSIS
Read-only comparison of the Academic package and the currently owned Academic database.
.NOTES
Prints schema differences and aggregate row-match counts only. Connection settings,
identifiers, names, and business record values are never printed. No records or IIS
states are changed. PostgreSQL enforces read-only mode for every diagnostic query.
#>
[CmdletBinding()]
param(
    [string]$PackagePath='C:\ProgramData\CareAcademy\data-transfer\CareAcademy-DummyData-20261207-01',
    [ValidatePattern('^[A-Za-z][A-Za-z0-9-]{0,59}$')][string]$SitePrefix='CareAcademy-Services'
)
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
$manager=$null;$phase='package validation'
$tableNames=@('AcademicClasses','Subjects','AcademicBatches','BatchRoutineSlots')
function Assert-NoLinks([string]$Path){
    $cursor=[IO.Path]::GetFullPath($Path)
    while($cursor){
        if((Test-Path -LiteralPath $cursor) -and ((Get-Item -LiteralPath $cursor -Force).Attributes -band [IO.FileAttributes]::ReparsePoint)){throw 'Diagnostic paths cannot contain links or junctions.'}
        $parent=[IO.Directory]::GetParent($cursor);$cursor=if($parent){$parent.FullName}else{$null}
    }
}
function Read-PrivateJson([string]$Path){Assert-NoLinks $Path;try{return ([IO.File]::ReadAllText($Path)|ConvertFrom-Json)}catch{throw 'A required protected diagnostic file is missing or invalid.'}}
function Get-ReadOnlySha256([string]$Path){
    $stream=$null;$algorithm=$null
    try{$stream=[IO.File]::OpenRead($Path);$algorithm=[Security.Cryptography.SHA256]::Create();return ([BitConverter]::ToString($algorithm.ComputeHash($stream))).Replace('-','')}
    finally{if($algorithm){$algorithm.Dispose()};if($stream){$stream.Dispose()}}
}
function Invoke-PrivateReadOnlyQuery([string]$Sql,[string]$Connection,[string]$Psql){
    $saved=@{};foreach($key in @('PGPASSWORD','PGOPTIONS','PGCONNECT_TIMEOUT','PGCLIENTENCODING')){$saved[$key]=[Environment]::GetEnvironmentVariable($key,'Process')}
    try{
        $builder=New-Object System.Data.Common.DbConnectionStringBuilder;$builder.set_ConnectionString($Connection)
        $hostAddress=[string]$builder['Host'];$database=[string]$builder['Database']
        if($hostAddress -cnotin @('localhost','127.0.0.1','::1') -or $database -cne 'academic_db'){throw 'Only the dedicated local Academic database can be diagnosed.'}
        $username=if($builder.ContainsKey('Username')){[string]$builder['Username']}elseif($builder.ContainsKey('User ID')){[string]$builder['User ID']}else{throw 'A database user is missing.'}
        $port=if($builder.ContainsKey('Port')){[int]$builder['Port']}else{5432}
        $env:PGPASSWORD=[string]$builder['Password'];$env:PGOPTIONS='-c default_transaction_read_only=on -c statement_timeout=30000 -c client_min_messages=warning -c timezone=UTC'
        $env:PGCONNECT_TIMEOUT='10';$env:PGCLIENTENCODING='UTF8'
        $arguments=@('-X','-w','-q','-A','-t','-v','ON_ERROR_STOP=1','-P','pager=off','-h',$hostAddress,'-p',[string]$port,'-U',$username,'-d',$database)
        # Private row JSON travels through stdin, never through command-line arguments or output.
        $lines=@($Sql|& $Psql @arguments 2>$null)
        if($LASTEXITCODE -ne 0){throw 'A read-only diagnostic query failed.'}
        $result=($lines -join [Environment]::NewLine)|ConvertFrom-Json
        if($result.readOnly -ne $true){throw 'PostgreSQL did not confirm read-only mode.'}
        return $result
    }catch{throw 'A read-only diagnostic query failed. Provider messages were suppressed to protect record values.'}
    finally{foreach($key in $saved.Keys){[Environment]::SetEnvironmentVariable($key,$saved[$key],'Process')}}
}
function Quote-Column([string]$Name){
    if($Name -notmatch '^[A-Za-z][A-Za-z0-9_]{0,62}$'){throw 'Unexpected column metadata.'}
    return '"'+$Name+'"'
}
try{
    if(-not [Environment]::Is64BitProcess -or -not([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)){throw 'Use 64-bit Administrator PowerShell on the target server.'}
    $PackagePath=[IO.Path]::GetFullPath($PackagePath).TrimEnd('\');Assert-NoLinks $PackagePath
    $manifest=Read-PrivateJson (Join-Path $PackagePath 'manifest.json')
    $payload=Join-Path $PackagePath 'business-data.json';Assert-NoLinks $payload
    if([string]$manifest.sha256 -notmatch '^[A-Fa-f0-9]{64}$' -or (Get-ReadOnlySha256 $payload) -cne ([string]$manifest.sha256).ToUpperInvariant()){throw 'The package integrity check failed.'}
    $bundle=Read-PrivateJson $payload;$snapshot=$bundle.Databases.academic
    if($snapshot.Service -cne 'academic' -or @($snapshot.Tables).Count -ne 4 -or @(Compare-Object -ReferenceObject $tableNames -DifferenceObject @($snapshot.Tables|ForEach-Object{[string]$_.Name}) -CaseSensitive).Count){throw 'The package contains an unexpected Academic table set.'}
    $phase='owned IIS discovery'
    Add-Type -Path (Join-Path $env:SystemRoot 'System32\inetsrv\Microsoft.Web.Administration.dll');$manager=New-Object Microsoft.Web.Administration.ServerManager
    $siteName=$SitePrefix+'-Academic';$site=$manager.Sites[$siteName];$pool=$manager.ApplicationPools[$siteName]
    if(-not $site -or -not $pool -or $site.Applications.Count -ne 1 -or $site.Applications['/'].VirtualDirectories.Count -ne 1 -or $site.Applications['/'].ApplicationPoolName -ine $siteName){throw 'The Academic application has an unexpected IIS configuration.'}
    foreach($other in $manager.Sites){foreach($application in $other.Applications){if($application.ApplicationPoolName -ieq $siteName -and $other.Name -ine $siteName){throw 'The Academic pool is shared with another application.'}}}
    $physical=[IO.Path]::GetFullPath([Environment]::ExpandEnvironmentVariables([string]$site.Applications['/'].VirtualDirectories['/'].PhysicalPath)).TrimEnd('\');Assert-NoLinks $physical
    if([IO.Path]::GetFileName($physical) -cne 'academic'){throw 'The Academic application folder is unexpected.'}
    $root=[IO.Directory]::GetParent($physical).FullName;$owner=Read-PrivateJson (Join-Path $root 'deployment-owner.json')
    if($owner.schemaVersion -ne 1 -or $owner.sitePrefix -cne $SitePrefix){throw 'The Academic release ownership marker is invalid.'}
    $settings=Read-PrivateJson (Join-Path $physical 'appsettings.json');$connection=[string]$settings.ConnectionStrings.Default
    $postgresRoot=Join-Path $env:ProgramFiles 'PostgreSQL';Assert-NoLinks $postgresRoot
    $clients=@(Get-ChildItem -LiteralPath $postgresRoot -Directory|Where-Object Name -Match '^\d+(\.\d+)*$'|Sort-Object @{Expression={[int]($_.Name.Split('.')[0])};Descending=$true}|ForEach-Object{Join-Path $_.FullName 'bin\psql.exe'}|Where-Object{Test-Path -LiteralPath $_ -PathType Leaf})
    if(-not $clients.Count){throw 'The PostgreSQL read-only client is missing.'};$psql=$clients[0];Assert-NoLinks $psql
    $phase='read-only metadata comparison'
    $sql=@'
SELECT json_build_object('readOnly',current_setting('transaction_read_only')='on',
'columns',COALESCE((SELECT json_agg(x) FROM (
 SELECT c.relname AS "Table",a.attname AS "Name",format_type(a.atttypid,a.atttypmod) AS "DataType",
 NOT a.attnotnull AS "Nullable",a.attgenerated<>'' AS "Generated",a.attidentity<>'' AS "Identity"
 FROM pg_attribute a JOIN pg_class c ON c.oid=a.attrelid JOIN pg_namespace n ON n.oid=c.relnamespace
 WHERE n.nspname='public' AND c.relname IN ('AcademicClasses','Subjects','AcademicBatches','BatchRoutineSlots')
 AND c.relkind='r' AND a.attnum>0 AND NOT a.attisdropped ORDER BY c.relname,a.attnum) x),'[]'::json),
'keys',COALESCE((SELECT json_agg(x) FROM (
 SELECT c.relname AS "Table",a.attname AS "Name",k.ordinal AS "Ordinal"
 FROM pg_index i JOIN pg_class c ON c.oid=i.indrelid JOIN pg_namespace n ON n.oid=c.relnamespace
 CROSS JOIN LATERAL unnest(i.indkey) WITH ORDINALITY AS k(attnum,ordinal)
 JOIN pg_attribute a ON a.attrelid=c.oid AND a.attnum=k.attnum
 WHERE n.nspname='public' AND c.relname IN ('AcademicClasses','Subjects','AcademicBatches','BatchRoutineSlots') AND i.indisprimary
 ORDER BY c.relname,k.ordinal) x),'[]'::json));
'@
    $metadata=Invoke-PrivateReadOnlyQuery $sql $connection $psql
    $differences=@();$counts=@()
    foreach($name in $tableNames){
        $source=@($snapshot.Tables|Where-Object Name -CEQ $name)[0]
        $target=@($metadata.columns|Where-Object Table -CEQ $name)
        $before=$differences.Count
        foreach($column in $source.Columns){
            $actual=@($target|Where-Object Name -CEQ $column.Name)
            if($actual.Count -ne 1){$differences += [pscustomobject]@{Table=$name;Column=[string]$column.Name;Reason='target_column_missing';SourceType=[string]$column.DataType;TargetType='(missing)'};continue}
            foreach($field in @('DataType','Nullable','Generated','Identity')){
                if($column.$field -cne $actual[0].$field){$differences += [pscustomobject]@{Table=$name;Column=[string]$column.Name;Reason=('column_'+$field.ToLowerInvariant()+'_mismatch');SourceType=[string]$column.DataType;TargetType=[string]$actual[0].DataType}}
            }
        }
        foreach($column in $target){if(@($source.Columns|Where-Object Name -CEQ $column.Name).Count -ne 1){$differences += [pscustomobject]@{Table=$name;Column=[string]$column.Name;Reason='unexpected_target_column';SourceType='(missing)';TargetType=[string]$column.DataType}}}
        $keys=@($metadata.keys|Where-Object Table -CEQ $name|Sort-Object Ordinal|ForEach-Object{[string]$_.Name})
        if(($keys -join '|') -cne (@($source.PrimaryKey) -join '|') -or -not $keys.Count){$differences += [pscustomobject]@{Table=$name;Column='(primary key)';Reason='primary_key_mismatch';SourceType='';TargetType=''}}
        if($differences.Count -ne $before){continue}
        $phase='read-only row comparison for '+$name
        $rowJson=ConvertTo-Json -InputObject @($source.Rows) -Depth 30 -Compress
        $encoded=[Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes($rowJson))
        $ignored=@($source.Columns|Where-Object{$_.Generated -or $_.Identity}|ForEach-Object{"'"+[string]$_.Name+"'"}) -join ','
        $ignoredSql='ARRAY['+$ignored+']::text[]'
        $predicate=@($keys|ForEach-Object{$quoted=Quote-Column $_;'t.'+$quoted+' IS NOT DISTINCT FROM i.'+$quoted}) -join ' AND '
        $table='public."'+$name+'"'
        $sql="WITH incoming AS (SELECT * FROM jsonb_populate_recordset(NULL::"+$table+",convert_from(decode('"+$encoded+"','base64'),'UTF8')::jsonb)), matches AS (SELECT (to_jsonb(t)-"+$ignoredSql+")=(to_jsonb(i)-"+$ignoredSql+") AS same FROM "+$table+" t JOIN incoming i ON "+$predicate+") SELECT json_build_object('readOnly',current_setting('transaction_read_only')='on','target',(SELECT count(*) FROM "+$table+"),'incoming',(SELECT count(*) FROM incoming),'matchingPk',(SELECT count(*) FROM matches),'exact',(SELECT count(*) FROM matches WHERE same),'conflictingPk',(SELECT count(*) FROM matches WHERE NOT same));"
        $result=Invoke-PrivateReadOnlyQuery $sql $connection $psql
        $counts += [pscustomobject]@{Table=$name;Source=[long]$result.incoming;Target=[long]$result.target;ExistingPk=[long]$result.matchingPk;Exact=[long]$result.exact;ConflictingPk=[long]$result.conflictingPk}
    }
    Write-Host 'Academic diagnostic: read-only metadata differences (no record values):'
    if($differences.Count){$differences|Format-Table -AutoSize|Out-String -Width 150|Write-Host}else{Write-Host 'None: all four table schemas and primary keys match.'}
    Write-Host 'Native PostgreSQL row-equality counts for tables whose metadata matches:'
    if($counts.Count){$counts|Format-Table -AutoSize|Out-String -Width 140|Write-Host}
    $phase='read-only class-sequence comparison'
    $sql=@'
SELECT json_build_object('readOnly',current_setting('transaction_read_only')='on','increment',s.seqincrement,'minimum',s.seqmin,'cycle',s.seqcycle,'lastValue',q.last_value,'maxClass',COALESCE((SELECT max("ClassLevel") FROM public."AcademicClasses"),12))
FROM pg_sequence s JOIN pg_class c ON c.oid=s.seqrelid JOIN pg_namespace n ON n.oid=c.relnamespace
CROSS JOIN public."AcademicClassLevelSequence" q WHERE n.nspname='public' AND c.relname='AcademicClassLevelSequence';
'@
    $sequence=Invoke-PrivateReadOnlyQuery $sql $connection $psql
    [pscustomobject]@{Sequence='AcademicClassLevelSequence';Source=[long]$snapshot.Sequences.AcademicClassLevelSequence;TargetLast=[long]$sequence.lastValue;TargetMaxClass=[long]$sequence.maxClass;Increment=[long]$sequence.increment;Minimum=[long]$sequence.minimum;Cycle=[bool]$sequence.cycle}|Format-Table -AutoSize|Out-String -Width 150|Write-Host
    Write-Host 'Diagnostic complete. Records and IIS states were unchanged; all database queries confirmed read-only mode.'
}catch{throw ('Academic diagnostic stopped during '+$phase+'. Provider details and record values were not displayed.')}
finally{if($manager){$manager.Dispose()}}
