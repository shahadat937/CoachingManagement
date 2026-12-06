#Requires -Version 5.1
<#
Local IIS preparation checks use temporary fixture repositories only.
They do not load IIS administration libraries, modify IIS, or access application databases.
#>
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
$repositoryRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..'))
$sourceScript = Join-Path $repositoryRoot 'deploy\Publish-LocalIis.ps1'
$sourceTemplate = Join-Path $repositoryRoot 'deploy\iis\frontend.web.config.example'
$tempParent = [IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd('\', '/')
$fixtureRoot = Join-Path $tempParent ('care-local-iis-tests-' + [Guid]::NewGuid().ToString('N'))
$checks = [Collections.Generic.List[string]]::new()
$junctions = [Collections.Generic.List[string]]::new()
$powershell = Join-Path $PSHOME 'powershell.exe'

function Assert-Local([bool]$Condition, [string]$Message) {
    if (-not $Condition) { throw $Message }
    $checks.Add($Message)
}

function Write-TestFile([string]$Path, [string]$Value) {
    [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($Path)) | Out-Null
    [IO.File]::WriteAllText($Path, $Value, [Text.UTF8Encoding]::new($false))
}

function Quote-LocalTest([string]$Value) { return "'" + $Value.Replace("'", "''") + "'" }

function New-LocalFixture([string]$Name) {
    $root = Join-Path $fixtureRoot $Name
    [IO.Directory]::CreateDirectory((Join-Path $root 'deploy\iis')) | Out-Null
    Copy-Item -LiteralPath $sourceScript -Destination (Join-Path $root 'deploy\Publish-LocalIis.ps1')
    Copy-Item -LiteralPath $sourceTemplate -Destination (Join-Path $root 'deploy\iis\frontend.web.config.example')
    $published = Join-Path $root 'published input'
    foreach ($name in @('Identity', 'Academic', 'Students', 'Attendance', 'Devices', 'Accounts', 'Exams', 'Gateway')) {
        $folder = $name.ToLowerInvariant()
        $assembly = if ($name -eq 'Gateway') { 'ApiGateway.dll' } else { $name + '.Api.dll' }
        Write-TestFile (Join-Path $published ($folder + '\' + $assembly)) ('fixture ' + $name)
        Write-TestFile (Join-Path $published ($folder + '\web.config')) ('<configuration><system.webServer><aspNetCore processPath="dotnet" arguments=".\' + $assembly + '" hostingModel="inprocess" /></system.webServer></configuration>')
        Write-TestFile (Join-Path $published ($folder + '\appsettings.Development.json')) '{"Secret":"input-environment-secret"}'
        Write-TestFile (Join-Path $published ($folder + '\appsettings.json')) '{"PublishedMarker":"input settings stay unchanged"}'
        $settings = [ordered]@{
            Jwt = [ordered]@{ Issuer = 'FixtureIssuer'; Audience = 'FixtureAudience'; SigningKey = 'local-fixture-signing-secret' }
            ConnectionStrings = [ordered]@{ Default = 'Host=localhost;Database=fixture;Password=local-fixture-db-secret'; Mongo = 'mongodb://fixture:local-fixture-mongo-secret@localhost/fixture' }
            RabbitMq = [ordered]@{ Host = 'localhost'; User = 'fixture'; Password = 'local-fixture-rabbit-secret' }
            BootstrapAdmin = [ordered]@{ Email = 'fixture@example.test'; FullName = 'Fixture Admin'; Password = 'local-fixture-bootstrap-secret' }
            StudentDemoData = [ordered]@{ Enabled = $true }
            AcademicDemoData = [ordered]@{ Enabled = $true }
            AttendanceDemoData = [ordered]@{ Enabled = $true }
            ServiceUrls = [ordered]@{ Identity = 'http://old-identity:8080'; Academic = 'http://old-academic:8080'; Students = 'http://old-students:8080'; Accounts = 'http://old-accounts:8080' }
        }
        if ($name -eq 'Gateway') {
            $clusters = [ordered]@{}
            foreach ($target in @('identity', 'academic', 'students', 'attendance', 'devices', 'accounts', 'exams')) {
                $clusters[$target] = [ordered]@{ Destinations = [ordered]@{ d1 = [ordered]@{ Address = ('http://' + $target + '-api:8080') }; old = [ordered]@{ Address = 'http://old-destination:8080' } } }
            }
            $settings['ReverseProxy'] = [ordered]@{ Routes = [ordered]@{ students = [ordered]@{ ClusterId = 'students'; Match = [ordered]@{ Path = '/api/students/{**rest}' } } }; Clusters = $clusters }
        }
        $source = if ($name -eq 'Gateway') { Join-Path $root 'src\ApiGateway\appsettings.json' }
            else { Join-Path $root ("src\Services\$name\$name.Api\appsettings.json") }
        Write-TestFile $source ($settings | ConvertTo-Json -Depth 20)
    }
    Write-TestFile (Join-Path $published 'frontend\index.html') '<!doctype html><html>Local fixture</html>'
    Write-TestFile (Join-Path $published 'frontend\assets\logo.svg') '<svg/>'
    Write-TestFile (Join-Path $published 'frontend\web.config') '<configuration/>'
    [IO.Directory]::CreateDirectory((Join-Path $root 'temp')) | Out-Null
    return [pscustomobject]@{ Root = $root; Published = $published }
}

function Invoke-LocalFixture($Fixture, [string]$Name = 'deployment-one', [string]$InputPath = '') {
    if (-not $InputPath) { $InputPath = $Fixture.Published }
    $stdout = Join-Path $Fixture.Root ('stdout-' + [Guid]::NewGuid().ToString('N') + '.txt')
    $stderr = $stdout + '.err'
    $command = '$env:TEMP=' + (Quote-LocalTest (Join-Path $Fixture.Root 'temp')) + '; & ' +
        (Quote-LocalTest (Join-Path $Fixture.Root 'deploy\Publish-LocalIis.ps1')) +
        ' -ReleasePath ' + (Quote-LocalTest $InputPath) + ' -DeploymentName ' + (Quote-LocalTest $Name) + ' -PrepareOnly'
    $encoded = [Convert]::ToBase64String([Text.Encoding]::Unicode.GetBytes($command))
    $process = Start-Process -FilePath $powershell -ArgumentList @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-EncodedCommand', $encoded) -RedirectStandardOutput $stdout -RedirectStandardError $stderr -WindowStyle Hidden -Wait -PassThru
    return [pscustomobject]@{ Code = $process.ExitCode; Output = ((Get-Content -LiteralPath $stdout -Raw -ErrorAction SilentlyContinue) + (Get-Content -LiteralPath $stderr -Raw -ErrorAction SilentlyContinue)); PlanPath = (Join-Path $Fixture.Root ('.artifacts\iis-local\deployments\' + $Name + '\plan.json')); Payload = (Join-Path $Fixture.Root ('.artifacts\iis-local\releases\' + $Name)) }
}

try {
    $fixture = New-LocalFixture 'valid fixture with spaces'
    $sourceHashes = @{}
    foreach ($file in Get-ChildItem -LiteralPath $fixture.Root -File -Recurse) { $sourceHashes[$file.FullName] = (Get-FileHash -LiteralPath $file.FullName).Hash }
    $result = Invoke-LocalFixture $fixture
    if ($result.Code -ne 0) { throw ('Preparation failed: ' + $result.Output) }
    Assert-Local (Test-Path -LiteralPath $result.PlanPath) 'PrepareOnly creates a deployment plan.'
    $plan = Get-Content -LiteralPath $result.PlanPath -Raw | ConvertFrom-Json
    Assert-Local ($plan.mode -eq 'LocalDevelopment' -and $plan.schemaVersion -eq 1) 'Plan states local Development scope.'
    Assert-Local ($plan.services.Count -eq 9) 'The plan contains eight backend applications and a frontend.'
    Assert-Local ($plan.frontendPort -eq 8180 -and $plan.gatewayPort -eq 8110 -and $plan.compatibilityGatewayPort -eq 5000) 'The frontend, Gateway and compatibility port are explicit.'
    Assert-Local ($null -eq $plan.nativeManifestPath) 'No caller native manifest is invented.'
    $portMap = @{ Identity = 8111; Academic = 8112; Students = 8113; Attendance = 8114; Devices = 8115; Accounts = 8116; Exams = 8117; Gateway = 8110; Web = 8180 }
    foreach ($service in $plan.services) {
        Assert-Local ($service.Port -eq $portMap[$service.Name]) ('Correct port for ' + $service.Name)
        Assert-Local ($service.SiteName -eq ('CareAcademy-Local-' + $service.Name) -and $service.PoolName -eq $service.SiteName) ('Dedicated local site/pool for ' + $service.Name)
        if ($service.Name -eq 'Web') { continue }
        $dir = Join-Path $result.Payload $service.Folder
        Assert-Local (Test-Path -LiteralPath (Join-Path $dir $service.Assembly)) ('Copied assembly for ' + $service.Name)
        $settings = Get-Content -LiteralPath (Join-Path $dir 'appsettings.json') -Raw | ConvertFrom-Json
        Assert-Local ($settings.Jwt.SigningKey -eq 'local-fixture-signing-secret') ('Preserves shared local JWT for ' + $service.Name)
        Assert-Local ($settings.ConnectionStrings.Default.Contains('local-fixture-db-secret')) ('Preserves local database configuration for ' + $service.Name)
        Assert-Local ($settings.RabbitMq.Password -eq 'local-fixture-rabbit-secret') ('Preserves local broker configuration for ' + $service.Name)
        Assert-Local ([string]::IsNullOrEmpty($settings.BootstrapAdmin.Email) -and [string]::IsNullOrEmpty($settings.BootstrapAdmin.FullName) -and [string]::IsNullOrEmpty($settings.BootstrapAdmin.Password)) ('Disables bootstrap accounts for ' + $service.Name)
        foreach ($flag in @('StudentDemoData', 'AcademicDemoData', 'AttendanceDemoData')) { Assert-Local (-not $settings.$flag.Enabled) ('Disables ' + $flag + ' for ' + $service.Name) }
        foreach ($target in $portMap.Keys | Where-Object { $_ -notin @('Gateway', 'Web') }) {
            Assert-Local ($settings.ServiceUrls.$target -eq ('http://127.0.0.1:' + $portMap[$target] + '/')) ('Maps ' + $service.Name + ' to local ' + $target)
        }
        Assert-Local (@(Get-ChildItem -LiteralPath $dir -Filter 'appsettings.*.json').Count -eq 0) ('Removes copied environment overrides for ' + $service.Name)
    }
    $gateway = Get-Content -LiteralPath (Join-Path $result.Payload 'gateway\appsettings.json') -Raw | ConvertFrom-Json
    foreach ($target in $portMap.Keys | Where-Object { $_ -notin @('Gateway', 'Web') }) {
        $cluster = $gateway.ReverseProxy.Clusters.($target.ToLowerInvariant())
        Assert-Local ($cluster.Destinations.d1.Address -eq ('http://127.0.0.1:' + $portMap[$target] + '/') -and $cluster.Destinations.PSObject.Properties.Count -eq 1) ('Gateway has one correct destination for ' + $target)
    }
    [xml]$web = Get-Content -LiteralPath (Join-Path $result.Payload 'frontend\web.config') -Raw
    Assert-Local ($null -eq $web.SelectSingleNode('//rule[@name="Public HTTPS"]')) 'Generated local HTTP config has no public HTTPS redirect.'
    Assert-Local ($web.SelectSingleNode('//rule[@name="Backend API"]/action').url -eq 'http://127.0.0.1:8110/{R:0}') 'Frontend forwards the complete API path to IIS Gateway.'
    Assert-Local ($web.SelectSingleNode('//rule[@name="Gateway liveness"]/action').url -eq 'http://127.0.0.1:8110/health') 'Frontend health maps to IIS Gateway.'
    $ruleNames = @($web.configuration.'system.webServer'.rewrite.rules.rule | ForEach-Object name)
    Assert-Local (($ruleNames -join ',') -eq 'Backend API,Gateway liveness,Angular routes') 'API and health rules stay ahead of Angular fallback.'
    $planText = Get-Content -LiteralPath $result.PlanPath -Raw
    Assert-Local ($planText -notmatch 'local-fixture-(signing|db|mongo|rabbit|bootstrap)-secret') 'Deployment plan contains no credentials.'
    Assert-Local ($result.Output -notmatch 'local-fixture-(signing|db|mongo|rabbit|bootstrap)-secret') 'Preparation output contains no credentials.'
    foreach ($path in $sourceHashes.Keys) { Assert-Local ((Get-FileHash -LiteralPath $path).Hash -eq $sourceHashes[$path]) 'Input release and source files stay unchanged.' }
    $again = Invoke-LocalFixture $fixture
    Assert-Local ($again.Code -ne 0) 'An existing deployment is never overwritten.'

    $bad = New-LocalFixture 'missing-assembly'
    [IO.File]::Delete((Join-Path $bad.Published 'accounts\Accounts.Api.dll'))
    $failed = Invoke-LocalFixture $bad
    Assert-Local ($failed.Code -ne 0 -and -not (Test-Path -LiteralPath $failed.PlanPath)) 'Incomplete release fails before producing a plan.'
    Assert-Local (-not (Test-Path -LiteralPath $failed.Payload)) 'Incomplete release creates no payload output.'
    $badName = Invoke-LocalFixture (New-LocalFixture 'unsafe-name') '..\escaped'
    Assert-Local ($badName.Code -ne 0) 'Unsafe deployment names are rejected.'
    $protected = New-LocalFixture 'protected-input'
    $failed = Invoke-LocalFixture $protected 'new-deploy' (Join-Path $protected.Root 'src')
    Assert-Local ($failed.Code -ne 0) 'Source directories cannot be treated as releases.'
    $junctionFixture = New-LocalFixture 'junction-input'
    $linkPath = Join-Path $junctionFixture.Root 'linked-release'
    $linkCreated = $false
    try { New-Item -ItemType Junction -Path $linkPath -Target $junctionFixture.Published -ErrorAction Stop | Out-Null; $junctions.Add($linkPath); $linkCreated = $true }
    catch { Write-Host 'Junction check skipped because the filesystem disallows a test junction.' }
    if ($linkCreated) {
        $failed = Invoke-LocalFixture $junctionFixture 'linked-deploy' $linkPath
        Assert-Local ($failed.Code -ne 0 -and -not (Test-Path -LiteralPath $failed.Payload)) 'Linked input is rejected without following it.'
    }
    Write-Host ('Local IIS preparation checks passed: {0} assertions.' -f $checks.Count)
} finally {
    $resolvedRoot = [IO.Path]::GetFullPath($fixtureRoot)
    if (-not $resolvedRoot.StartsWith($tempParent + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase) -or [IO.Path]::GetFileName($resolvedRoot) -notmatch '^care-local-iis-tests-[0-9a-f]{32}$') { throw 'Refusing cleanup outside the generated fixture root.' }
    foreach ($junction in $junctions) {
        $full = [IO.Path]::GetFullPath($junction)
        if (-not $full.StartsWith($resolvedRoot + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) { throw 'Refusing cleanup of an unexpected junction.' }
        if ((Test-Path -LiteralPath $full) -and ((Get-Item -LiteralPath $full -Force).Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) { [IO.Directory]::Delete($full) }
    }
    if (Test-Path -LiteralPath $resolvedRoot) { Remove-Item -LiteralPath $resolvedRoot -Recurse -Force }
}
