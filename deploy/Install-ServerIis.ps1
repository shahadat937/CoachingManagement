#Requires -Version 5.1
<#
.SYNOPSIS
Deploys a prepared nine-application release to a separate Windows IIS server.
.NOTES
Run manually in Administrator PowerShell on the target server. Installs no software,
transfers no databases, and never resets or seeds demo records. Database schema
startup belongs to the APIs. An explicitly supplied bootstrap administrator is
provisioned by Identity; its temporary settings are cleared after startup.
Public frontend access requires an existing trusted certificate valid for its IP.
Without -SslThumbprint, the frontend is restricted to loopback HTTP for health checks.
.EXAMPLE
.\Install-ServerIis.ps1 -ReleasePath D:\iis-local\releases\local-20261206-01 -WhatIf
#>
[CmdletBinding(SupportsShouldProcess = $true, ConfirmImpact = 'Medium')]
param(
    [Parameter(Mandatory = $true)][string]$ReleasePath,
    [ValidatePattern('^[A-Za-z][A-Za-z0-9-]{0,59}$')][string]$SitePrefix = 'CareAcademy-Services',
    [ValidateRange(1024,65528)][int]$BackendBasePort = 5000,
    [ValidateRange(1024,65535)][int]$FrontendPort = 8180,
    [string]$FrontendIp = '127.0.0.1',
    [string]$SslThumbprint,
    [string]$StageRoot,
    [string]$InfrastructureSettingsPath,
    [PSCredential]$PostgresCredential,
    [PSCredential]$RabbitCredential,
    [string]$RabbitVirtualHost = 'care-academy',
    [string]$BootstrapAdminEmail,
    [string]$BootstrapAdminFullName = 'Care Academy Administrator',
    [Security.SecureString]$BootstrapAdminPassword
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$ReleasePath = [IO.Path]::GetFullPath($ReleasePath).TrimEnd('\','/')
if (-not $StageRoot) { $StageRoot = Join-Path ([IO.Path]::GetDirectoryName($ReleasePath)) 'server-releases' }
$StageRoot = [IO.Path]::GetFullPath($StageRoot).TrimEnd('\','/')
$ownedRoot = Join-Path $StageRoot $SitePrefix
$releaseId = [DateTimeOffset]::UtcNow.ToString('yyyyMMdd-HHmmss') + '-' + [Guid]::NewGuid().ToString('N').Substring(0,8)
$stagedPath = Join-Path $ownedRoot $releaseId
$phase = 'Validation'; $manager = $null; $backupName = $null; $oldProxy = $null; $touched = $false; $createdStage = $false
$mapped = @(); $settingsByName = @{}; $endpoints = @(); $previous = @{}
$names = @('Gateway','Identity','Academic','Students','Attendance','Devices','Accounts','Exams')
$infrastructure=$null; $bootstrapPlain=$null; $bootstrapRequested=$false; $bootstrapCleared=$false

function Test-Child([string]$Path,[string]$Root) {
    return [IO.Path]::GetFullPath($Path).StartsWith([IO.Path]::GetFullPath($Root).TrimEnd('\','/')+'\',[StringComparison]::OrdinalIgnoreCase)
}
function Assert-NoLinks([string]$Path,[switch]$Tree) {
    $cursor = [IO.Path]::GetFullPath($Path)
    while ($cursor) {
        if ((Test-Path -LiteralPath $cursor) -and ((Get-Item -LiteralPath $cursor -Force).Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw 'Deployment paths cannot contain symbolic links or junctions.' }
        $parent = [IO.Directory]::GetParent($cursor); if ($null -eq $parent) { break }; $cursor = $parent.FullName
    }
    if ($Tree) {
        foreach ($item in Get-ChildItem -LiteralPath $Path -Force) {
            if ($item.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'Release files cannot contain symbolic links or junctions.' }
            if ($item.PSIsContainer) { Assert-NoLinks $item.FullName -Tree }
        }
    }
}
function Set-Property($Object,[string]$Name,$Value) { $Object | Add-Member -NotePropertyName $Name -NotePropertyValue $Value -Force }
function Get-Property($Object,[string]$Name,$Default = $null) {
    if ($null -ne $Object -and $Object.PSObject.Properties[$Name]) { return $Object.$Name }; return $Default
}
function Write-Json([string]$Path,$Value) { [IO.File]::WriteAllText($Path,(ConvertTo-Json -InputObject $Value -Depth 64),[Text.UTF8Encoding]::new($false)) }
function Save-Result([bool]$Success,[string]$Message) {
    if ($createdStage) { Write-Json (Join-Path $stagedPath 'deployment-result.json') ([ordered]@{
        success=$Success; phase=$phase; message=$Message; releasePath=$stagedPath; iisBackup=$backupName
        frontendUrl=($scheme+'://'+$FrontendIp+':'+$FrontendPort); databasesTransferred=$false; authenticationVerified=$false
        bootstrapRequested=$bootstrapRequested; bootstrapSettingsCleared=$bootstrapCleared
        completedAt=[DateTimeOffset]::UtcNow.ToString('O'); applications=@($mapped | Select-Object Name,SiteName,Port)
    }) }
}
function Test-Tcp([string]$HostName,[int]$Port) {
    $client = New-Object Net.Sockets.TcpClient
    try { $pending=$client.BeginConnect($HostName,$Port,$null,$null); if (-not $pending.AsyncWaitHandle.WaitOne(5000)) { return $false }; $client.EndConnect($pending); return $true }
    catch { return $false } finally { $client.Dispose() }
}
function Add-Variable($Pool,[string]$Name,[string]$Value) {
    $collection=$Pool.GetCollection('environmentVariables'); $element=$collection.CreateElement('add')
    $element.SetAttributeValue('name',$Name); $element.SetAttributeValue('value',$Value); [void]$collection.Add($element)
}
function Get-SitePath($Site) { return [IO.Path]::GetFullPath([Environment]::ExpandEnvironmentVariables([string]$Site.Applications['/'].VirtualDirectories['/'].PhysicalPath)).TrimEnd('\','/') }
function Clear-BootstrapSettings {
    $path=Join-Path $stagedPath 'identity\appsettings.json'
    if(Test-Path -LiteralPath $path -PathType Leaf){$settings=Get-Content -LiteralPath $path -Raw -Encoding UTF8|ConvertFrom-Json;Set-Property $settings 'BootstrapAdmin' ([pscustomobject]@{Email='';FullName='';Password=''});Write-Json $path $settings;$script:bootstrapCleared=$true}
}
function Set-HttpPipeline([string]$Path,[bool]$Backend) {
    [xml]$web=Get-Content -LiteralPath $Path -Raw -Encoding UTF8
    $section=$web.SelectSingleNode('//system.webServer')
    if(-not $section){throw 'A staged IIS configuration is incomplete.'}
    foreach($spec in @(@('modules','WebDAVModule'),@('handlers','WebDAV'))){
        $collection=$section.SelectSingleNode($spec[0]);if(-not $collection){$collection=$web.CreateElement($spec[0]);$null=$section.AppendChild($collection)}
        if(-not $collection.SelectSingleNode(('remove[@name="'+$spec[1]+'"]'))){$remove=$web.CreateElement('remove');$remove.SetAttribute('name',$spec[1]);$null=$collection.PrependChild($remove)}
    }
    $errors=$section.SelectSingleNode('httpErrors');if(-not $errors){$errors=$web.CreateElement('httpErrors');$null=$section.AppendChild($errors)};$errors.SetAttribute('existingResponse','PassThrough')
    if($Backend){$asp=$section.SelectSingleNode('aspNetCore');$environment=$asp.SelectSingleNode('environmentVariables');if($environment){$null=$asp.RemoveChild($environment)}}
    $web.Save($Path)
}
function Get-SectionSnapshot($Config,[string]$Section,[string]$Location,[string[]]$Attributes) {
    try { $node=$Config.GetSection($Section,$Location) } catch { return $null }
    $values=@{}; foreach ($key in $Attributes) { $values[$key]=$node.GetAttributeValue($key) }
    return [pscustomobject]@{Section=$Section;Values=$values}
}
function Set-IisAuthentication([ref]$Manager,$Entries) {
    # IIS resolves location paths from registered sites, not pending Sites.Add calls.
    # Persist the stopped topology and reload it before editing site-level sections.
    $Manager.Value.CommitChanges()
    $Manager.Value.Dispose()
    $Manager.Value=New-Object Microsoft.Web.Administration.ServerManager
    $configuration=$Manager.Value.GetApplicationHostConfiguration()
    foreach($entry in $Entries){
        $anonymous=$configuration.GetSection('system.webServer/security/authentication/anonymousAuthentication',$entry.SiteName)
        $anonymous.SetAttributeValue('enabled',$true);$anonymous.SetAttributeValue('userName','');$anonymous.SetAttributeValue('password','')
        foreach($kind in @('basicAuthentication','windowsAuthentication')){
            try{$node=$configuration.GetSection(('system.webServer/security/authentication/'+$kind),$entry.SiteName)}catch{$node=$null}
            if($node){$node.SetAttributeValue('enabled',$false)}
        }
    }
    $Manager.Value.CommitChanges()
}

$ip=$null
if (-not [Net.IPAddress]::TryParse($FrontendIp,[ref]$ip) -or $ip.AddressFamily -ne [Net.Sockets.AddressFamily]::InterNetwork) { throw 'FrontendIp must be an explicit IPv4 address assigned to this server.' }
$SslThumbprint = ($SslThumbprint -replace '\s','').ToUpperInvariant()
if ($SslThumbprint -and $SslThumbprint -notmatch '^[0-9A-F]{40}$') { throw 'SslThumbprint must identify a certificate in LocalMachine\My.' }
$scheme=if ($SslThumbprint) {'https'} else {'http'}
if (-not $SslThumbprint -and -not [Net.IPAddress]::IsLoopback($ip)) { throw 'Public HTTP is not supported. Supply a trusted certificate valid for the frontend IP, or use loopback for preflight only.' }
if ($FrontendPort -ge $BackendBasePort -and $FrontendPort -le ($BackendBasePort+7)) { throw 'Frontend and backend ports must be different.' }
if ($StageRoot -eq [IO.Path]::GetPathRoot($StageRoot).TrimEnd('\','/') -or $StageRoot -eq $ReleasePath -or (Test-Child $StageRoot $ReleasePath) -or (Test-Child $ReleasePath $StageRoot)) { throw 'StageRoot must be a separate dedicated directory outside the input release.' }
Assert-NoLinks $ReleasePath -Tree; Assert-NoLinks $StageRoot
if($InfrastructureSettingsPath){
    $InfrastructureSettingsPath=[IO.Path]::GetFullPath($InfrastructureSettingsPath);Assert-NoLinks $InfrastructureSettingsPath
    try{$infrastructure=Get-Content -LiteralPath $InfrastructureSettingsPath -Raw -Encoding UTF8|ConvertFrom-Json}catch{throw 'InfrastructureSettingsPath must contain valid protected prerequisite settings JSON.'}
}
if($BootstrapAdminEmail -or $BootstrapAdminPassword){
    if(-not $BootstrapAdminEmail -or -not $BootstrapAdminPassword){throw 'Supply both BootstrapAdminEmail and BootstrapAdminPassword to provision an administrator.'}
    try{$address=New-Object Net.Mail.MailAddress $BootstrapAdminEmail;if($address.Address -ne $BootstrapAdminEmail -or $BootstrapAdminEmail.Length -gt 254){throw 'Invalid'}}catch{throw 'BootstrapAdminEmail must be a valid email address.'}
    if([string]::IsNullOrWhiteSpace($BootstrapAdminFullName) -or $BootstrapAdminFullName.Length -gt 200){throw 'BootstrapAdminFullName must contain 1 to 200 characters.'}
    $bootstrapPlain=([PSCredential]::new('bootstrap',$BootstrapAdminPassword)).GetNetworkCredential().Password
    if($bootstrapPlain.Length -lt 12 -or $bootstrapPlain.Length -gt 128){$bootstrapPlain=$null;throw 'BootstrapAdminPassword must contain 12 to 128 characters.'}
    $bootstrapRequested=$true
}
for ($index=0; $index -lt $names.Count; $index++) {
    $name=$names[$index]; $folder=$name.ToLowerInvariant(); $component=Join-Path $ReleasePath $folder
    $assembly=if ($name -eq 'Gateway') {'ApiGateway.dll'} else {$name+'.Api.dll'}
    foreach ($file in @($assembly,'web.config','appsettings.json')) { if (-not (Test-Path -LiteralPath (Join-Path $component $file) -PathType Leaf)) { throw "$name published files are incomplete." } }
    try { [xml]$xml=Get-Content -LiteralPath (Join-Path $component 'web.config') -Raw -Encoding UTF8; $settings=Get-Content -LiteralPath (Join-Path $component 'appsettings.json') -Raw -Encoding UTF8 | ConvertFrom-Json }
    catch { throw "$name configuration is invalid." }
    if (-not $xml.SelectSingleNode('//aspNetCore')) { throw "$name ASP.NET Core handler is missing." }
    $settingsByName[$name]=$settings
    $mapped += [pscustomobject]@{Name=$name;Folder=$folder;Port=($BackendBasePort+$index);SiteName=($SitePrefix+'-'+$name);Physical=(Join-Path $stagedPath $folder)}
    if ($name -ne 'Gateway') {
        if($infrastructure){
            $override=Get-Property $infrastructure 'RabbitMq'
            if($override){$rabbit=Get-Property $settings 'RabbitMq' ([pscustomobject]@{});foreach($key in @('Host','User','Password','VirtualHost','Port')){if($override.PSObject.Properties[$key]){Set-Property $rabbit $key $override.$key}};Set-Property $settings 'RabbitMq' $rabbit}
            if($name -eq 'Devices'){
                $overrideConnections=Get-Property $infrastructure 'ConnectionStrings';$mongoOverride=Get-Property $overrideConnections 'Mongo'
                if($mongoOverride){$connections=Get-Property $settings 'ConnectionStrings' ([pscustomobject]@{});Set-Property $connections 'Mongo' ([string]$mongoOverride);Set-Property $settings 'ConnectionStrings' $connections}
                $mongoOptions=Get-Property $infrastructure 'Mongo';if($mongoOptions){Set-Property $settings 'Mongo' $mongoOptions}
            }
        }
        if($RabbitCredential){$rabbit=Get-Property $settings 'RabbitMq' ([pscustomobject]@{});Set-Property $rabbit 'User' $RabbitCredential.UserName;Set-Property $rabbit 'Password' $RabbitCredential.GetNetworkCredential().Password;Set-Property $rabbit 'VirtualHost' $RabbitVirtualHost;Set-Property $settings 'RabbitMq' $rabbit}
        $rabbit=Get-Property $settings 'RabbitMq'
        if (-not $rabbit -or -not (Get-Property $rabbit 'Host') -or -not (Get-Property $rabbit 'User') -or -not (Get-Property $rabbit 'Password')) { throw "$name requires configured RabbitMQ credentials." }
        if([string]::IsNullOrEmpty([string](Get-Property $rabbit 'VirtualHost'))){Set-Property $rabbit 'VirtualHost' '/'}
        $signature=(@([string]$rabbit.Host,[string]$rabbit.User,[string]$rabbit.Password,[string](Get-Property $rabbit 'VirtualHost' '/')) | ConvertTo-Json -Compress)
        if ($name -eq 'Identity') {$rabbitSignature=$signature} elseif ($signature -cne $rabbitSignature) { throw 'The seven services must use the same RabbitMQ credentials and virtual host.' }
        $endpoints += [pscustomobject]@{Host=[string]$rabbit.Host;Port=[int](Get-Property $rabbit 'Port' 5672);Label='RabbitMQ'}
        $connections=Get-Property $settings 'ConnectionStrings'
        if ($name -eq 'Devices') {
            $mongo=Get-Property $connections 'Mongo'
            try { $mongoUri=[Uri]$mongo; if ($mongoUri.Scheme -ne 'mongodb' -or -not $mongoUri.Host) { throw 'Invalid' } } catch { throw 'Devices requires a configured mongodb:// connection string.' }
            $endpoints += [pscustomobject]@{Host=$mongoUri.Host;Port=$(if ($mongoUri.Port -gt 0) {$mongoUri.Port} else {27017});Label='MongoDB'}
        } else {
            try { $builder=[Data.Common.DbConnectionStringBuilder]::new(); $builder.set_ConnectionString([string](Get-Property $connections 'Default')); if (-not $builder.ContainsKey('Host') -or -not $builder.ContainsKey('Database')) { throw 'Invalid' } }
            catch { throw "$name requires a configured PostgreSQL connection string." }
            if($PostgresCredential){$builder['Username']=$PostgresCredential.UserName;$builder['Password']=$PostgresCredential.GetNetworkCredential().Password;Set-Property $connections 'Default' $builder.ConnectionString}
            $endpoints += [pscustomobject]@{Host=([string]$builder['Host']).Split(',')[0];Port=$(if ($builder.ContainsKey('Port')) {[int]$builder['Port']} else {5432});Label=($name+' PostgreSQL')}
        }
    }
}
$frontend=Join-Path $ReleasePath 'frontend'
foreach ($file in @('index.html','web.config')) { if (-not (Test-Path -LiteralPath (Join-Path $frontend $file) -PathType Leaf)) { throw 'Frontend published files are incomplete.' } }
try { [xml]$frontendXml=Get-Content -LiteralPath (Join-Path $frontend 'web.config') -Raw -Encoding UTF8 } catch { throw 'Frontend web.config is invalid.' }
foreach ($rule in @('Backend API','Gateway liveness','Angular routes')) { if (-not $frontendXml.SelectSingleNode("//rule[@name='$rule']")) { throw 'Frontend proxy/Angular rules are incomplete.' } }
$mapped += [pscustomobject]@{Name='Web';Folder='frontend';Port=$FrontendPort;SiteName=($SitePrefix+'-Web');Physical=(Join-Path $stagedPath 'frontend')}
if (-not $PSCmdlet.ShouldProcess($stagedPath,'Stage this release and configure nine dedicated IIS applications on the target server')) { return }
if (-not ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator) -or -not [Environment]::Is64BitProcess) { throw 'Run in 64-bit Administrator PowerShell on the target server.' }

try {
    $phase='Prerequisites'
    foreach ($probe in @((Join-Path $env:ProgramFiles 'IIS\Asp.Net Core Module\V2\aspnetcorev2.dll'),(Join-Path $env:SystemRoot 'System32\inetsrv\rewrite.dll'),(Join-Path $env:ProgramFiles 'IIS\Application Request Routing\requestRouter.dll'))) { if (-not (Test-Path -LiteralPath $probe)) { throw 'Install the ASP.NET Core Hosting Bundle, URL Rewrite, and ARR before deploying.' } }
    if (-not [Net.IPAddress]::IsLoopback($ip) -and -not @(Get-NetIPAddress -AddressFamily IPv4 | Where-Object IPAddress -eq $FrontendIp).Count) { throw 'FrontendIp is not assigned to a local network adapter. Configure the actual local address behind NAT.' }
    if ($SslThumbprint) { $certificate=Get-Item -LiteralPath ('Cert:\LocalMachine\My\'+$SslThumbprint) -ErrorAction SilentlyContinue; if (-not $certificate -or -not $certificate.HasPrivateKey -or $certificate.NotAfter -le (Get-Date) -or $certificate.NotBefore -gt (Get-Date)) { throw 'The frontend certificate is missing, expired, or has no private key.' } }
    foreach ($endpoint in $endpoints | Sort-Object Host,Port -Unique) { if (-not (Test-Tcp $endpoint.Host $endpoint.Port)) { throw ($endpoint.Label+' is not reachable. Prepare infrastructure and databases first; no IIS sites were changed.') } }
    Add-Type -Path (Join-Path $env:SystemRoot 'System32\inetsrv\Microsoft.Web.Administration.dll')
    $manager=New-Object Microsoft.Web.Administration.ServerManager
    foreach ($entry in $mapped) {
        $site=$manager.Sites[$entry.SiteName]; $pool=$manager.ApplicationPools[$entry.SiteName]
        if ($site) {
            $root=Get-SitePath $site
            if (-not (Test-Child $root $ownedRoot) -or [IO.Path]::GetFileName($root) -ne $entry.Folder -or $site.Applications.Count -ne 1 -or $site.Applications['/'].VirtualDirectories.Count -ne 1 -or $site.Applications['/'].ApplicationPoolName -ne $entry.SiteName) { throw 'A planned site name belongs to another application. Choose a different SitePrefix.' }
            Assert-NoLinks $root
            $ownerPath=Join-Path ([IO.Directory]::GetParent($root).FullName) 'deployment-owner.json'
            if (-not (Test-Path -LiteralPath $ownerPath -PathType Leaf)) { throw 'An existing site has no installer ownership marker.' }
            Assert-NoLinks $ownerPath
            try {$owner=Get-Content -LiteralPath $ownerPath -Raw -Encoding UTF8|ConvertFrom-Json} catch {throw 'An existing site ownership marker is invalid.'}
            if($owner.schemaVersion -ne 1 -or $owner.sitePrefix -ne $SitePrefix){throw 'An existing site ownership marker belongs to another installer.'}
        }
        if ($pool -and -not $site) { throw 'A planned application pool already exists without its owned site.' }
        foreach ($otherSite in $manager.Sites) {
            foreach ($binding in $otherSite.Bindings) { if ($binding.Protocol -in @('http','https') -and $binding.EndPoint.Port -eq $entry.Port -and $otherSite.Name -ne $entry.SiteName) { throw "Port $($entry.Port) belongs to another IIS site." } }
            foreach ($app in $otherSite.Applications) { if ($app.ApplicationPoolName -eq $entry.SiteName -and $otherSite.Name -ne $entry.SiteName) { throw 'A planned pool is shared with another application.' } }
        }
        $listeners=@(Get-NetTCPConnection -State Listen -LocalPort $entry.Port -ErrorAction SilentlyContinue)
        if ($listeners.Count -and (-not $site -or @($listeners | Where-Object OwningProcess -ne 4).Count)) { throw "Port $($entry.Port) has an unrecognized listener." }
        $snapshot=[ordered]@{Site=$null;Pool=$null;Sections=@()}
        if ($site) { $snapshot.Site=@{Path=(Get-SitePath $site);Pool=$site.Applications['/'].ApplicationPoolName;AutoStart=$site.ServerAutoStart;Started=([string]$site.State -eq 'Started');Preload=$site.Applications['/'].GetAttributeValue('preloadEnabled');Bindings=@($site.Bindings | ForEach-Object {@{Info=$_.BindingInformation;Protocol=$_.Protocol;Hash=$_.CertificateHash;Store=$_.CertificateStoreName;Flags=$_.SslFlags}})} }
        if ($pool) { $snapshot.Pool=@{Runtime=$pool.ManagedRuntimeVersion;Pipeline=$pool.ManagedPipelineMode;X86=$pool.Enable32BitAppOnWin64;AutoStart=$pool.AutoStart;StartMode=$pool.StartMode;Idle=$pool.ProcessModel.IdleTimeout;Identity=$pool.ProcessModel.IdentityType;Started=([string]$pool.State -eq 'Started');Variables=@($pool.GetCollection('environmentVariables') | ForEach-Object {@{Name=$_.GetAttributeValue('name');Value=$_.GetAttributeValue('value')}})} }
        if ($site) { foreach ($spec in @(@('anonymousAuthentication',@('enabled','userName','password')),@('basicAuthentication',@('enabled')),@('windowsAuthentication',@('enabled')))) { $section=Get-SectionSnapshot ($manager.GetApplicationHostConfiguration()) ('system.webServer/security/authentication/'+$spec[0]) $entry.SiteName $spec[1]; if ($section) {$snapshot.Sections+=,$section} } }
        $previous[$entry.Name]=$snapshot
    }
    $phase='Staging'
    [IO.Directory]::CreateDirectory($stagedPath) | Out-Null; $createdStage=$true
    $acl=New-Object Security.AccessControl.DirectorySecurity
    $acl.SetAccessRuleProtection($true,$false)
    foreach ($sid in @('S-1-5-18','S-1-5-32-544')) { $acl.AddAccessRule((New-Object Security.AccessControl.FileSystemAccessRule(([Security.Principal.SecurityIdentifier]$sid),'FullControl','ContainerInherit,ObjectInherit','None','Allow'))) }
    Set-Acl -LiteralPath $stagedPath -AclObject $acl
    $random=New-Object byte[] 64; $rng=[Security.Cryptography.RandomNumberGenerator]::Create(); try {$rng.GetBytes($random)} finally {$rng.Dispose()}; $signingKey=[Convert]::ToBase64String($random)
    $identityJwt=Get-Property $settingsByName.Identity 'Jwt'; $issuer=[string](Get-Property $identityJwt 'Issuer' 'CoachingManagement'); $audience=[string](Get-Property $identityJwt 'Audience' 'CoachingManagement.Web')
    foreach ($entry in $mapped) {
        Copy-Item -LiteralPath (Join-Path $ReleasePath $entry.Folder) -Destination $entry.Physical -Recurse
        if ($entry.Name -eq 'Web') { continue }
        $settings=$settingsByName[$entry.Name]; $jwt=Get-Property $settings 'Jwt' ([pscustomobject]@{}); Set-Property $jwt 'SigningKey' $signingKey; Set-Property $jwt 'Issuer' $issuer; Set-Property $jwt 'Audience' $audience; Set-Property $settings 'Jwt' $jwt
        Set-Property $settings 'BootstrapAdmin' ([pscustomobject]@{Email='';FullName='';Password=''})
        if($entry.Name -eq 'Identity' -and $bootstrapRequested){Set-Property $settings 'BootstrapAdmin' ([pscustomobject]@{Email=$BootstrapAdminEmail;FullName=$BootstrapAdminFullName;Password=$bootstrapPlain})}
        foreach ($flag in @('StudentDemoData','AcademicDemoData','AttendanceDemoData')) { Set-Property $settings $flag ([pscustomobject]@{Enabled=$false}) }
        $urls=[pscustomobject]@{}
        foreach ($target in $mapped | Where-Object Name -notin @('Web','Gateway')) { Set-Property $urls $target.Name ('http://127.0.0.1:'+$target.Port+'/') }
        Set-Property $settings 'ServiceUrls' $urls
        if ($entry.Name -eq 'Gateway') {
            foreach ($target in $mapped | Where-Object Name -notin @('Web','Gateway')) {
                $cluster=$settings.ReverseProxy.Clusters.PSObject.Properties[$target.Name.ToLowerInvariant()]
                if (-not $cluster) { throw 'Gateway clusters are incomplete.' }
                Set-Property $cluster.Value 'Destinations' ([pscustomobject]@{d1=[pscustomobject]@{Address=('http://127.0.0.1:'+$target.Port+'/')}})
            }
        } else { Set-Property $settings.RabbitMq 'VirtualHost' ([string](Get-Property $settings.RabbitMq 'VirtualHost' '/')) }
        Write-Json (Join-Path $entry.Physical 'appsettings.json') $settings
        foreach ($file in Get-ChildItem -LiteralPath $entry.Physical -File -Force | Where-Object Name -match '^appsettings\..+\.json$') { if (-not (Test-Child $file.FullName $stagedPath)) {throw 'Configuration cleanup escaped staging.'}; Remove-Item -LiteralPath $file.FullName -Force }
    }
    $redirect=$frontendXml.SelectSingleNode('//rule[@name="Public HTTPS"]'); if ($redirect) {$null=$redirect.ParentNode.RemoveChild($redirect)}
    $frontendXml.SelectSingleNode('//rule[@name="Backend API"]/action').SetAttribute('url',('http://127.0.0.1:'+$BackendBasePort+'/{R:0}'))
    $frontendXml.SelectSingleNode('//rule[@name="Gateway liveness"]/action').SetAttribute('url',('http://127.0.0.1:'+$BackendBasePort+'/health'))
    $frontendXml.Save((Join-Path $stagedPath 'frontend\web.config'))
    foreach($entry in $mapped){Set-HttpPipeline (Join-Path $entry.Physical 'web.config') ($entry.Name -ne 'Web')}
    Write-Json (Join-Path $stagedPath 'deployment-owner.json') @{schemaVersion=1;sitePrefix=$SitePrefix;releaseId=$releaseId}
    $phase='IisConfiguration'; $backupName=$SitePrefix+'-'+$releaseId
    & (Join-Path $env:SystemRoot 'System32\inetsrv\appcmd.exe') add backup $backupName | Out-Null
    if ($LASTEXITCODE) { throw 'Could not back up IIS configuration.' }; $touched=$true
    $config=$manager.GetApplicationHostConfiguration(); $oldProxy=$config.GetSection('system.webServer/proxy').GetAttributeValue('enabled')
    $config.GetSection('system.webServer/proxy').SetAttributeValue('enabled',$true)
    foreach ($entry in $mapped) {
        $site=$manager.Sites[$entry.SiteName]; $pool=$manager.ApplicationPools[$entry.SiteName]
        if ($site -and [string]$site.State -eq 'Started') { $site.Stop() | Out-Null }
        if ($pool -and [string]$pool.State -eq 'Started') { $pool.Stop() | Out-Null; for($attempt=0;$attempt -lt 40 -and [string]$pool.State -ne 'Stopped';$attempt++){Start-Sleep -Milliseconds 250}; if([string]$pool.State -ne 'Stopped'){throw 'An owned application pool did not stop.'} }
        if (-not $pool) {$pool=$manager.ApplicationPools.Add($entry.SiteName)}
        $pool.ManagedRuntimeVersion='';$pool.ManagedPipelineMode='Integrated';$pool.Enable32BitAppOnWin64=$false;$pool.AutoStart=$false;$pool.StartMode='AlwaysRunning';$pool.ProcessModel.IdleTimeout=[TimeSpan]::Zero;$pool.ProcessModel.IdentityType='ApplicationPoolIdentity'
        $pool.GetCollection('environmentVariables').Clear();Add-Variable $pool 'ASPNETCORE_ENVIRONMENT' 'Production';Add-Variable $pool 'DOTNET_ENVIRONMENT' 'Production'
        foreach($flag in @('StudentDemoData','AcademicDemoData','AttendanceDemoData')){Add-Variable $pool ($flag+'__Enabled') 'false'}
        if($entry.Name -ne 'Web'){
            Add-Variable $pool 'Jwt__SigningKey' $signingKey;Add-Variable $pool 'Jwt__Issuer' $issuer;Add-Variable $pool 'Jwt__Audience' $audience
            $settings=$settingsByName[$entry.Name]
            if($entry.Name -ne 'Gateway'){
                $connectionName=if($entry.Name -eq 'Devices'){'Mongo'}else{'Default'}
                Add-Variable $pool ('ConnectionStrings__'+$connectionName) ([string]$settings.ConnectionStrings.$connectionName)
                foreach($key in @('Host','User','Password','VirtualHost')){Add-Variable $pool ('RabbitMq__'+$key) ([string]$settings.RabbitMq.$key)}
            }
            foreach($target in $mapped|Where-Object Name -notin @('Web','Gateway')){Add-Variable $pool ('ServiceUrls__'+$target.Name) ('http://127.0.0.1:'+$target.Port+'/')}
        }
        $bindingIp=if($entry.Name -eq 'Web'){$FrontendIp}else{'127.0.0.1'}; $protocol=if($entry.Name -eq 'Web'){$scheme}else{'http'}
        if(-not $site){$site=$manager.Sites.Add($entry.SiteName,$protocol,($bindingIp+':'+$entry.Port+':'),$entry.Physical)}
        $site.ServerAutoStart=$false;$site.Applications['/'].ApplicationPoolName=$entry.SiteName;$site.Applications['/'].VirtualDirectories['/'].PhysicalPath=$entry.Physical;$site.Applications['/'].SetAttributeValue('preloadEnabled',$true)
        $site.Bindings.Clear();$binding=$site.Bindings.Add(($bindingIp+':'+$entry.Port+':'),$protocol)
        if($protocol -eq 'https'){$binding.CertificateHash=$certificate.GetCertHash();$binding.CertificateStoreName='My';$binding.SslFlags=0}
    }
    Set-IisAuthentication ([ref]$manager) $mapped
    foreach($entry in $mapped){$acl=Get-Acl -LiteralPath $entry.Physical;$acl.SetAccessRule((New-Object Security.AccessControl.FileSystemAccessRule(('IIS AppPool\'+$entry.SiteName),'ReadAndExecute','ContainerInherit,ObjectInherit','None','Allow')));Set-Acl -LiteralPath $entry.Physical -AclObject $acl}
    $phase='Warmup'
    foreach($name in @('Identity','Attendance','Academic','Students','Devices','Accounts','Exams','Gateway','Web')){
        $entry=@($mapped|Where-Object Name -eq $name)[0];Write-Host ("Starting "+$name+' on '+$entry.Port)
        $manager.ApplicationPools[$entry.SiteName].Start()|Out-Null;$manager.Sites[$entry.SiteName].Start()|Out-Null;$ready=$false
        $uri=if($name -eq 'Web'){$scheme+'://'+$FrontendIp+':'+$entry.Port+'/'}else{'http://127.0.0.1:'+$entry.Port+'/health'}
        for($attempt=0;$attempt -lt 30;$attempt++){try{$response=Invoke-WebRequest -Uri $uri -UseBasicParsing -TimeoutSec 10;if($response.StatusCode -eq 200){$ready=$true;break}}catch{};Start-Sleep -Milliseconds 500}
        if(-not $ready){throw ($name+' failed startup verification. Inspect its Windows Application Event Log; database or certificate configuration may need correction.')}
        if($name -eq 'Identity' -and $bootstrapRequested){Clear-BootstrapSettings;$bootstrapPlain=$null}
    }
    if($bootstrapRequested){
        $identityEntry=@($mapped|Where-Object Name -eq 'Identity')[0];$pool=$manager.ApplicationPools[$identityEntry.SiteName];$pool.Stop()|Out-Null
        for($attempt=0;$attempt -lt 40 -and [string]$pool.State -ne 'Stopped';$attempt++){Start-Sleep -Milliseconds 250};if([string]$pool.State -ne 'Stopped'){throw 'Identity did not stop after clearing its temporary bootstrap settings.'}
        $pool.Start()|Out-Null;$ready=$false
        for($attempt=0;$attempt -lt 30;$attempt++){try{$response=Invoke-WebRequest -Uri ('http://127.0.0.1:'+$identityEntry.Port+'/health') -UseBasicParsing -TimeoutSec 10;if($response.StatusCode -eq 200){$ready=$true;break}}catch{};Start-Sleep -Milliseconds 500}
        if(-not $ready){throw 'Identity did not restart after clearing its temporary bootstrap settings.'}
    }
    foreach($entry in $mapped){$manager.ApplicationPools[$entry.SiteName].AutoStart=$true;$manager.Sites[$entry.SiteName].ServerAutoStart=$true};$manager.CommitChanges()
    $phase='Complete';Save-Result $true 'Nine IIS applications passed HTTP startup checks. Verify database/broker authentication and an administrator login before admitting users. No databases were transferred; administrator bootstrap was requested only when explicitly supplied.'
    Write-Host ('IIS startup checks passed: '+$scheme+'://'+$FrontendIp+':'+$FrontendPort)
    Write-Warning 'Startup checks do not establish business readiness. Verify an administrator account, database contents, RabbitMQ consumers, and authenticated workflows.'
    [pscustomobject]@{Success=$true;ReleasePath=$stagedPath;ResultPath=(Join-Path $stagedPath 'deployment-result.json');FrontendUrl=($scheme+'://'+$FrontendIp+':'+$FrontendPort);BackendBasePort=$BackendBasePort;SitePrefix=$SitePrefix;StartupVerified=$true;AuthenticationVerified=$false;PublicFrontendConfigured=[bool]$SslThumbprint}
} catch {
    $failureMessage=[string]$_.Exception.Message
    if($bootstrapPlain){$failureMessage=$failureMessage.Replace($bootstrapPlain,'[redacted]')}
    foreach($settings in $settingsByName.Values){
        $secrets=@([string](Get-Property (Get-Property $settings 'RabbitMq') 'Password'),[string](Get-Property (Get-Property $settings 'Jwt') 'SigningKey'))
        $connections=Get-Property $settings 'ConnectionStrings';if($connections){$secrets+=@($connections.PSObject.Properties|ForEach-Object {[string]$_.Value})}
        foreach($secret in $secrets){if($secret){$failureMessage=$failureMessage.Replace($secret,'[redacted]')}}
    }
    $failureMessage=$failureMessage -replace '(?i)(password|pwd|signingkey)\s*[=:]\s*[^;\s,]+','$1=[redacted]'
    if($touched){try{
        if($manager){$manager.Dispose()};$manager=New-Object Microsoft.Web.Administration.ServerManager;$config=$manager.GetApplicationHostConfiguration()
        foreach($entry in $mapped){$site=$manager.Sites[$entry.SiteName];$pool=$manager.ApplicationPools[$entry.SiteName];if($site -and [string]$site.State -eq 'Started'){$site.Stop()|Out-Null};if($pool -and [string]$pool.State -eq 'Started'){$pool.Stop()|Out-Null}}
        foreach($entry in $mapped){
            $snapshot=$previous[$entry.Name];$site=$manager.Sites[$entry.SiteName];$pool=$manager.ApplicationPools[$entry.SiteName]
            if($snapshot.Site){$old=$snapshot.Site;$site.ServerAutoStart=$old.AutoStart;$site.Applications['/'].ApplicationPoolName=$old.Pool;$site.Applications['/'].VirtualDirectories['/'].PhysicalPath=$old.Path;$site.Applications['/'].SetAttributeValue('preloadEnabled',$old.Preload);$site.Bindings.Clear();foreach($item in $old.Bindings){$binding=$site.Bindings.Add($item.Info,$item.Protocol);if($item.Protocol -eq 'https'){$binding.CertificateHash=$item.Hash;$binding.CertificateStoreName=$item.Store;$binding.SslFlags=$item.Flags}}}elseif($site){$manager.Sites.Remove($site)}
            if($snapshot.Pool){$old=$snapshot.Pool;$pool.ManagedRuntimeVersion=$old.Runtime;$pool.ManagedPipelineMode=$old.Pipeline;$pool.Enable32BitAppOnWin64=$old.X86;$pool.AutoStart=$old.AutoStart;$pool.StartMode=$old.StartMode;$pool.ProcessModel.IdleTimeout=$old.Idle;$pool.ProcessModel.IdentityType=$old.Identity;$pool.GetCollection('environmentVariables').Clear();foreach($variable in $old.Variables){Add-Variable $pool $variable.Name $variable.Value}}elseif($pool){$manager.ApplicationPools.Remove($pool)}
            foreach($section in $snapshot.Sections){$node=$config.GetSection($section.Section,$entry.SiteName);foreach($key in $section.Values.Keys){$node.SetAttributeValue($key,$section.Values[$key])}}
            if(-not $snapshot.Site){$config.RemoveLocationPath($entry.SiteName)}
        }
        if($null -ne $oldProxy){$config.GetSection('system.webServer/proxy').SetAttributeValue('enabled',$oldProxy)};$manager.CommitChanges()
        foreach($entry in $mapped){$snapshot=$previous[$entry.Name];if($snapshot.Pool -and $snapshot.Pool.Started){$manager.ApplicationPools[$entry.SiteName].Start()|Out-Null};if($snapshot.Site -and $snapshot.Site.Started){$manager.Sites[$entry.SiteName].Start()|Out-Null}}
    }catch{Write-Warning ('Rollback needs administrator inspection. IIS configuration backup: '+$backupName)}}
    Save-Result $false ('Deployment stopped during '+$phase+': '+$failureMessage+'. IIS changes were rolled back where possible; no database reset was attempted.')
    throw ('Server deployment failed during '+$phase+': '+$failureMessage+'. See deployment-result.json and Windows Application logs. Original release files were retained.')
} finally { if($bootstrapRequested -and $createdStage -and -not $bootstrapCleared){Clear-BootstrapSettings};$bootstrapPlain=$null;if($manager){$manager.Dispose()} }
