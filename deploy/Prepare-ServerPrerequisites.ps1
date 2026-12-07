#Requires -Version 5.1
<#
.SYNOPSIS
Stages verified prerequisites, optionally installing a fresh loopback-only MongoDB/RabbitMQ setup.
.EXAMPLE
.\Prepare-ServerPrerequisites.ps1 -ReleasePath D:\iis-local\releases\local-20261206-01 -WhatIf
.EXAMPLE
.\Prepare-ServerPrerequisites.ps1 -ReleasePath D:\iis-local\releases\local-20261206-01 -Install
.NOTES
Run manually in 64-bit Administrator PowerShell on the target server. Default: download/verify only.
Never resets a database, replaces an unrelated service, opens firewall ports, or modifies IIS.
MongoDB 7 supports Windows Server 2019; MongoDB 8's current Windows support starts at Server 2022.
Pinned vendor releases checked 2026-12-07:
https://www.mongodb.com/try/download/community-edition/releases
https://www.mongodb.com/docs/v7.0/tutorial/install-mongodb-on-windows/
https://www.mongodb.com/legal/support-policy/lifecycles (7.0 EOL: 2027-08-31)
https://github.com/erlang/otp/releases/expanded_assets/OTP-27.3.4.20
https://github.com/rabbitmq/rabbitmq-server/releases/expanded_assets/v4.4.1
https://www.rabbitmq.com/docs/which-erlang
https://github.com/mongodb-js/mongosh/releases/expanded_assets/v2.14.2
#>
[CmdletBinding(SupportsShouldProcess = $true)]
param(
    [Parameter(Mandatory = $true)][string]$ReleasePath,
    [string]$StateRoot = 'C:\ProgramData\CareAcademy\prerequisites',
    [switch]$Install
)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$ReleasePath = [IO.Path]::GetFullPath($ReleasePath).TrimEnd('\')
$StateRoot = [IO.Path]::GetFullPath($StateRoot).TrimEnd('\')
$utf8 = [Text.UTF8Encoding]::new($false)

function Assert-NoLinks([string]$Path) {
    $cursor = $Path
    while ($cursor) {
        if ((Test-Path -LiteralPath $cursor) -and ((Get-Item -LiteralPath $cursor -Force).Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw 'Prerequisite paths cannot contain junctions or symbolic links.' }
        $parent = [IO.Directory]::GetParent($cursor)
        $cursor = if ($parent) { $parent.FullName } else { $null }
    }
}
function Write-Json([string]$Path, $Value) { [IO.File]::WriteAllText($Path, ($Value | ConvertTo-Json -Depth 12), $utf8) }
function Protect-Directory([string]$Path) {
    $acl = New-Object Security.AccessControl.DirectorySecurity
    $acl.SetAccessRuleProtection($true, $false)
    foreach ($sid in @('S-1-5-18','S-1-5-32-544',[Security.Principal.WindowsIdentity]::GetCurrent().User.Value) | Select-Object -Unique) {
        $identity = [Security.Principal.SecurityIdentifier]::new($sid)
        $acl.AddAccessRule([Security.AccessControl.FileSystemAccessRule]::new($identity,'FullControl','ContainerInherit,ObjectInherit','None','Allow'))
    }
    Set-Acl -LiteralPath $Path -AclObject $acl
}
function New-Secret {
    $bytes = New-Object byte[] 36
    $rng = [Security.Cryptography.RandomNumberGenerator]::Create()
    try { $rng.GetBytes($bytes) } finally { $rng.Dispose() }
    return [Convert]::ToBase64String($bytes).TrimEnd('=').Replace('+','-').Replace('/','_')
}
function Invoke-Installer([string]$Path, [string[]]$Arguments, [string]$Name) {
    $process = Start-Process -FilePath $Path -ArgumentList $Arguments -WindowStyle Hidden -Wait -PassThru
    if ($process.ExitCode -notin @(0,3010)) { throw ($Name + ' installer failed. Inspect the protected prerequisite logs; credentials are not printed.') }
    if ($process.ExitCode -eq 3010) { throw ($Name + ' needs a Windows restart. Restart at a planned time before continuing; nothing was force-restarted.') }
}
function Wait-LocalPort([int]$Port) {
    for ($attempt=0; $attempt -lt 60; $attempt++) {
        $tcp = New-Object Net.Sockets.TcpClient
        try { $pending = $tcp.BeginConnect('127.0.0.1',$Port,$null,$null); if ($pending.AsyncWaitHandle.WaitOne(500)) { $tcp.EndConnect($pending); return } }
        catch { } finally { $tcp.Dispose() }
        Start-Sleep -Milliseconds 500
    }
    throw ('A prerequisite did not start on loopback port ' + $Port + '. Inspect its protected logs.')
}
function Start-LoopbackEpmd([string]$Path) {
    # A native PowerShell pipeline can wait for the detached daemon's lifetime.
    # Give EPMD its own hidden process and verify readiness instead of waiting for exit.
    $process = Start-Process -FilePath $Path -ArgumentList @('-address','127.0.0.1') -WindowStyle Hidden -PassThru
    Wait-LocalPort 4369
    $process.Refresh()
    $listeners = @(Get-NetTCPConnection -State Listen -LocalPort 4369 -ErrorAction SilentlyContinue)
    if ($process.HasExited -or -not $listeners.Count -or @($listeners | Where-Object { $_.OwningProcess -ne $process.Id -or $_.LocalAddress -notin @('127.0.0.1','::1') }).Count) {
        throw 'The new Erlang port mapper did not own its expected loopback-only listener.'
    }
}
function Assert-LoopbackListeners {
    foreach ($port in @(27017,5672,15672,25672,4369)) {
        $listeners = @(Get-NetTCPConnection -State Listen -LocalPort $port -ErrorAction SilentlyContinue)
        if (-not $listeners.Count) { throw ('Expected prerequisite listener is missing: ' + $port) }
        if (@($listeners | Where-Object LocalAddress -notin @('127.0.0.1','::1')).Count) { throw ('A prerequisite listener is not restricted to loopback: ' + $port) }
    }
}

Assert-NoLinks $ReleasePath
Assert-NoLinks $StateRoot
if (-not (Test-Path -LiteralPath $ReleasePath -PathType Container)) { throw 'The copied release directory does not exist.' }
foreach ($folder in @('identity','academic','students','attendance','devices','accounts','exams','gateway','frontend')) {
    if (-not (Test-Path -LiteralPath (Join-Path $ReleasePath $folder) -PathType Container)) { throw 'The copied release must contain all nine application folders.' }
}
if ($StateRoot -match '[^\x20-\x7e]' -or $StateRoot -match '[;`$"''\r\n]' -or $StateRoot.StartsWith('\\') -or $StateRoot -eq [IO.Path]::GetPathRoot($StateRoot).TrimEnd('\') -or $StateRoot.StartsWith($ReleasePath + '\',[StringComparison]::OrdinalIgnoreCase)) { throw 'Choose a dedicated local ASCII prerequisite directory outside the application release.' }

$artifacts = @(
    [pscustomobject]@{ Name='MongoDB'; Version='7.0.48'; File='mongodb-windows-x86_64-7.0.48-signed.msi'; Url='https://fastdl.mongodb.org/windows/mongodb-windows-x86_64-7.0.48-signed.msi'; Sha256=$null; Signer='MongoDB,?\s*Inc\.?'; },
    [pscustomobject]@{ Name='Erlang'; Version='27.3.4.20'; File='otp_win64_27.3.4.20.exe'; Url='https://github.com/erlang/otp/releases/download/OTP-27.3.4.20/otp_win64_27.3.4.20.exe'; Sha256='bfe9fecd505de5bf4f3d631a7a07c8ff7766068cfae5acc479d451c6ca32fa36'; Signer=$null; },
    [pscustomobject]@{ Name='RabbitMQ'; Version='4.4.1'; File='rabbitmq-server-4.4.1.exe'; Url='https://github.com/rabbitmq/rabbitmq-server/releases/download/v4.4.1/rabbitmq-server-4.4.1.exe'; Sha256='ea01ad86e965ec070fdde6ffb61d429a7a6b4f9ed18b223fc10aa44e4f022e4c'; Signer=$null; },
    [pscustomobject]@{ Name='MongoShell'; Version='2.14.2'; File='mongosh-2.14.2-win32-x64.zip'; Url='https://github.com/mongodb-js/mongosh/releases/download/v2.14.2/mongosh-2.14.2-win32-x64.zip'; Sha256='93072fa3466fdd309c3e40ec0b1e8b805a90ef7e455868320117b3d2c756a4bc'; Signer=$null; }
)
if (-not $PSCmdlet.ShouldProcess($StateRoot, ('Stage verified MongoDB7, Erlang27, RabbitMQ4 and MongoShell' + $(if($Install){'; install fresh authenticated loopback-only services'}else{'; no installers will run'})))) { return }
if (-not [Environment]::Is64BitProcess -or -not ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) { throw 'Run manually in 64-bit Administrator PowerShell on the target server.' }
$os = Get-CimInstance Win32_OperatingSystem
if ($os.ProductType -eq 1 -or [version]$os.Version -lt [version]'10.0.17763') { throw 'This helper targets Windows Server 2019 or later.' }
$markerPath = Join-Path $StateRoot 'ownership.json'
$marker = if (Test-Path -LiteralPath $markerPath) { Get-Content -LiteralPath $markerPath -Raw | ConvertFrom-Json } else { $null }
if ($marker -and ($marker.schemaVersion -ne 1 -or $marker.machine -ne $env:COMPUTERNAME -or $marker.releasePath -ne $ReleasePath)) { throw 'The prerequisite directory belongs to a different installation.' }
if (-not $marker -and (Test-Path -LiteralPath $StateRoot) -and @(Get-ChildItem -LiteralPath $StateRoot -Force).Count) { throw 'The prerequisite directory is not empty and has no ownership marker.' }
[IO.Directory]::CreateDirectory($StateRoot) | Out-Null
Protect-Directory $StateRoot
if (-not $marker) { $marker=[pscustomobject]@{schemaVersion=1;machine=$env:COMPUTERNAME;releasePath=$ReleasePath;phase='Staging'}; Write-Json $markerPath $marker }
$cache = Join-Path $StateRoot 'installers'
[IO.Directory]::CreateDirectory($cache) | Out-Null
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
$verified = @()
foreach ($artifact in $artifacts) {
    $path = Join-Path $cache $artifact.File
    Assert-NoLinks $path
    if (-not (Test-Path -LiteralPath $path -PathType Leaf)) {
        Write-Host ('Downloading official ' + $artifact.Name + ' ' + $artifact.Version)
        $partial = $path + '.partial'
        if (Test-Path -LiteralPath $partial) { throw 'A prior partial download exists. Review it and choose a fresh StateRoot or remove only the incomplete file manually.' }
        Invoke-WebRequest -Uri $artifact.Url -OutFile $partial -UseBasicParsing
        Move-Item -LiteralPath $partial -Destination $path
    }
    $hash = (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash.ToLowerInvariant()
    if ($artifact.Sha256 -and $hash -ne $artifact.Sha256) { throw ('Pinned SHA256 verification failed for ' + $artifact.Name + '. Nothing will execute.') }
    if ($artifact.Signer) {
        $signature = Get-AuthenticodeSignature -LiteralPath $path
        if ($signature.Status -ne 'Valid' -or $signature.SignerCertificate.Subject -notmatch $artifact.Signer) { throw 'MongoDB installer must have a valid MongoDB, Inc. Authenticode signature. Nothing will execute.' }
        $msi=New-Object -ComObject WindowsInstaller.Installer
        $database=$msi.OpenDatabase($path,0)
        $view=$database.OpenView("SELECT ``Value`` FROM ``Property`` WHERE ``Property``='ProductVersion'")
        $record=$null
        try {
            [void]$view.Execute(); $record=$view.Fetch()
            if(-not $record -or $record.StringData(1) -ne $artifact.Version){throw 'The signed MongoDB MSI is not the pinned product version.'}
        } finally {
            [void]$view.Close()
            foreach($com in @($record,$view,$database,$msi)){if($null -ne $com){[void][Runtime.InteropServices.Marshal]::FinalReleaseComObject($com)}}
        }
    }
    $verified += [ordered]@{name=$artifact.Name;version=$artifact.Version;file=$artifact.File;url=$artifact.Url;sha256=$hash;verification=$(if($artifact.Sha256){'PinnedSHA256'}else{'ValidMongoDBAuthenticode'})}
}
Write-Json (Join-Path $cache 'verified-installers.json') $verified
if (-not $Install) {
    Write-Host ('Installers verified. No services were changed. To install fresh services, rerun manually with -Install. Cache: ' + $cache)
    [pscustomobject]@{Ready=$false;InfrastructureSettingsPath=$null;CredentialPath=$null;ManagementCredentialPath=$null;StateRoot=$StateRoot;InstallersVerified=$true}
    return
}

$mongoServiceName = 'CareAcademy-MongoDB'
$rabbitServiceName = 'CareAcademy-RabbitMQ'
$mongoRoot = Join-Path $StateRoot 'mongodb'
$erlangRoot = Join-Path $StateRoot 'erlang'
$rabbitRoot = Join-Path $StateRoot 'rabbitmq'
$secretsPath = Join-Path $StateRoot 'service-credentials.json'
$overridesPath = Join-Path $StateRoot 'application-overrides.json'
$credentialPath = Join-Path $StateRoot 'rabbitmq-credential.clixml'
$managementCredentialPath = Join-Path $StateRoot 'rabbitmq-admin-credential.clixml'
$existing = @(Get-CimInstance Win32_Service | Where-Object { $_.Name -match 'mongo|rabbit' -or $_.PathName -match 'mongod\.exe|rabbitmq|erlsrv\.exe' })
if ($existing.Count) {
    if ($marker.phase -ne 'Complete' -or $existing.Count -ne 2 -or @($existing | Where-Object Name -notin @($mongoServiceName,$rabbitServiceName)).Count -or @($existing | Where-Object { $_.PathName -notlike ('*' + $StateRoot + '*') }).Count -or -not (Test-Path -LiteralPath $secretsPath) -or -not (Test-Path -LiteralPath $overridesPath) -or -not (Test-Path -LiteralPath $credentialPath) -or -not (Test-Path -LiteralPath $managementCredentialPath)) { throw 'Existing MongoDB/RabbitMQ services are not independently verified as this completed installation. No services or databases were changed.' }
    Assert-LoopbackListeners
    $ownedSecret=Get-Content -LiteralPath $secretsPath -Raw | ConvertFrom-Json
    $ownedCredential=Import-Clixml -LiteralPath $credentialPath
    if($ownedCredential.UserName -ne $ownedSecret.RabbitUser -or $ownedCredential.GetNetworkCredential().Password -cne $ownedSecret.RabbitPassword) { throw 'The protected credential state does not match this installation.' }
    $ownedBasic=[Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes($ownedSecret.RabbitAdminUser+':'+$ownedSecret.RabbitAdminPassword))
    try { $ownedScope=Invoke-RestMethod -Uri 'http://127.0.0.1:15672/api/permissions/care-academy/care_academy' -Headers @{Authorization=('Basic '+$ownedBasic)} -TimeoutSec 15 }
    catch { throw 'The existing owned broker did not pass authenticated readiness verification.' }
    if($ownedScope.vhost -ne 'care-academy' -or $ownedScope.user -ne 'care_academy') { throw 'The owned broker permissions no longer match.' }
    $ownedShells=@(Get-ChildItem -LiteralPath (Join-Path $StateRoot 'mongosh') -Filter mongosh.exe -Recurse -File)
    if($ownedShells.Count -ne 1 -or -not (Test-Path -LiteralPath (Join-Path $StateRoot 'verify-mongo.js'))) { throw 'The owned MongoDB verifier is missing.' }
    $env:CAREACADEMY_PREREQUISITE_STATE=$StateRoot
    & $ownedShells[0].FullName 'mongodb://127.0.0.1:27017/devices_db' --quiet --norc --file (Join-Path $StateRoot 'verify-mongo.js') *> (Join-Path $StateRoot 'mongodb-verification.log')
    if($LASTEXITCODE -ne 0) { throw 'The owned MongoDB service did not pass authenticated readiness verification.' }
    Write-Host ('Previously owned services are running on loopback. Reuse protected settings: ' + $overridesPath)
    [pscustomobject]@{Ready=$true;InfrastructureSettingsPath=$overridesPath;CredentialPath=$credentialPath;ManagementCredentialPath=$managementCredentialPath;MongoAuthenticated=$true;VirtualHost='care-academy';StateRoot=$StateRoot}
    return
}
if (@(Get-Process -Name 'mongod','erl','epmd','beam.smp' -ErrorAction SilentlyContinue).Count -or @(Get-ChildItem -LiteralPath $env:ProgramFiles -Directory -ErrorAction SilentlyContinue | Where-Object Name -match '^erl|^MongoDB$|^RabbitMQ').Count) { throw 'Existing infrastructure binaries/processes require independent ownership review. Fresh installation was not started.' }
foreach ($port in @(27017,5672,15672,25672,4369)) { if (@(Get-NetTCPConnection -State Listen -LocalPort $port -ErrorAction SilentlyContinue).Count) { throw ('Required prerequisite port is already used: ' + $port) } }
if ($marker.phase -eq 'Installing' -or $marker.phase -eq 'Failed') { throw 'A previous installation needs manual inspection. No installer or credential reset was attempted.' }
$marker.phase='Installing'; Write-Json $markerPath $marker
$secret = [ordered]@{MongoAdminUser='care_mongo_admin';MongoAdminPassword=(New-Secret);MongoUser='care_devices';MongoPassword=(New-Secret);RabbitAdminUser='care_broker_admin';RabbitAdminPassword=(New-Secret);RabbitUser='care_academy';RabbitPassword=(New-Secret)}
Write-Json $secretsPath $secret

try {
    foreach ($directory in @($mongoRoot,(Join-Path $mongoRoot 'data'),(Join-Path $mongoRoot 'logs'),$rabbitRoot,(Join-Path $rabbitRoot 'data'))) { [IO.Directory]::CreateDirectory($directory) | Out-Null }
    # Install binaries only: no default MongoDB service starts before our authenticated config exists.
    Invoke-Installer (Join-Path $env:SystemRoot 'System32\msiexec.exe') @('/i',('"'+(Join-Path $cache $artifacts[0].File)+'"'),'/qn','/norestart','ADDLOCAL=ServerNoService','SHOULD_INSTALL_COMPASS=0',('INSTALLLOCATION="'+$mongoRoot+'"'),'/L*v',('"'+(Join-Path $StateRoot 'mongodb-install.log')+'"')) 'MongoDB'
    $mongod = Join-Path $mongoRoot 'bin\mongod.exe'
    if (-not (Test-Path -LiteralPath $mongod)) { throw 'The MongoDB server binary was not installed in the requested directory.' }
    $mongoConfig = Join-Path $mongoRoot 'mongod.cfg'
    $mongoYaml = "storage:`r`n  dbPath: '$mongoRoot\data'`r`nsystemLog:`r`n  destination: file`r`n  path: '$mongoRoot\logs\mongod.log'`r`n  logAppend: true`r`nnet:`r`n  bindIp: 127.0.0.1`r`n  port: 27017`r`nsecurity:`r`n  authorization: enabled`r`n"
    [IO.File]::WriteAllText($mongoConfig,$mongoYaml,$utf8)
    & $mongod --config $mongoConfig --install --serviceName $mongoServiceName --serviceDisplayName 'Care Academy MongoDB' 2>&1 | Out-Null
    if ($LASTEXITCODE -ne 0) { throw 'Could not register the dedicated MongoDB service.' }
    Set-Service -Name $mongoServiceName -StartupType Automatic
    Start-Service -Name $mongoServiceName
    Wait-LocalPort 27017
    # Bootstrap via MongoDB's fresh-instance localhost exception; no passwords in CLI arguments.
    $shellRoot = Join-Path $StateRoot 'mongosh'
    Expand-Archive -LiteralPath (Join-Path $cache $artifacts[3].File) -DestinationPath $shellRoot
    $shells = @(Get-ChildItem -LiteralPath $shellRoot -Filter mongosh.exe -Recurse -File)
    if ($shells.Count -ne 1) { throw 'Expected one MongoDB shell executable in the verified archive.' }
    $env:CAREACADEMY_PREREQUISITE_STATE = $StateRoot
    $bootstrapPath = Join-Path $StateRoot 'bootstrap-mongo.js'
    [IO.File]::WriteAllText($bootstrapPath,@'
const s=JSON.parse(require('fs').readFileSync(require('path').join(process.env.CAREACADEMY_PREREQUISITE_STATE,'service-credentials.json'),'utf8'));
const a=db.getSiblingDB('admin');
a.createUser({user:s.MongoAdminUser,pwd:s.MongoAdminPassword,roles:[{role:'root',db:'admin'}]});
if(!a.auth(s.MongoAdminUser,s.MongoAdminPassword))throw new Error('MongoDB bootstrap authentication failed');
db.getSiblingDB('devices_db').createUser({user:s.MongoUser,pwd:s.MongoPassword,roles:[{role:'readWrite',db:'devices_db'}]});
print('MongoDB administrator and scoped devices user created.');
'@,$utf8)
    & $shells[0].FullName 'mongodb://127.0.0.1:27017/admin' --quiet --norc --file $bootstrapPath *> (Join-Path $StateRoot 'mongodb-bootstrap.log')
    if ($LASTEXITCODE -ne 0) { throw 'MongoDB account bootstrap failed. Review its protected log; no database was reset.' }
    $mongoVerify = Join-Path $StateRoot 'verify-mongo.js'
    [IO.File]::WriteAllText($mongoVerify,@'
const s=JSON.parse(require('fs').readFileSync(require('path').join(process.env.CAREACADEMY_PREREQUISITE_STATE,'service-credentials.json'),'utf8'));
const d=db.getSiblingDB('devices_db');
if(!d.auth(s.MongoUser,s.MongoPassword))throw new Error('Scoped MongoDB authentication failed');
d.getCollectionNames();
print('Scoped MongoDB authentication verified.');
'@,$utf8)
    & $shells[0].FullName 'mongodb://127.0.0.1:27017/devices_db' --quiet --norc --file $mongoVerify *> (Join-Path $StateRoot 'mongodb-verification.log')
    if ($LASTEXITCODE -ne 0) { throw 'MongoDB scoped account verification failed. Inspect its protected log.' }

    Invoke-Installer (Join-Path $cache $artifacts[1].File) @('/S',('/D='+$erlangRoot)) 'Erlang'
    if (-not (Test-Path -LiteralPath (Join-Path $erlangRoot 'bin\erl.exe'))) { throw 'Erlang was not installed in the requested directory.' }
    $env:ERLANG_HOME=$erlangRoot
    $env:ERL_EPMD_ADDRESS='127.0.0.1'
    $epmds=@(Get-ChildItem -LiteralPath $erlangRoot -Filter epmd.exe -Recurse -File)
    if(-not $epmds.Count){throw 'The new Erlang installation has no EPMD binary.'}
    Start-LoopbackEpmd $epmds[0].FullName
    $env:RABBITMQ_NODENAME='care_academy@localhost'
    $env:RABBITMQ_SERVICENAME=$rabbitServiceName
    $env:RABBITMQ_BASE=Join-Path $rabbitRoot 'data'
    $env:RABBITMQ_CONFIG_FILE=Join-Path $rabbitRoot 'rabbitmq'
    $env:RABBITMQ_ENABLED_PLUGINS_FILE=Join-Path $env:RABBITMQ_BASE 'enabled_plugins'
    $env:RABBITMQ_SERVER_ADDITIONAL_ERL_ARGS='-kernel inet_dist_use_interface {127,0,0,1}'
    [IO.File]::WriteAllText(($env:RABBITMQ_CONFIG_FILE+'.conf'),("listeners.tcp.1 = 127.0.0.1:5672`r`nmanagement.tcp.ip = 127.0.0.1`r`nmanagement.tcp.port = 15672`r`ndistribution.listener.interface = 127.0.0.1`r`ndefault_user = care_broker_admin`r`ndefault_pass = "+$secret.RabbitAdminPassword+"`r`ndefault_vhost = care-academy`r`ndefault_user_tags.administrator = true`r`n"),$utf8)
    [IO.File]::WriteAllText($env:RABBITMQ_ENABLED_PLUGINS_FILE,"[rabbitmq_management].`r`n",$utf8)
    # Configuration is inherited when the installer registers its new Windows service.
    Invoke-Installer (Join-Path $cache $artifacts[2].File) @('/S',('/D='+(Join-Path $rabbitRoot 'server'))) 'RabbitMQ'
    $serviceManagers=@(Get-ChildItem -LiteralPath $erlangRoot -Filter erlsrv.exe -Recurse -File)
    if ($serviceManagers.Count -ne 1) { throw 'Expected one Erlang Windows service manager in the new installation.' }
    # RabbitMQ's service helper persists its base/config paths. Persist these additional
    # service-specific values too, so future boots keep EPMD and management private.
    & $serviceManagers[0].FullName set $rabbitServiceName -env 'ERL_EPMD_ADDRESS=127.0.0.1' -env ('RABBITMQ_ENABLED_PLUGINS_FILE='+$env:RABBITMQ_ENABLED_PLUGINS_FILE) 2>&1 | Out-Null
    if ($LASTEXITCODE -ne 0) { throw 'Could not persist the dedicated RabbitMQ service environment.' }
    $rabbitService=Get-Service -Name $rabbitServiceName -ErrorAction Stop
    Set-Service -Name $rabbitServiceName -StartupType Automatic
    if ($rabbitService.Status -ne 'Running') { Start-Service -Name $rabbitServiceName }
    Wait-LocalPort 5672
    Wait-LocalPort 15672
    Assert-LoopbackListeners
    $basic=[Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes($secret.RabbitAdminUser+':'+$secret.RabbitAdminPassword))
    $adminHeaders=@{Authorization=('Basic '+$basic)}
    try {
        $overview=Invoke-RestMethod -Uri 'http://127.0.0.1:15672/api/overview' -Headers $adminHeaders -TimeoutSec 15
        $userBody=@{password=$secret.RabbitPassword;tags=''} | ConvertTo-Json -Compress
        Invoke-RestMethod -Method Put -Uri 'http://127.0.0.1:15672/api/users/care_academy' -Headers $adminHeaders -ContentType 'application/json' -Body $userBody -TimeoutSec 15 | Out-Null
        $permissionBody=@{configure='.*';write='.*';read='.*'} | ConvertTo-Json -Compress
        Invoke-RestMethod -Method Put -Uri 'http://127.0.0.1:15672/api/permissions/care-academy/care_academy' -Headers $adminHeaders -ContentType 'application/json' -Body $permissionBody -TimeoutSec 15 | Out-Null
        $scope=Invoke-RestMethod -Uri 'http://127.0.0.1:15672/api/permissions/care-academy/care_academy' -Headers $adminHeaders -TimeoutSec 15
        if($scope.vhost -ne 'care-academy' -or $scope.user -ne 'care_academy') { throw 'Scoped RabbitMQ permission verification failed.' }
    }
    catch { throw 'RabbitMQ started but authenticated management verification failed; inspect its protected logs.' }
    if ($overview.rabbitmq_version -ne '4.4.1') { throw 'The running RabbitMQ version differs from the pinned release.' }
    $overrides=[ordered]@{RabbitMq=[ordered]@{Host='127.0.0.1';User=$secret.RabbitUser;Password=$secret.RabbitPassword;VirtualHost='care-academy'};ConnectionStrings=[ordered]@{Mongo=('mongodb://'+$secret.MongoUser+':'+$secret.MongoPassword+'@127.0.0.1:27017/devices_db?authSource=devices_db')};Mongo=[ordered]@{Database='devices_db'}}
    Write-Json $overridesPath $overrides
    $rabbitCredential=[pscredential]::new($secret.RabbitUser,(ConvertTo-SecureString $secret.RabbitPassword -AsPlainText -Force))
    $rabbitCredential | Export-Clixml -LiteralPath $credentialPath -Encoding UTF8
    $managementCredential=[pscredential]::new($secret.RabbitAdminUser,(ConvertTo-SecureString $secret.RabbitAdminPassword -AsPlainText -Force))
    $managementCredential | Export-Clixml -LiteralPath $managementCredentialPath -Encoding UTF8
    $marker.phase='Complete'; Write-Json $markerPath $marker
    Write-Json (Join-Path $StateRoot 'readiness.json') ([ordered]@{complete=$true;mongo='7.0.48';erlang='27.3.4.20';rabbitmq='4.4.1';authenticated=$true;loopbackOnly=$true;applicationOverrides=$overridesPath;databasesTransferred=$false})
    Write-Host ('MongoDB and RabbitMQ are authenticated and listening only on loopback. Protected application settings: '+$overridesPath)
    Write-Host 'PostgreSQL configuration, Identity administrator setup, IIS deployment, and public HTTPS still require verification.'
    [pscustomobject]@{Ready=$true;InfrastructureSettingsPath=$overridesPath;CredentialPath=$credentialPath;ManagementCredentialPath=$managementCredentialPath;MongoAuthenticated=$true;VirtualHost='care-academy';StateRoot=$StateRoot}
} catch {
    $marker.phase='Failed'; Write-Json $markerPath $marker
    # Preserve new services and all data for inspection. Never remove/reset on failure.
    Write-Json (Join-Path $StateRoot 'readiness.json') ([ordered]@{complete=$false;phase='Failed';databasesTransferred=$false})
    foreach($serviceName in @($mongoServiceName,$rabbitServiceName)) {
        $owned=Get-CimInstance Win32_Service -Filter ("Name='"+$serviceName+"'") -ErrorAction SilentlyContinue
        if($owned -and $owned.PathName -like ('*'+$StateRoot+'*')) { Stop-Service -Name $serviceName -ErrorAction SilentlyContinue }
    }
    foreach($epmd in @(Get-CimInstance Win32_Process -Filter "Name='epmd.exe'" -ErrorAction SilentlyContinue)) {
        if($epmd.ExecutablePath -and $epmd.ExecutablePath.StartsWith($erlangRoot+'\',[StringComparison]::OrdinalIgnoreCase)){Stop-Process -Id $epmd.ProcessId -ErrorAction SilentlyContinue}
    }
    throw
}
