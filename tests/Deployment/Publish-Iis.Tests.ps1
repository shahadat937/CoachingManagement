#requires -Version 5.1
<#
Self-contained publishing integration checks. Native build tools are replaced only
inside temporary fixture repositories; no IIS sites or application data are touched.
#>
[CmdletBinding()]
param([switch]$KeepFixtures)

$ErrorActionPreference = 'Stop'
$repoRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
$sourceScript = Join-Path $repoRoot 'deploy/Publish-Iis.ps1'
$sourceConfig = Join-Path $repoRoot 'deploy/iis/frontend.web.config.example'
if (-not (Test-Path -LiteralPath $sourceScript -PathType Leaf)) { throw 'Publish-Iis.ps1 is missing.' }

$tempRoot = [IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd('\', '/')
$fixtureRoot = Join-Path $tempRoot ('care-iis-publish-tests-' + [Guid]::NewGuid().ToString('N'))
$powershell = Join-Path $PSHOME 'powershell.exe'
$assertions = [Collections.Generic.List[string]]::new()
$junctions = [Collections.Generic.List[string]]::new()

function Assert-Publish([bool]$Condition, [string]$Message) {
    if (-not $Condition) { throw $Message }
    $assertions.Add($Message)
}

function Write-FixtureFile([string]$Path, [string]$Content) {
    [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($Path)) | Out-Null
    [IO.File]::WriteAllText($Path, $Content, [Text.UTF8Encoding]::new($false))
}

$fakeTool = @'
$ErrorActionPreference = 'Stop'
$tool = [string]$args[0]
$arguments = @()
if ($args.Count -gt 1) { $arguments = @($args[1..($args.Count - 1)]) }
$record = [pscustomobject]@{ Tool = $tool; Arguments = $arguments }
[IO.File]::AppendAllText($env:CARE_IIS_PUBLISH_TEST_COMMANDS, ($record | ConvertTo-Json -Compress) + [Environment]::NewLine)
if ($arguments -contains '--version') {
    if ($tool -eq 'dotnet') { '10.0.100' } else { '10.9.0' }
    exit 0
}
if ($tool -eq 'dotnet' -and $arguments[0] -eq 'publish') {
    if ($env:CARE_IIS_PUBLISH_TEST_FAIL -eq 'dotnet-publish') { exit 42 }
    $outputIndex = [Array]::IndexOf($arguments, '--output')
    if ($outputIndex -lt 0) { $outputIndex = [Array]::IndexOf($arguments, '-o') }
    if ($outputIndex -lt 0) { throw 'Publish command must provide an output directory.' }
    $output = [string]$arguments[$outputIndex + 1]
    [IO.Directory]::CreateDirectory($output) | Out-Null
    $assembly = [IO.Path]::GetFileNameWithoutExtension([string]$arguments[1])
    [IO.File]::WriteAllText((Join-Path $output ($assembly + '.dll')), ('fixture binary ' + $assembly))
    [IO.File]::WriteAllText((Join-Path $output ($assembly + '.runtimeconfig.json')), '{"runtimeOptions":{"tfm":"net10.0","framework":{"name":"Microsoft.AspNetCore.App","version":"10.0.0"}}}')
    [IO.File]::WriteAllText((Join-Path $output 'web.config'), ('<configuration><system.webServer><aspNetCore processPath="dotnet" arguments=".\' + $assembly + '.dll" hostingModel="inprocess" /></system.webServer></configuration>'))
    $settings = @{
        Jwt = @{ Issuer = 'FixtureIssuer'; Audience = 'FixtureAudience'; SigningKey = 'fixture-jwt-secret'; AccessTokenLifetimeMinutes = 60 }
        ConnectionStrings = @{ Default = 'Host=localhost;Password=fixture-db-secret'; Mongo = 'mongodb://fixture:fixture-mongo-secret@localhost/' }
        RabbitMq = @{ Host = 'localhost'; User = 'guest'; Password = 'fixture-rabbit-secret'; VirtualHost = 'fixture' }
        BootstrapAdmin = @{ Email = 'fixture@example.test'; FullName = 'Fixture'; Password = 'fixture-bootstrap-secret' }
        Logging = @{ LogLevel = @{ Default = 'Information' } }
        AllowedHosts = '*'
    }
    [IO.File]::WriteAllText((Join-Path $output 'appsettings.json'), ($settings | ConvertTo-Json -Depth 8))
    [IO.File]::WriteAllText((Join-Path $output 'appsettings.Development.json'), '{"Secret":"fixture-development-secret"}')
    [IO.File]::WriteAllText((Join-Path $output 'appsettings.Production.json'), '{"Secret":"fixture-production-secret"}')
}
if ($tool -eq 'npm' -and $arguments -contains 'build') {
    if ($env:CARE_IIS_PUBLISH_TEST_FAIL -eq 'npm-build') { exit 43 }
    $outputIndex = [Array]::IndexOf($arguments, '--output-path')
    if ($outputIndex -lt 0) { throw 'Angular build must use an isolated output path.' }
    $output = Join-Path ([string]$arguments[$outputIndex + 1]) 'browser'
    [IO.Directory]::CreateDirectory((Join-Path $output 'assets')) | Out-Null
    [IO.File]::WriteAllText((Join-Path $output 'index.html'), '<!doctype html><html><body>Fixture frontend</body></html>')
    [IO.File]::WriteAllText((Join-Path $output 'main.js'), 'console.log("fixture");')
    [IO.File]::WriteAllText((Join-Path $output 'assets/logo.svg'), '<svg xmlns="http://www.w3.org/2000/svg"/>')
}
if ($tool -eq 'npm' -and $arguments[0] -eq 'ci') {
    $fixture = [IO.Path]::GetDirectoryName($env:CARE_IIS_PUBLISH_TEST_COMMANDS)
    [IO.Directory]::CreateDirectory((Join-Path $fixture 'web/coaching-web/node_modules')) | Out-Null
}
exit 0
'@

function New-PublishFixture([string]$Name) {
    $root = Join-Path $fixtureRoot $Name
    [IO.Directory]::CreateDirectory((Join-Path $root 'deploy/iis')) | Out-Null
    Copy-Item -LiteralPath $sourceScript -Destination (Join-Path $root 'deploy/Publish-Iis.ps1')
    Copy-Item -LiteralPath $sourceConfig -Destination (Join-Path $root 'deploy/iis/frontend.web.config.example')
    Copy-Item -LiteralPath (Join-Path $repoRoot 'deploy/IIS-PUBLISHING.md') -Destination (Join-Path $root 'deploy/IIS-PUBLISHING.md')
    Write-FixtureFile (Join-Path $root 'CoachingManagement.sln') 'Fixture solution handled by the fake build tool.'
    foreach ($service in @('Identity', 'Academic', 'Students', 'Attendance', 'Devices', 'Accounts', 'Exams')) {
        $project = Join-Path $root ("src/Services/$service/$service.Api/$service.Api.csproj")
        Write-FixtureFile $project '<Project Sdk="Microsoft.NET.Sdk.Web"><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>'
    }
    Write-FixtureFile (Join-Path $root 'src/ApiGateway/ApiGateway.csproj') '<Project Sdk="Microsoft.NET.Sdk.Web"><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>'
    Write-FixtureFile (Join-Path $root 'web/coaching-web/package.json') '{"name":"publish-fixture","version":"1.0.0","scripts":{"build":"fake","test":"fake"}}'
    Write-FixtureFile (Join-Path $root 'web/coaching-web/package-lock.json') '{"name":"publish-fixture","version":"1.0.0","lockfileVersion":3,"packages":{}}'
    Write-FixtureFile (Join-Path $root 'web/coaching-web/angular.json') '{"version":1,"projects":{"coaching-web":{"architect":{"build":{"builder":"@angular-devkit/build-angular:application","options":{"outputPath":"dist/coaching-web"}}}}}}'
    [IO.Directory]::CreateDirectory((Join-Path $root 'web/coaching-web/node_modules')) | Out-Null
    Write-FixtureFile (Join-Path $root 'shims/FakeTool.ps1') $fakeTool
    foreach ($tool in @('dotnet', 'npm')) {
        $batch = '@echo off' + [Environment]::NewLine + '"' + $powershell + '" -NoLogo -NoProfile -ExecutionPolicy Bypass -File "%~dp0FakeTool.ps1" ' + $tool + ' %*' + [Environment]::NewLine + 'exit /b %errorlevel%' + [Environment]::NewLine
        Write-FixtureFile (Join-Path $root ('shims/' + $tool + '.cmd')) $batch
    }
    return [pscustomobject]@{
        Root = $root
        Script = (Join-Path $root 'deploy/Publish-Iis.ps1')
        Output = (Join-Path $root 'artifacts')
        Commands = (Join-Path $root 'commands.jsonl')
        Shims = (Join-Path $root 'shims')
    }
}

function Invoke-PublishFixture($Fixture, [string[]]$ExtraArguments = @(), [string]$Failure = '', [string]$Domain = 'academy.example.test', [string]$Output = '') {
    if (-not $Output) { $Output = $Fixture.Output }
    $variables = @('PATH', 'CARE_IIS_PUBLISH_TEST_COMMANDS', 'CARE_IIS_PUBLISH_TEST_FAIL')
    $saved = @{}
    foreach ($key in $variables) { $saved[$key] = [Environment]::GetEnvironmentVariable($key, 'Process') }
    $previousPreference = $ErrorActionPreference
    try {
        $env:PATH = $Fixture.Shims + [IO.Path]::PathSeparator + $env:PATH
        $env:CARE_IIS_PUBLISH_TEST_COMMANDS = $Fixture.Commands
        $env:CARE_IIS_PUBLISH_TEST_FAIL = $Failure
        $ErrorActionPreference = 'Continue'
        $outputLines = @(& $powershell -NoLogo -NoProfile -ExecutionPolicy Bypass -File $Fixture.Script -Domain $Domain -OutputRoot $Output -ReleaseName 'release-one' @ExtraArguments 2>&1)
        $code = $LASTEXITCODE
        return [pscustomobject]@{ Code = $code; Output = ($outputLines | Out-String) }
    } finally {
        $ErrorActionPreference = $previousPreference
        foreach ($key in $variables) { [Environment]::SetEnvironmentVariable($key, $saved[$key], 'Process') }
    }
}

function Read-PublishCommands($Fixture) {
    if (Test-Path -LiteralPath $Fixture.Commands) {
        foreach ($line in Get-Content -LiteralPath $Fixture.Commands -Encoding UTF8) {
            if ($line) { $line | ConvertFrom-Json }
        }
    }
}

function Assert-PublishSucceeded($Result) {
    Assert-Publish ($Result.Code -eq 0) ('Publishing fixture failed: ' + $Result.Output)
}

try {
    $success = New-PublishFixture 'success with spaces'
    Assert-PublishSucceeded (Invoke-PublishFixture $success)
    $release = Join-Path $success.Output 'release-one'
    $components = @('identity', 'academic', 'students', 'attendance', 'devices', 'accounts', 'exams', 'gateway', 'frontend')
    foreach ($component in $components) {
        Assert-Publish (Test-Path -LiteralPath (Join-Path $release $component) -PathType Container) ('Packaged component: ' + $component)
    }
    Assert-Publish (Test-Path -LiteralPath (Join-Path $release 'frontend/index.html')) 'Angular browser output is at the frontend root.'
    Assert-Publish (-not (Test-Path -LiteralPath (Join-Path $release '.frontend-build'))) 'Temporary frontend build output is excluded.'
    foreach ($component in $components | Where-Object { $_ -ne 'frontend' }) {
        $settingsPath = Join-Path $release ($component + '/appsettings.json')
        $settings = Get-Content -LiteralPath $settingsPath -Raw | ConvertFrom-Json
        Assert-Publish ($null -eq $settings.ConnectionStrings) ('Removed all connection strings: ' + $component)
        Assert-Publish ([string]::IsNullOrEmpty($settings.Jwt.SigningKey)) ('Removed JWT signing key: ' + $component)
        Assert-Publish ($null -eq $settings.BootstrapAdmin) ('Removed bootstrap credentials: ' + $component)
        Assert-Publish ([string]::IsNullOrEmpty($settings.RabbitMq.User) -and [string]::IsNullOrEmpty($settings.RabbitMq.Password)) ('Blanked broker credentials: ' + $component)
        Assert-Publish ($settings.Jwt.Issuer -eq 'FixtureIssuer') ('Preserved non-secret settings: ' + $component)
        Assert-Publish (-not (Test-Path -LiteralPath (Join-Path $release ($component + '/appsettings.Development.json')))) ('Removed development settings: ' + $component)
        Assert-Publish (-not (Test-Path -LiteralPath (Join-Path $release ($component + '/appsettings.Production.json')))) ('Removed copied production overrides: ' + $component)
    }
    [xml]$frontendConfig = Get-Content -LiteralPath (Join-Path $release 'frontend/web.config') -Raw
    $rules = @($frontendConfig.configuration.'system.webServer'.rewrite.rules.rule)
    $redirect = $rules | Where-Object name -eq 'Public HTTPS'
    $api = $rules | Where-Object name -eq 'Backend API'
    Assert-Publish ($redirect.action.url -eq 'https://academy.example.test/{R:1}') 'Public HTTPS redirect contains the requested hostname.'
    Assert-Publish ($api.action.url -eq 'http://127.0.0.1:5000/{R:0}' -and $api.action.appendQueryString -eq 'true') 'API proxy retains the original path and query string.'
    $commands = @(Read-PublishCommands $success)
    $publishCommands = @($commands | Where-Object { $_.Tool -eq 'dotnet' -and $_.Arguments[0] -eq 'publish' })
    Assert-Publish ($publishCommands.Count -eq 8) 'Exactly eight backend projects were published.'
    Assert-Publish (@($publishCommands | Where-Object { $_.Arguments -notcontains 'win-x64' }).Count -eq 0) 'Every backend targets Windows x64.'
    Assert-Publish (@($commands | Where-Object { $_.Tool -eq 'dotnet' -and $_.Arguments[0] -eq 'test' }).Count -eq 1) 'Backend tests run by default.'
    Assert-Publish (@($commands | Where-Object { $_.Tool -eq 'npm' -and $_.Arguments -contains 'test' }).Count -eq 1) 'Frontend tests run by default.'
    Assert-Publish (@($commands | Where-Object { $_.Tool -eq 'npm' -and $_.Arguments[0] -eq 'ci' }).Count -eq 0) 'Installed frontend dependencies are preserved by default.'

    $manifestPath = Join-Path $release 'release.json'
    Assert-Publish (Test-Path -LiteralPath $manifestPath -PathType Leaf) 'Release manifest is present.'
    $manifest = Get-Content -LiteralPath $manifestPath -Raw | ConvertFrom-Json
    Assert-Publish (@($manifest.files).Count -gt 0) 'Manifest inventories the packaged files.'
    Assert-Publish ($manifest.tests.backend -eq 'Passed' -and $manifest.tests.frontend -eq 'Passed') 'Manifest records successful backend and frontend tests.'
    Assert-Publish (@($manifest.components).Count -eq 9) 'Manifest lists all nine deployable applications.'
    foreach ($file in $manifest.files) {
        $relative = [string]$file.path
        if (-not $relative) { $relative = [string]$file.relativePath }
        $hash = [string]$file.sha256
        $path = Join-Path $release $relative
        Assert-Publish ($relative -and (Test-Path -LiteralPath $path -PathType Leaf)) ('Manifest file exists: ' + $relative)
        Assert-Publish ((Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash -eq $hash) ('Manifest hash matches: ' + $relative)
        Assert-Publish ((Get-Item -LiteralPath $path).Length -eq $file.size) ('Manifest file size matches: ' + $relative)
    }
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $archivePath = Join-Path $success.Output 'release-one.zip'
    Assert-Publish (Test-Path -LiteralPath $archivePath -PathType Leaf) 'A release ZIP was produced.'
    $archive = [IO.Compression.ZipFile]::OpenRead($archivePath)
    try {
        $entries = @($archive.Entries | ForEach-Object { $_.FullName })
        Assert-Publish (@($entries | Where-Object { $_.Contains('\') }).Count -eq 0) 'ZIP uses standard forward-slash entry paths.'
        Assert-Publish ($entries -contains 'frontend/index.html' -and $entries -contains 'identity/Identity.Api.dll' -and $entries -contains 'release.json') 'ZIP entries contain deployable component paths.'
        Assert-Publish (@($entries | Where-Object { $_ -match '(^|/)\.frontend-build/' }).Count -eq 0) 'ZIP excludes temporary frontend build files.'
    } finally { $archive.Dispose() }

    $skip = New-PublishFixture 'skip-tests'
    [IO.Directory]::Delete((Join-Path $skip.Root 'web/coaching-web/node_modules'))
    Assert-PublishSucceeded (Invoke-PublishFixture $skip @('-SkipTests', '-SkipArchive', '-InstallDependencies'))
    $skipCommands = @(Read-PublishCommands $skip)
    Assert-Publish (@($skipCommands | Where-Object { $_.Arguments -contains 'test' }).Count -eq 0) 'SkipTests runs neither test suite.'
    Assert-Publish (@($skipCommands | Where-Object { $_.Tool -eq 'npm' -and $_.Arguments[0] -eq 'ci' }).Count -eq 1) 'InstallDependencies explicitly runs npm ci.'
    $skipManifest = Get-Content -LiteralPath (Join-Path $skip.Output 'release-one/release.json') -Raw | ConvertFrom-Json
    Assert-Publish ($skipManifest.tests.backend -eq 'Skipped' -and $skipManifest.tests.frontend -eq 'Skipped') 'Manifest declares that both test suites were skipped.'
    Assert-Publish (-not $skipManifest.archiveRequested -and -not (Test-Path -LiteralPath (Join-Path $skip.Output 'release-one.zip'))) 'SkipArchive produces a release folder without a ZIP.'

    $missingDependencies = New-PublishFixture 'missing-dependencies'
    [IO.Directory]::Delete((Join-Path $missingDependencies.Root 'web/coaching-web/node_modules'))
    $result = Invoke-PublishFixture $missingDependencies @('-SkipTests')
    Assert-Publish ($result.Code -ne 0) 'Missing dependencies require explicit installation.'
    Assert-Publish (-not (Test-Path -LiteralPath $missingDependencies.Output)) 'Missing dependencies do not create an incomplete release.'
    Assert-Publish (@(Read-PublishCommands $missingDependencies).Count -eq 0) 'Missing dependencies are detected before build commands run.'

    $whatIf = New-PublishFixture 'what-if'
    Assert-PublishSucceeded (Invoke-PublishFixture $whatIf @('-WhatIf'))
    Assert-Publish (-not (Test-Path -LiteralPath $whatIf.Output)) 'WhatIf creates no output directory.'
    Assert-Publish (@(Read-PublishCommands $whatIf).Count -eq 0) 'WhatIf invokes no build tools.'

    foreach ($kind in @('directory', 'archive', 'staging', 'staging-archive')) {
        $existing = New-PublishFixture ('existing-' + $kind)
        [IO.Directory]::CreateDirectory($existing.Output) | Out-Null
        $target = switch ($kind) {
            'directory' { Join-Path $existing.Output 'release-one' }
            'archive' { Join-Path $existing.Output 'release-one.zip' }
            'staging' { Join-Path $existing.Output '.staging-release-one' }
            'staging-archive' { Join-Path $existing.Output '.staging-release-one.zip' }
        }
        if ($kind -in @('archive', 'staging-archive')) { Write-FixtureFile $target 'Existing archive sentinel' }
        else { [IO.Directory]::CreateDirectory($target) | Out-Null; Write-FixtureFile (Join-Path $target 'sentinel.txt') 'Existing directory sentinel' }
        $result = Invoke-PublishFixture $existing @('-SkipTests')
        Assert-Publish ($result.Code -ne 0) ('Rejected existing output ' + $kind + '.')
        Assert-Publish (@(Read-PublishCommands $existing).Count -eq 0) ('Rejected existing ' + $kind + ' before running tools.')
        if ($kind -in @('archive', 'staging-archive')) { Assert-Publish ((Get-Content -LiteralPath $target -Raw) -eq 'Existing archive sentinel') 'Existing archive was not overwritten.' }
        else { Assert-Publish (Test-Path -LiteralPath (Join-Path $target 'sentinel.txt')) ('Existing ' + $kind + ' contents were retained.') }
    }

    foreach ($domain in @('https://academy.example.test/path', 'academy.example.test:443', '*.example.test')) {
        $badDomain = New-PublishFixture ('invalid-domain-' + [Guid]::NewGuid().ToString('N').Substring(0, 8))
        $result = Invoke-PublishFixture $badDomain @('-SkipTests') '' $domain
        Assert-Publish ($result.Code -ne 0) ('Rejected non-hostname domain: ' + $domain)
        Assert-Publish (-not (Test-Path -LiteralPath $badDomain.Output)) 'Invalid domains create no release output.'
    }

    $sourceOutput = New-PublishFixture 'protected-output'
    $result = Invoke-PublishFixture $sourceOutput @('-SkipTests') '' 'academy.example.test' (Join-Path $sourceOutput.Root 'src/generated')
    Assert-Publish ($result.Code -ne 0) 'Publishing into source directories is rejected.'

    $junctionFixture = New-PublishFixture 'junction-output'
    $junctionTarget = Join-Path $junctionFixture.Root 'physical-output'
    $junctionPath = Join-Path $junctionFixture.Root 'linked-output'
    [IO.Directory]::CreateDirectory($junctionTarget) | Out-Null
    $junctionCreated = $false
    try {
        New-Item -ItemType Junction -Path $junctionPath -Target $junctionTarget -ErrorAction Stop | Out-Null
        $junctions.Add($junctionPath)
        $junctionCreated = $true
    } catch { Write-Host 'Junction check skipped: this filesystem does not permit creating a test junction.' }
    if ($junctionCreated) {
        $result = Invoke-PublishFixture $junctionFixture @('-SkipTests') '' 'academy.example.test' $junctionPath
        Assert-Publish ($result.Code -ne 0) 'Output directory junctions are rejected.'
        Assert-Publish (@(Read-PublishCommands $junctionFixture).Count -eq 0) 'Junctions are detected before build commands run.'
        Assert-Publish (@(Get-ChildItem -LiteralPath $junctionTarget -Force).Count -eq 0) 'A rejected junction target remains unchanged.'
    }

    $failed = New-PublishFixture 'native-failure'
    $result = Invoke-PublishFixture $failed @('-SkipTests') 'dotnet-publish'
    Assert-Publish ($result.Code -ne 0) 'A failing native build returns failure.'
    Assert-Publish (-not (Test-Path -LiteralPath (Join-Path $failed.Output 'release-one'))) 'A failed build is not promoted to the release directory.'
    Assert-Publish (-not (Test-Path -LiteralPath (Join-Path $failed.Output 'release-one.zip'))) 'A failed build does not produce a release ZIP.'
    Assert-Publish (Test-Path -LiteralPath (Join-Path $failed.Output '.staging-release-one')) 'Failed staging is retained for inspection.'

    Write-Host ('Publish-Iis integration checks passed: {0} assertions.' -f $assertions.Count)
} finally {
    $resolvedRoot = [IO.Path]::GetFullPath($fixtureRoot)
    if (-not $resolvedRoot.StartsWith($tempRoot + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase) -or [IO.Path]::GetFileName($resolvedRoot) -notmatch '^care-iis-publish-tests-[0-9a-f]{32}$') {
        throw 'Refusing cleanup outside the generated test directory.'
    }
    foreach ($junction in $junctions) {
        $resolvedJunction = [IO.Path]::GetFullPath($junction)
        if (-not $resolvedJunction.StartsWith($resolvedRoot + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) { throw 'Refusing junction cleanup outside the fixture.' }
        if ((Test-Path -LiteralPath $resolvedJunction) -and ((Get-Item -LiteralPath $resolvedJunction -Force).Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) {
            # Non-recursive deletion removes the junction itself, not its target.
            [IO.Directory]::Delete($resolvedJunction)
        }
    }
    if ($KeepFixtures) { Write-Host ('Fixture directory: ' + $resolvedRoot) }
    elseif (Test-Path -LiteralPath $resolvedRoot) { Remove-Item -LiteralPath $resolvedRoot -Recurse -Force }
}
