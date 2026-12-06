#Requires -Version 5.1
<#
.SYNOPSIS
Prepares an isolated local IIS payload, then requests Windows administrator deployment.
.EXAMPLE
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\deploy\Publish-LocalIis.ps1 -ReleasePath .\.artifacts\iis\verified-20261206-02 -PrepareOnly
.NOTES
Local Development hosting only. This copies existing local database/JWT settings
into a new ignored payload. It never changes source settings, databases, or the input release.
Applying the plan requires Windows administrator credentials.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string]$ReleasePath,
    [string]$DeploymentName,
    [switch]$PrepareOnly
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$repositoryRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..')).TrimEnd('\', '/')
$separator = [IO.Path]::DirectorySeparatorChar

function Test-LocalChild([string]$Path, [string]$Parent) {
    $candidate = [IO.Path]::GetFullPath($Path).TrimEnd('\', '/')
    $container = [IO.Path]::GetFullPath($Parent).TrimEnd('\', '/')
    return $candidate.StartsWith($container + $separator, [StringComparison]::OrdinalIgnoreCase)
}

function Assert-LocalNoLinks([string]$Path, [switch]$Tree) {
    $full = [IO.Path]::GetFullPath($Path)
    $cursor = $full
    while ($cursor) {
        if (Test-Path -LiteralPath $cursor) {
            $item = Get-Item -LiteralPath $cursor -Force
            if (($item.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) {
                throw 'Local IIS input/output paths cannot contain junctions or symbolic links.'
            }
        }
        $parent = [IO.Directory]::GetParent($cursor)
        if ($null -eq $parent) { break }
        $cursor = $parent.FullName
    }
    if ($Tree) {
        foreach ($item in Get-ChildItem -LiteralPath $full -Force) {
            if (($item.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) {
                throw 'Local IIS payload content cannot contain junctions or symbolic links.'
            }
            if ($item.PSIsContainer) { Assert-LocalNoLinks $item.FullName -Tree }
        }
    }
}

function Set-LocalProperty($Object, [string]$Name, $Value) {
    $Object | Add-Member -NotePropertyName $Name -NotePropertyValue $Value -Force
}

function Write-LocalJson([string]$Path, $Object) {
    $json = ConvertTo-Json -InputObject $Object -Depth 64
    [IO.File]::WriteAllText($Path, $json, (New-Object Text.UTF8Encoding $false))
}

if ([string]::IsNullOrWhiteSpace($DeploymentName)) {
    $stamp = [DateTimeOffset]::UtcNow.ToOffset([TimeSpan]::FromHours(6)).ToString('yyyyMMdd-HHmmss')
    $DeploymentName = $stamp + '-' + [Guid]::NewGuid().ToString('N').Substring(0, 8)
}
if ($DeploymentName -notmatch '^[A-Za-z0-9][A-Za-z0-9._-]{0,79}$' -or $DeploymentName.EndsWith('.') -or
    $DeploymentName -match '^(CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])(?:\.|$)') {
    throw 'Choose a safe Windows deployment folder name of at most 80 characters.'
}
$ReleasePath = [IO.Path]::GetFullPath($ReleasePath).TrimEnd('\', '/')
if (-not (Test-Path -LiteralPath $ReleasePath -PathType Container)) { throw 'The published release directory does not exist.' }
foreach ($protected in @('src', 'web', 'tests', 'deploy', 'scripts', '.git', '.agents', '.codex', '.aws', '.github')) {
    $protectedPath = Join-Path $repositoryRoot $protected
    if ($ReleasePath -eq $protectedPath -or (Test-LocalChild $ReleasePath $protectedPath)) {
        throw 'ReleasePath must be a published release, outside source and repository metadata directories.'
    }
}
$localRoot = Join-Path $repositoryRoot '.artifacts\iis-local'
$payloadPath = [IO.Path]::GetFullPath((Join-Path $localRoot ('releases\' + $DeploymentName)))
$deploymentPath = [IO.Path]::GetFullPath((Join-Path $localRoot ('deployments\' + $DeploymentName)))
if (-not (Test-LocalChild $payloadPath $localRoot) -or -not (Test-LocalChild $deploymentPath $localRoot) -or
    $payloadPath -eq $ReleasePath -or (Test-LocalChild $payloadPath $ReleasePath)) {
    throw 'The new local IIS payload must be outside the input release and inside its own artifact directory.'
}
Assert-LocalNoLinks $ReleasePath
Assert-LocalNoLinks $payloadPath
Assert-LocalNoLinks $deploymentPath
foreach ($path in @($payloadPath, $deploymentPath)) {
    if (Test-Path -LiteralPath $path) { throw 'This deployment already exists. Choose a new DeploymentName.' }
}
$ports = [ordered]@{ Identity = 8111; Academic = 8112; Students = 8113; Attendance = 8114; Devices = 8115; Accounts = 8116; Exams = 8117; Gateway = 8110 }
$services = @()
$settingsByName = @{}
foreach ($name in $ports.Keys) {
    $folder = $name.ToLowerInvariant()
    $assembly = if ($name -eq 'Gateway') { 'ApiGateway.dll' } else { $name + '.Api.dll' }
    $component = Join-Path $ReleasePath $folder
    foreach ($required in @($assembly, 'web.config')) {
        if (-not (Test-Path -LiteralPath (Join-Path $component $required) -PathType Leaf)) { throw "Published $name is incomplete: $required" }
    }
    Assert-LocalNoLinks $component -Tree
    try { [xml]$backendConfig = Get-Content -LiteralPath (Join-Path $component 'web.config') -Raw -Encoding UTF8 }
    catch { throw "Published $name web.config is invalid XML." }
    if ($null -eq $backendConfig.SelectSingleNode('//aspNetCore')) { throw "Published $name is missing its ASP.NET Core handler." }
    $sourcePath = if ($name -eq 'Gateway') { Join-Path $repositoryRoot 'src\ApiGateway\appsettings.json' }
        else { Join-Path $repositoryRoot ("src\Services\$name\$name.Api\appsettings.json") }
    if (-not (Test-Path -LiteralPath $sourcePath -PathType Leaf)) { throw "Local source settings for $name are missing." }
    try { $settings = Get-Content -LiteralPath $sourcePath -Raw -Encoding UTF8 | ConvertFrom-Json }
    catch { throw "Local source settings for $name are invalid JSON." }
    $settingsByName[$name] = $settings
    $services += [ordered]@{ Name = $name; Folder = $folder; SiteName = ('CareAcademy-Local-' + $name); PoolName = ('CareAcademy-Local-' + $name); Port = [int]$ports[$name]; Assembly = $assembly }
}
$inputFrontend = Join-Path $ReleasePath 'frontend'
if (-not (Test-Path -LiteralPath (Join-Path $inputFrontend 'index.html') -PathType Leaf)) { throw 'Published frontend/index.html is missing.' }
Assert-LocalNoLinks $inputFrontend -Tree
$templatePath = Join-Path $repositoryRoot 'deploy\iis\frontend.web.config.example'
try { [xml]$frontendConfig = Get-Content -LiteralPath $templatePath -Raw -Encoding UTF8 }
catch { throw 'The local frontend configuration template is missing or invalid.' }
$rules = $frontendConfig.SelectSingleNode('/configuration/system.webServer/rewrite/rules')
$httpsRule = $frontendConfig.SelectSingleNode('//rule[@name="Public HTTPS"]')
$apiAction = $frontendConfig.SelectSingleNode('//rule[@name="Backend API"]/action')
$healthAction = $frontendConfig.SelectSingleNode('//rule[@name="Gateway liveness"]/action')
if ($null -eq $rules -or $null -eq $apiAction -or $null -eq $healthAction) { throw 'The frontend proxy template is incomplete.' }
if ($null -ne $httpsRule) { $null = $rules.RemoveChild($httpsRule) }
$apiAction.SetAttribute('url', 'http://127.0.0.1:8110/{R:0}')
$healthAction.SetAttribute('url', 'http://127.0.0.1:8110/health')
foreach ($comment in @($frontendConfig.SelectNodes('//comment()'))) { $null = $comment.ParentNode.RemoveChild($comment) }

# All validation above is read-only. New output folders are never reused or overwritten.
New-Item -ItemType Directory -Path $payloadPath -Force | Out-Null
New-Item -ItemType Directory -Path $deploymentPath -Force | Out-Null
foreach ($service in $services) {
    $name = $service.Name
    $destination = Join-Path $payloadPath $service.Folder
    Copy-Item -LiteralPath (Join-Path $ReleasePath $service.Folder) -Destination $destination -Recurse
    $settings = $settingsByName[$name]
    Set-LocalProperty $settings 'BootstrapAdmin' ([pscustomobject]@{ Email = ''; FullName = ''; Password = '' })
    foreach ($flag in @('StudentDemoData', 'AcademicDemoData', 'AttendanceDemoData')) {
        Set-LocalProperty $settings $flag ([pscustomobject]@{ Enabled = $false })
    }
    $serviceUrls = [pscustomobject]@{}
    foreach ($target in $ports.Keys | Where-Object { $_ -ne 'Gateway' }) {
        Set-LocalProperty $serviceUrls $target ('http://127.0.0.1:' + $ports[$target] + '/')
    }
    Set-LocalProperty $settings 'ServiceUrls' $serviceUrls
    if ($name -eq 'Gateway') {
        if ($null -eq $settings.PSObject.Properties['ReverseProxy']) { throw 'The Gateway configuration has no ReverseProxy section.' }
        foreach ($target in $ports.Keys | Where-Object { $_ -ne 'Gateway' }) {
            $cluster = $settings.ReverseProxy.Clusters.PSObject.Properties[$target.ToLowerInvariant()]
            if ($null -eq $cluster) { throw 'The Gateway configuration is missing an expected service cluster.' }
            $destinations = [pscustomobject]@{ d1 = [pscustomobject]@{ Address = ('http://127.0.0.1:' + $ports[$target] + '/') } }
            Set-LocalProperty $cluster.Value 'Destinations' $destinations
        }
    }
    Write-LocalJson (Join-Path $destination 'appsettings.json') $settings
    foreach ($file in Get-ChildItem -LiteralPath $destination -File -Force) {
        if ($file.Name -match '^appsettings\..+\.json$') {
            $resolved = [IO.Path]::GetFullPath($file.FullName)
            if (-not (Test-LocalChild $resolved $payloadPath)) { throw 'Configuration cleanup escaped the new local payload.' }
            Assert-LocalNoLinks $resolved
            Remove-Item -LiteralPath $resolved -Force -Confirm:$false
        }
    }
}
Copy-Item -LiteralPath $inputFrontend -Destination (Join-Path $payloadPath 'frontend') -Recurse
$frontendConfig.Save((Join-Path $payloadPath 'frontend\web.config'))
$services += [ordered]@{ Name = 'Web'; Folder = 'frontend'; SiteName = 'CareAcademy-Local-Web'; PoolName = 'CareAcademy-Local-Web'; Port = 8180; Assembly = $null }
$nativeManifest = Join-Path $env:TEMP 'care-main-audit-20261206\processes.json'
if (-not (Test-Path -LiteralPath $nativeManifest -PathType Leaf)) { $nativeManifest = $null }
$plan = [ordered]@{
    schemaVersion = 1
    deploymentName = $DeploymentName
    repositoryRoot = $repositoryRoot
    releasePath = $payloadPath
    mode = 'LocalDevelopment'
    frontendUrl = 'http://localhost:8180'
    frontendPort = 8180
    gatewayPort = 8110
    compatibilityGatewayPort = 5000
    preparedBySid = [Security.Principal.WindowsIdentity]::GetCurrent().User.Value
    nativeManifestPath = $nativeManifest
    services = $services
}
$planPath = Join-Path $deploymentPath 'plan.json'
Write-LocalJson $planPath $plan
Write-Host "Local IIS payload prepared. Plan: $planPath"
$prepared = [pscustomobject]@{ PlanPath = $planPath; ReleasePath = $payloadPath; FrontendUrl = $plan.frontendUrl }
if ($PrepareOnly) { $prepared; return }

$installer = Join-Path $PSScriptRoot 'Install-LocalIis.ps1'
if (-not (Test-Path -LiteralPath $installer -PathType Leaf)) { throw "The administrator deployment script is missing. Prepared plan: $planPath" }
$isAdministrator = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
if ($isAdministrator) {
    & $installer -PlanPath $planPath
} else {
    Write-Host 'Windows administrator credentials are required to install IIS components and apply this plan.'
    $quotedInstaller = "'" + $installer.Replace("'", "''") + "'"
    $quotedPlan = "'" + $planPath.Replace("'", "''") + "'"
    $command = '& ' + $quotedInstaller + ' -PlanPath ' + $quotedPlan
    $encodedCommand = [Convert]::ToBase64String([Text.Encoding]::Unicode.GetBytes($command))
    $powershell = Join-Path $PSHOME 'powershell.exe'
    $process = Start-Process -FilePath $powershell -ArgumentList @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-EncodedCommand', $encodedCommand) -Verb RunAs -WindowStyle Hidden -Wait -PassThru
    if ($process.ExitCode -ne 0) { throw 'The elevated IIS deployment did not complete. Inspect result.json beside plan.json.' }
}
$resultPath = Join-Path $deploymentPath 'result.json'
if (-not (Test-Path -LiteralPath $resultPath -PathType Leaf)) { throw 'No IIS deployment result was produced.' }
$result = Get-Content -LiteralPath $resultPath -Raw -Encoding UTF8 | ConvertFrom-Json
if (-not $result.success) { throw 'IIS deployment did not succeed. Inspect result.json beside plan.json.' }
$prepared
