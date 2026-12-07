#Requires -Version 5.1
<#
.SYNOPSIS
Completes the owned prerequisite installation after its EPMD startup failure.
.DESCRIPTION
Requires the original failed ownership marker, installed binaries, protected credentials,
and stopped dedicated services. Never installs software, generates credentials, resets
databases, removes files, changes unrelated services, or opens firewall ports.
.EXAMPLE
.\Repair-ServerPrerequisites.ps1 -ReleasePath D:\iis-local\releases\local-20261206-01 -WhatIf
#>
[CmdletBinding(SupportsShouldProcess=$true)]
param(
    [Parameter(Mandatory=$true)][string]$ReleasePath,
    [string]$StateRoot='C:\ProgramData\CareAcademy\prerequisites'
)
Set-StrictMode -Version Latest
$ErrorActionPreference='Stop'
$ProgressPreference='SilentlyContinue'
$utf8=[Text.UTF8Encoding]::new($false)
$ReleasePath=[IO.Path]::GetFullPath($ReleasePath).TrimEnd('\')
$StateRoot=[IO.Path]::GetFullPath($StateRoot).TrimEnd('\')

# Import only these reviewed functions; never execute the fresh-install entry point.
$parseErrors=$null
$helperAst=[Management.Automation.Language.Parser]::ParseFile((Join-Path $PSScriptRoot 'Prepare-ServerPrerequisites.ps1'),[ref]$null,[ref]$parseErrors)
if($parseErrors.Count){throw 'The prerequisite helper could not be parsed.'}
foreach($name in @('Assert-NoLinks','Write-Json','Protect-Directory','Wait-LocalPort','Start-LoopbackEpmd','Assert-LoopbackListeners')){
    $definitions=@($helperAst.FindAll({param($node) $node -is [Management.Automation.Language.FunctionDefinitionAst] -and $node.Name -eq $name},$true))
    if($definitions.Count -ne 1){throw 'A required prerequisite helper function is missing or ambiguous.'}
    . ([scriptblock]::Create($definitions[0].Extent.Text))
}

function Assert-RepairOwnership($Marker,[string]$Machine,[string]$ExpectedReleasePath){
    if($Marker.schemaVersion -ne 1 -or $Marker.machine -cne $Machine -or $Marker.releasePath -ine $ExpectedReleasePath -or $Marker.phase -cne 'Failed'){
        throw 'Repair requires this machine and release to own a failed prerequisite installation.'
    }
}
function Get-ServiceExecutable([string]$CommandLine){
    if($CommandLine -match '^\s*"([^"\r\n]+)"(?:\s|$)'){return $matches[1]}
    if($CommandLine -match '^\s*([^\s"\r\n]+)(?:\s|$)'){return $matches[1]}
    throw 'A prerequisite service executable path could not be verified.'
}
function Assert-RepairBrokerConfig([string]$Configuration,$Secret){
    $expected=[ordered]@{
        'listeners.tcp.1'='127.0.0.1:5672'
        'management.tcp.ip'='127.0.0.1'
        'management.tcp.port'='15672'
        'distribution.listener.interface'='127.0.0.1'
        'default_user'=$Secret.RabbitAdminUser
        'default_pass'=$Secret.RabbitAdminPassword
        'default_vhost'='care-academy'
        'default_user_tags.administrator'='true'
    }
    $entries=@{}
    foreach($line in ($Configuration -split '\r?\n')){
        if($line -match '^\s*(?:#.*)?$'){continue}
        if($line -notmatch '^\s*([^=\s]+)\s*=\s*(.*?)\s*$' -or $entries.ContainsKey($matches[1])){throw 'The owned broker configuration differs from the expected dedicated setup.'}
        $entries[$matches[1]]=$matches[2]
    }
    if($entries.Count -ne $expected.Count){throw 'The owned broker configuration differs from the expected dedicated setup.'}
    foreach($key in $expected.Keys){
        if(-not $entries.ContainsKey($key) -or $entries[$key] -cne $expected[$key]){throw 'The owned broker configuration differs from the expected dedicated setup.'}
    }
}

Assert-NoLinks $ReleasePath
Assert-NoLinks $StateRoot
if($StateRoot -match '[^\x20-\x7e]' -or $StateRoot -match '[;`$"''\r\n]' -or $StateRoot.StartsWith('\\') -or $StateRoot -eq [IO.Path]::GetPathRoot($StateRoot).TrimEnd('\')){throw 'Choose the original dedicated local prerequisite directory.'}
$markerPath=Join-Path $StateRoot 'ownership.json'
Assert-NoLinks $markerPath
if(-not(Test-Path -LiteralPath $markerPath -PathType Leaf)){throw 'The original prerequisite ownership marker is missing.'}
$marker=[IO.File]::ReadAllText($markerPath)|ConvertFrom-Json
Assert-RepairOwnership $marker $env:COMPUTERNAME $ReleasePath
foreach($folder in @('identity','academic','students','attendance','devices','accounts','exams','gateway','frontend')){
    if(-not(Test-Path -LiteralPath (Join-Path $ReleasePath $folder) -PathType Container)){throw 'The original copied release is incomplete.'}
}
$mongoRoot=Join-Path $StateRoot 'mongodb'
$erlangRoot=Join-Path $StateRoot 'erlang'
$rabbitRoot=Join-Path $StateRoot 'rabbitmq'
$mongoServiceName='CareAcademy-MongoDB'
$rabbitServiceName='CareAcademy-RabbitMQ'
$mongoBinary=Join-Path $mongoRoot 'bin\mongod.exe'
$mongoConfig=Join-Path $mongoRoot 'mongod.cfg'
$secretPath=Join-Path $StateRoot 'service-credentials.json'
$mongoVerify=Join-Path $StateRoot 'verify-mongo.js'
$rabbitConfig=Join-Path $rabbitRoot 'rabbitmq.conf'
$plugins=Join-Path $rabbitRoot 'data\enabled_plugins'
$mongoLog=Join-Path $StateRoot 'mongodb-verification.log'
Assert-NoLinks $mongoLog
foreach($path in @($mongoBinary,$mongoConfig,$secretPath,$mongoVerify,$rabbitConfig,$plugins)){
    Assert-NoLinks $path
    if(-not(Test-Path -LiteralPath $path -PathType Leaf)){throw 'An original installed binary, protected credential, or configuration file is missing.'}
}
$expectedMongoConfig="storage:`n  dbPath: '$mongoRoot\data'`nsystemLog:`n  destination: file`n  path: '$mongoRoot\logs\mongod.log'`n  logAppend: true`nnet:`n  bindIp: 127.0.0.1`n  port: 27017`nsecurity:`n  authorization: enabled"
if([IO.File]::ReadAllText($mongoConfig).Replace("`r`n","`n").TrimEnd() -cne $expectedMongoConfig){throw 'The original MongoDB data path, authentication, or loopback configuration differs from the owned setup.'}
$secret=[IO.File]::ReadAllText($secretPath)|ConvertFrom-Json
foreach($key in @('MongoAdminUser','MongoAdminPassword','MongoUser','MongoPassword','RabbitAdminUser','RabbitAdminPassword','RabbitUser','RabbitPassword')){
    if(-not($secret.PSObject.Properties.Name -contains $key) -or -not($secret.$key -is [string]) -or [string]::IsNullOrWhiteSpace($secret.$key)){throw 'The original protected service credentials are incomplete.'}
}
if($secret.MongoAdminUser -cne 'care_mongo_admin' -or $secret.MongoUser -cne 'care_devices' -or $secret.RabbitAdminUser -cne 'care_broker_admin' -or $secret.RabbitUser -cne 'care_academy'){throw 'The protected service identities differ from the owned setup.'}
Assert-RepairBrokerConfig ([IO.File]::ReadAllText($rabbitConfig)) $secret
if([IO.File]::ReadAllText($plugins).Trim() -cne '[rabbitmq_management].'){throw 'The owned broker plugin configuration differs from the expected setup.'}
$mongoVersion=[Diagnostics.FileVersionInfo]::GetVersionInfo($mongoBinary).ProductVersion
if($mongoVersion -notmatch '^7\.0\.48(?:\.0)?$'){throw 'The installed MongoDB binary is not the pinned 7.0.48 release.'}
$otpVersion=Join-Path $erlangRoot 'releases\27\OTP_VERSION'
$rabbitApplication=Join-Path $rabbitRoot 'server\rabbitmq_server-4.4.1\plugins\rabbit-4.4.1\ebin\rabbit.app'
foreach($path in @($otpVersion,$rabbitApplication)){Assert-NoLinks $path;if(-not(Test-Path -LiteralPath $path -PathType Leaf)){throw 'The pinned Erlang or RabbitMQ installation files are missing.'}}
if([IO.File]::ReadAllText($otpVersion).Trim() -cne '27.3.4.20' -or [IO.File]::ReadAllText($rabbitApplication) -notmatch '\{vsn,\s*"4\.4\.1"\}'){throw 'Installed Erlang or RabbitMQ does not match the pinned release.'}
$epmds=@(Get-ChildItem -LiteralPath $erlangRoot -Filter epmd.exe -Recurse -File)
$managers=@(Get-ChildItem -LiteralPath $erlangRoot -Filter erlsrv.exe -Recurse -File)
$shells=@(Get-ChildItem -LiteralPath (Join-Path $StateRoot 'mongosh') -Filter mongosh.exe -Recurse -File)
if($epmds.Count -ne 1 -or $managers.Count -ne 1 -or $shells.Count -ne 1){throw 'Expected exactly one owned EPMD, service manager, and MongoDB shell.'}
foreach($path in @($epmds[0].FullName,$managers[0].FullName,$shells[0].FullName)){Assert-NoLinks $path}
$services=@(Get-CimInstance Win32_Service|Where-Object{$_.Name -match 'mongo|rabbit' -or $_.PathName -match 'mongod\.exe|rabbitmq|erlsrv\.exe'})
if($services.Count -ne 2 -or @($services|Where-Object Name -notin @($mongoServiceName,$rabbitServiceName)).Count){throw 'Repair requires exactly the two dedicated owned prerequisite services.'}
foreach($service in $services){
    $expectedBinary=if($service.Name -eq $mongoServiceName){$mongoBinary}else{$managers[0].FullName}
    if((Get-ServiceExecutable $service.PathName) -ine $expectedBinary -or $service.State -ne 'Stopped'){throw 'Both original dedicated prerequisite services must be stopped with their expected executable paths.'}
    if($service.Name -eq $mongoServiceName -and $service.PathName -notmatch ('(?i)(?:^|\s)--config\s+(?:"'+[regex]::Escape($mongoConfig)+'"|'+[regex]::Escape($mongoConfig)+')(?=\s|$)')){throw 'The dedicated MongoDB service does not reference its original protected configuration.'}
}
if(@(Get-CimInstance Win32_Process|Where-Object Name -match '^(mongod|erl|beam\.smp|erlsrv|epmd)\.exe$').Count){throw 'An infrastructure process is already running; independent ownership review is required.'}
foreach($port in @(27017,5672,15672,25672,4369)){
    if(@(Get-NetTCPConnection -State Listen -LocalPort $port -ErrorAction SilentlyContinue).Count){throw ('A prerequisite port is already occupied: '+$port)}
}
if(-not $PSCmdlet.ShouldProcess($StateRoot,'Complete the failed owned prerequisite setup using its existing databases and credentials')){return}
if(-not [Environment]::Is64BitProcess -or -not([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)){throw 'Run repair in 64-bit Administrator PowerShell.'}

$launchedEpmd=$false
try{
    Protect-Directory $StateRoot
    # Inspect the already-persisted service environment without displaying its contents.
    $serviceDetails=(& $managers[0].FullName list $rabbitServiceName 2>&1|Out-String)
    if($LASTEXITCODE -ne 0 -or $serviceDetails -notmatch '(?im)^\s*ERL_EPMD_ADDRESS=127\.0\.0\.1\s*$' -or $serviceDetails -notmatch ('(?im)^\s*RABBITMQ_ENABLED_PLUGINS_FILE='+[regex]::Escape($plugins)+'\s*$')){throw 'The dedicated broker service is missing its persisted loopback environment.'}
    $env:ERLANG_HOME=$erlangRoot
    $env:ERL_EPMD_ADDRESS='127.0.0.1'
    $env:CAREACADEMY_PREREQUISITE_STATE=$StateRoot
    $launchedEpmd=$true
    Start-LoopbackEpmd $epmds[0].FullName
    Start-Service -Name $mongoServiceName
    Wait-LocalPort 27017
    & $shells[0].FullName 'mongodb://127.0.0.1:27017/devices_db' --quiet --norc --file $mongoVerify *> $mongoLog
    if($LASTEXITCODE -ne 0){throw 'Existing MongoDB scoped account verification failed; no accounts or databases were reset.'}
    Start-Service -Name $rabbitServiceName
    Wait-LocalPort 5672
    Wait-LocalPort 15672
    Assert-LoopbackListeners
    $basic=[Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes($secret.RabbitAdminUser+':'+$secret.RabbitAdminPassword))
    $headers=@{Authorization=('Basic '+$basic)}
    try{
        $overview=Invoke-RestMethod -Uri 'http://127.0.0.1:15672/api/overview' -Headers $headers -TimeoutSec 15
        if($overview.rabbitmq_version -ne '4.4.1'){throw 'Unexpected broker version.'}
        $userBody=@{password=$secret.RabbitPassword;tags=''}|ConvertTo-Json -Compress
        Invoke-RestMethod -Method Put -Uri 'http://127.0.0.1:15672/api/users/care_academy' -Headers $headers -ContentType 'application/json' -Body $userBody -TimeoutSec 15|Out-Null
        $permissionBody=@{configure='.*';write='.*';read='.*'}|ConvertTo-Json -Compress
        Invoke-RestMethod -Method Put -Uri 'http://127.0.0.1:15672/api/permissions/care-academy/care_academy' -Headers $headers -ContentType 'application/json' -Body $permissionBody -TimeoutSec 15|Out-Null
        $scope=Invoke-RestMethod -Uri 'http://127.0.0.1:15672/api/permissions/care-academy/care_academy' -Headers $headers -TimeoutSec 15
        if($scope.vhost -ne 'care-academy' -or $scope.user -ne 'care_academy' -or $scope.configure -ne '.*' -or $scope.write -ne '.*' -or $scope.read -ne '.*'){throw 'Scoped permissions differ.'}
    }catch{throw 'Authenticated broker verification failed; inspect protected service logs. Existing credentials were preserved.'}
    $overridesPath=Join-Path $StateRoot 'application-overrides.json'
    $credentialPath=Join-Path $StateRoot 'rabbitmq-credential.clixml'
    $managementCredentialPath=Join-Path $StateRoot 'rabbitmq-admin-credential.clixml'
    foreach($path in @($overridesPath,$credentialPath,$managementCredentialPath,(Join-Path $StateRoot 'readiness.json'))){Assert-NoLinks $path}
    $overrides=[ordered]@{RabbitMq=[ordered]@{Host='127.0.0.1';User=$secret.RabbitUser;Password=$secret.RabbitPassword;VirtualHost='care-academy'};ConnectionStrings=[ordered]@{Mongo=('mongodb://'+$secret.MongoUser+':'+$secret.MongoPassword+'@127.0.0.1:27017/devices_db?authSource=devices_db')};Mongo=[ordered]@{Database='devices_db'}}
    Write-Json $overridesPath $overrides
    [pscredential]::new($secret.RabbitUser,(ConvertTo-SecureString $secret.RabbitPassword -AsPlainText -Force))|Export-Clixml -LiteralPath $credentialPath -Encoding UTF8
    [pscredential]::new($secret.RabbitAdminUser,(ConvertTo-SecureString $secret.RabbitAdminPassword -AsPlainText -Force))|Export-Clixml -LiteralPath $managementCredentialPath -Encoding UTF8
    Write-Json (Join-Path $StateRoot 'readiness.json') ([ordered]@{complete=$true;mongo='7.0.48';erlang='27.3.4.20';rabbitmq='4.4.1';authenticated=$true;loopbackOnly=$true;applicationOverrides=$overridesPath;databasesTransferred=$false})
    $marker.phase='Complete'
    Write-Json $markerPath $marker
    Write-Host 'Owned MongoDB and RabbitMQ passed authenticated loopback readiness. Existing databases and credentials were preserved.'
    [pscustomobject]@{Ready=$true;InfrastructureSettingsPath=$overridesPath;CredentialPath=$credentialPath;ManagementCredentialPath=$managementCredentialPath;MongoAuthenticated=$true;VirtualHost='care-academy';StateRoot=$StateRoot}
}catch{
    $marker.phase='Failed'
    Write-Json $markerPath $marker
    Write-Json (Join-Path $StateRoot 'readiness.json') ([ordered]@{complete=$false;phase='Failed';databasesTransferred=$false})
    foreach($service in $services){
        $current=Get-CimInstance Win32_Service -Filter ("Name='"+$service.Name+"'") -ErrorAction SilentlyContinue
        if($current -and (Get-ServiceExecutable $current.PathName) -ieq (Get-ServiceExecutable $service.PathName)){Stop-Service -Name $service.Name -ErrorAction SilentlyContinue}
    }
    if($launchedEpmd){
        foreach($process in @(Get-CimInstance Win32_Process -Filter "Name='epmd.exe'" -ErrorAction SilentlyContinue)){
            if($process.ExecutablePath -and $process.ExecutablePath -ieq $epmds[0].FullName){Stop-Process -Id $process.ProcessId -ErrorAction SilentlyContinue}
        }
    }
    throw
}
