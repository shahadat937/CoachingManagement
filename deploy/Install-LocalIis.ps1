#Requires -Version 5.1
<#
.SYNOPSIS
Applies a prepared Care Academy local-only IIS deployment as a Windows administrator.
.NOTES
Uses existing local application databases. No database reset or account seeding.
#>
[CmdletBinding(SupportsShouldProcess = $true, ConfirmImpact = 'Medium')]
param([Parameter(Mandatory = $true)][string]$PlanPath)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$repositoryRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..')).TrimEnd('\', '/')
$localRoot = Join-Path $repositoryRoot '.artifacts\iis-local'
$PlanPath = [IO.Path]::GetFullPath($PlanPath)
$phase = 'Validation'
$stoppedNative = @()
$nativeProcesses = @()
$nativeManifest = $null
$nativeManifestSnapshot = $null
$mapped = @()
$manager = $null
$backupName = $null
$iisTouched = $false

function Test-InDirectory([string]$Path, [string]$Parent) {
    return [IO.Path]::GetFullPath($Path).StartsWith([IO.Path]::GetFullPath($Parent).TrimEnd('\', '/') + '\', [StringComparison]::OrdinalIgnoreCase)
}

function Assert-NoLinks([string]$Path) {
    $cursor = [IO.Path]::GetFullPath($Path)
    while ($cursor) {
        if (Test-Path -LiteralPath $cursor) {
            if (((Get-Item -LiteralPath $cursor -Force).Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) {
                throw 'Deployment paths cannot contain a junction or symbolic link.'
            }
        }
        $parent = [IO.Directory]::GetParent($cursor)
        if ($null -eq $parent) { break }
        $cursor = $parent.FullName
    }
}

function Save-Result([bool]$Success, [string]$Message) {
    $result = [ordered]@{
        success = $Success; message = $Message; phase = $phase
        frontendUrl = 'http://localhost:8180'; completedAt = [DateTimeOffset]::UtcNow.ToString('O')
        iisBackup = $backupName
        siteUrls = @($mapped | ForEach-Object { [ordered]@{ name = $_.Name; site = $_.ActualSite; url = ('http://localhost:' + $_.Port) } })
    }
    [IO.File]::WriteAllText((Join-Path $stateDirectory 'result.json'), ($result | ConvertTo-Json -Depth 8), [Text.UTF8Encoding]::new($false))
}

function Write-DeploymentLog([string]$Message) {
    $line = [DateTimeOffset]::UtcNow.ToString('O') + ' ' + $Message
    Write-Host $line
    [IO.File]::AppendAllText((Join-Path $stateDirectory 'deployment.log'), $line + [Environment]::NewLine, [Text.UTF8Encoding]::new($false))
}

if (-not (Test-InDirectory $PlanPath (Join-Path $localRoot 'deployments')) -or [IO.Path]::GetFileName($PlanPath) -ne 'plan.json') {
    throw 'Use a plan produced under .artifacts/iis-local/deployments.'
}
Assert-NoLinks $PlanPath
$plan = Get-Content -LiteralPath $PlanPath -Raw -Encoding UTF8 | ConvertFrom-Json
$stateDirectory = [IO.Path]::GetDirectoryName($PlanPath)
$releasePath = [IO.Path]::GetFullPath([string]$plan.releasePath).TrimEnd('\', '/')
if ($plan.schemaVersion -ne 1 -or $plan.mode -ne 'LocalDevelopment' -or
    [IO.Path]::GetFullPath([string]$plan.repositoryRoot).TrimEnd('\', '/') -ne $repositoryRoot -or
    -not (Test-InDirectory $releasePath (Join-Path $localRoot 'releases')) -or
    [IO.Path]::GetFileName($releasePath) -ne [string]$plan.deploymentName -or
    [IO.Path]::GetFileName($stateDirectory) -ne [string]$plan.deploymentName) {
    throw 'The prepared plan does not match this repository and local release.'
}
Assert-NoLinks $releasePath
$expected = [ordered]@{ Identity = 8111; Academic = 8112; Students = 8113; Attendance = 8114; Devices = 8115; Accounts = 8116; Exams = 8117; Gateway = 8110; Web = 8180 }
if (@($plan.services).Count -ne 9 -or $plan.compatibilityGatewayPort -ne 5000) { throw 'Expected nine local IIS applications.' }
foreach ($name in $expected.Keys) {
    $entries = @($plan.services | Where-Object Name -eq $name)
    if ($entries.Count -ne 1) { throw 'Each local application must appear exactly once.' }
    $entry = $entries[0]
    $folder = if ($name -eq 'Web') { 'frontend' } else { $name.ToLowerInvariant() }
    $poolName = 'CareAcademy-Local-' + $name
    if ($entry.Port -ne $expected[$name] -or $entry.Folder -ne $folder -or $entry.PoolName -ne $poolName -or $entry.SiteName -ne $poolName) {
        throw 'The application ports, names, or folders differ from the local deployment contract.'
    }
    $physical = Join-Path $releasePath $folder
    Assert-NoLinks $physical
    if (-not (Test-Path -LiteralPath (Join-Path $physical 'web.config') -PathType Leaf)) { throw 'An application web.config is missing.' }
    [xml]$xml = Get-Content -LiteralPath (Join-Path $physical 'web.config') -Raw
    $assembly = if ($name -eq 'Gateway') { 'ApiGateway.dll' } elseif ($name -eq 'Web') { 'index.html' } else { $name + '.Api.dll' }
    if (-not (Test-Path -LiteralPath (Join-Path $physical $assembly) -PathType Leaf)) { throw 'A published application file is missing.' }
    $mapped += [pscustomobject]@{ Name = $name; Folder = $folder; Port = [int]$entry.Port; PoolName = $poolName; ActualSite = $poolName; Physical = $physical; ExistingSite = $null }
}

if (-not $PSCmdlet.ShouldProcess($releasePath, 'Install missing IIS prerequisites, configure nine loopback sites and cut over owned local backends')) { return }
$isAdmin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
if (-not $isAdmin) {
    Save-Result $false 'Windows administrator credentials are required. No IIS settings or processes were changed.'
    throw 'Run this deployment from an Administrator PowerShell window or accept the Windows administrator credential prompt.'
}
if (-not [Environment]::Is64BitProcess) { throw 'Use 64-bit Administrator PowerShell.' }
Add-Type -Namespace CareAcademy.LocalIis -Name NativePath -MemberDefinition @'
[System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode, SetLastError = true)]
public static extern uint GetLongPathName(string path, System.Text.StringBuilder buffer, uint length);
'@

function Resolve-ProcessFilePath([string]$Path) {
    $buffer = New-Object Text.StringBuilder 32768
    $length = [CareAcademy.LocalIis.NativePath]::GetLongPathName($Path, $buffer, [uint32]$buffer.Capacity)
    if ($length -eq 0 -or $length -ge $buffer.Capacity) { throw 'Could not resolve a native backend executable path.' }
    return [IO.Path]::GetFullPath($buffer.ToString())
}

function Get-SiteRoot($Site) {
    return [IO.Path]::GetFullPath([Environment]::ExpandEnvironmentVariables([string]$Site.Applications['/'].VirtualDirectories['/'].PhysicalPath)).TrimEnd('\', '/')
}

function Test-OwnedSite($Site, [string]$Folder) {
    $path = Get-SiteRoot $Site
    return ((Test-InDirectory $path (Join-Path $repositoryRoot '.artifacts\iis')) -or
        (Test-InDirectory $path (Join-Path $localRoot 'releases'))) -and [IO.Path]::GetFileName($path) -eq $Folder
}

function Test-PortOnSite($Site, [int]$Port) {
    foreach ($binding in $Site.Bindings) {
        if ($binding.Protocol -in @('http', 'https') -and $binding.EndPoint.Port -eq $Port) { return $true }
    }
    return $false
}

function Get-CompatibilityPort($Entry) {
    if ($Entry.Name -eq 'Web') { return $null }
    return ([int]$Entry.Port - 3110)
}

function Add-PoolVariable($Pool, [string]$Name, [string]$Value) {
    $variables = $Pool.GetCollection('environmentVariables')
    $element = $variables.CreateElement('add')
    $element.SetAttributeValue('name', $Name); $element.SetAttributeValue('value', $Value)
    $variables.Add($element)
}

function Install-VerifiedPackage([string]$Name, [string]$Probe) {
    if (Test-Path -LiteralPath $Probe) { Write-DeploymentLog "$Name is already installed."; return }
    $installerRoot = Join-Path $localRoot 'installers'
    $items = Get-Content -LiteralPath (Join-Path $installerRoot 'installers.json') -Raw | ConvertFrom-Json
    $package = @($items | Where-Object Name -eq $Name)
    if ($package.Count -ne 1) { throw 'A required Microsoft installer is missing.' }
    $path = [IO.Path]::GetFullPath([string]$package[0].Path)
    if (-not (Test-InDirectory $path $installerRoot)) { throw 'Installer path escaped its cache.' }
    Assert-NoLinks $path
    $signature = Get-AuthenticodeSignature -LiteralPath $path
    if ($signature.Status -ne 'Valid' -or $signature.SignerCertificate.Subject -notmatch 'O=Microsoft Corporation' -or
        (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash -ne $package[0].Sha256) { throw 'Microsoft installer verification failed.' }
    Write-DeploymentLog "Installing $Name."
    if ($path.EndsWith('.msi', [StringComparison]::OrdinalIgnoreCase)) {
        $log = Join-Path $stateDirectory ($Name + '-installer.log')
        $process = Start-Process -FilePath (Join-Path $env:SystemRoot 'System32\msiexec.exe') -ArgumentList @('/i', ('"' + $path + '"'), '/qn', '/norestart', '/L*v', ('"' + $log + '"')) -WindowStyle Hidden -Wait -PassThru
    } else {
        $process = Start-Process -FilePath $path -ArgumentList @('/install', '/quiet', '/norestart', 'OPT_NO_ANCM=0') -WindowStyle Hidden -Wait -PassThru
    }
    if ($process.ExitCode -notin @(0, 3010)) { throw "$Name installation failed with exit code $($process.ExitCode)." }
    if (-not (Test-Path -LiteralPath $Probe)) { throw "$Name installation has not registered the required component. A Windows restart may be required." }
}

function Restore-NativeProcesses {
    $variables = @('ASPNETCORE_ENVIRONMENT','DOTNET_ENVIRONMENT','ConnectionStrings__Default','ConnectionStrings__Mongo','RabbitMq__VirtualHost',
        'ServiceUrls__Identity','ServiceUrls__Academic','ServiceUrls__Students','ServiceUrls__Accounts','BootstrapAdmin__Email','BootstrapAdmin__FullName','BootstrapAdmin__Password',
        'StudentDemoData__Enabled','AcademicDemoData__Enabled','AttendanceDemoData__Enabled')
    $saved = @{}; foreach ($key in $variables) { $saved[$key] = [Environment]::GetEnvironmentVariable($key, 'Process') }
    $restored = @()
    try {
        $env:ASPNETCORE_ENVIRONMENT = 'Development'; $env:DOTNET_ENVIRONMENT = 'Development'; $env:RabbitMq__VirtualHost = '/'
        $env:ServiceUrls__Identity = 'http://localhost:5001/'; $env:ServiceUrls__Academic = 'http://localhost:5002/'
        $env:ServiceUrls__Students = 'http://localhost:5003/'; $env:ServiceUrls__Accounts = 'http://localhost:5006/'
        foreach ($key in @('BootstrapAdmin__Email','BootstrapAdmin__FullName','BootstrapAdmin__Password')) { [Environment]::SetEnvironmentVariable($key, '', 'Process') }
        foreach ($key in @('StudentDemoData__Enabled','AcademicDemoData__Enabled','AttendanceDemoData__Enabled')) { [Environment]::SetEnvironmentVariable($key, 'false', 'Process') }
        foreach ($native in $stoppedNative) {
            $config = Get-Content -LiteralPath (Join-Path $native.Project 'appsettings.json') -Raw | ConvertFrom-Json
            foreach ($key in @('Default','Mongo')) {
                $value = if ($config.PSObject.Properties['ConnectionStrings'] -and $config.ConnectionStrings.PSObject.Properties[$key]) { [string]$config.ConnectionStrings.$key } else { $null }
                [Environment]::SetEnvironmentVariable(('ConnectionStrings__' + $key), $value, 'Process')
            }
            $child = Start-Process -FilePath $native.Executable -ArgumentList @(('"' + $native.Dll + '"'), '--urls', ('http://localhost:' + $native.Port)) -WorkingDirectory $native.Project -WindowStyle Hidden -PassThru
            $restored += [ordered]@{ Name = $native.Name; Port = $native.Port; ProcessId = $child.Id }
        }
        if ($restored.Count -and $plan.nativeManifestPath) {
            $original = Get-Content -LiteralPath $plan.nativeManifestPath -Raw | ConvertFrom-Json
            $merged = @($original | ForEach-Object {
                $old = $_; $replacement = @($restored | Where-Object { $_.Name -eq $old.Name })
                [ordered]@{ Name = $old.Name; Port = $old.Port; ProcessId = $(if ($replacement.Count) { $replacement[0].ProcessId } else { $old.ProcessId }) }
            })
            ConvertTo-Json -InputObject $merged | Set-Content -LiteralPath $plan.nativeManifestPath -Encoding UTF8
        }
    } finally {
        foreach ($key in $variables) { [Environment]::SetEnvironmentVariable($key, $saved[$key], 'Process') }
    }
}

try {
    Write-DeploymentLog 'Validating existing IIS sites and local backend ownership.'
    Add-Type -Path (Join-Path $env:SystemRoot 'System32\inetsrv\Microsoft.Web.Administration.dll')
    $manager = New-Object Microsoft.Web.Administration.ServerManager
    foreach ($entry in $mapped) {
        $portsToUse = @($entry.Port)
        $compatibilityPort = Get-CompatibilityPort $entry
        if ($null -ne $compatibilityPort) { $portsToUse += $compatibilityPort }
        $matches = @($manager.Sites | Where-Object {
            $site = $_; @($portsToUse | Where-Object { Test-PortOnSite $site $_ }).Count -gt 0
        })
        if ($matches.Count -gt 1) { throw 'A requested local port is spread across multiple existing IIS sites.' }
        $named = $manager.Sites[$entry.ActualSite]
        $candidate = if ($matches.Count) { $matches[0] } else { $named }
        if ($candidate) {
            if (-not (Test-OwnedSite $candidate $entry.Folder)) { throw "Port $($entry.Port) or the planned site name belongs to another IIS application. Nothing was stopped." }
            if ($named -and $named.Name -ne $candidate.Name) { throw 'The planned site name conflicts with another existing site.' }
            if ($candidate.Applications.Count -ne 1 -or $candidate.Applications['/'].VirtualDirectories.Count -ne 1) { throw 'An existing site has additional applications or virtual directories; it needs manual review.' }
            $entry.ActualSite = $candidate.Name
            $entry.ExistingSite = [ordered]@{
                Path = Get-SiteRoot $candidate; Pool = $candidate.Applications['/'].ApplicationPoolName
                Bindings = @($candidate.Bindings | ForEach-Object { [ordered]@{ Protocol = $_.Protocol; Information = $_.BindingInformation } })
                Started = ([string]$candidate.State -eq 'Started')
                AutoStart = $candidate.ServerAutoStart
            }
        }
    }
    foreach ($entry in $mapped) {
        foreach ($site in $manager.Sites) {
            foreach ($application in $site.Applications) {
                if ($application.ApplicationPoolName -eq $entry.PoolName -and $site.Name -notin @($mapped.ActualSite)) {
                    throw 'A planned pool is shared with an unrelated application.'
                }
            }
        }
    }
    if ($plan.nativeManifestPath -and (Test-Path -LiteralPath $plan.nativeManifestPath)) {
        $nativeManifest = [IO.Path]::GetFullPath([string]$plan.nativeManifestPath)
        if ([IO.Path]::GetFileName($nativeManifest) -ne 'processes.json' -or [IO.Path]::GetFileName([IO.Path]::GetDirectoryName($nativeManifest)) -notmatch '^care-main-audit-[0-9]{8}$') {
            throw 'The native-process manifest is not a recognized Care Academy manifest.'
        }
        $nativeTemp = [IO.Directory]::GetParent([IO.Path]::GetDirectoryName($nativeManifest)).FullName
        Assert-NoLinks $nativeManifest
        $nativeManifestSnapshot = [IO.File]::ReadAllText($nativeManifest)
        $nativeManifestItems = $nativeManifestSnapshot | ConvertFrom-Json
        foreach ($native in $nativeManifestItems) {
            if ($native.Name -notin @('Identity','Academic','Students','Attendance','Devices','Accounts','Exams','Gateway')) { throw 'Unknown native process name.' }
            $expectedPort = if ($native.Name -eq 'Gateway') { 5000 } else { 5000 + ([int]$expected[$native.Name] - 8110) }
            if ([int]$native.Port -ne $expectedPort -or [int]$native.ProcessId -le 0) { throw 'Invalid native process ownership record.' }
            $process = Get-CimInstance Win32_Process -Filter ('ProcessId=' + [int]$native.ProcessId)
            if ($null -eq $process) { continue }
            $dllName = if ($native.Name -eq 'Gateway') { 'ApiGateway.dll' } else { $native.Name + '.Api.dll' }
            $dll = Join-Path $nativeTemp ('care-audit-final\' + $native.Name.ToLowerInvariant() + '\' + $dllName)
            $argument = [regex]::Match([string]$process.CommandLine, '"([^"]+\.dll)"', [Text.RegularExpressions.RegexOptions]::IgnoreCase)
            $actualDll = if ($argument.Success) { $argument.Groups[1].Value } else { '' }
            if (-not $actualDll -or (Resolve-ProcessFilePath $actualDll) -ne (Resolve-ProcessFilePath $dll) -or $process.CommandLine -notlike ('*http://localhost:' + $expectedPort + '*') -or
                [IO.Path]::GetFileName([string]$process.ExecutablePath) -ne 'dotnet.exe') { throw 'An existing native process no longer matches its ownership manifest.' }
            $project = if ($native.Name -eq 'Gateway') { Join-Path $repositoryRoot 'src\ApiGateway' }
                else { Join-Path $repositoryRoot ('src\Services\' + $native.Name + '\' + $native.Name + '.Api') }
            $nativeProcesses += [pscustomobject]@{ Name = $native.Name; Port = $expectedPort; ProcessId = [int]$native.ProcessId; Dll = $actualDll; Executable = [string]$process.ExecutablePath; Project = $project }
        }
    }
    foreach ($port in @(@($expected.Values) + @(5000..5007))) {
        foreach ($listener in @(Get-NetTCPConnection -State Listen -LocalPort $port -ErrorAction SilentlyContinue)) {
            if ([int]$listener.OwningProcess -ne 4 -and [int]$listener.OwningProcess -notin @($nativeProcesses.ProcessId)) { throw "Port $port belongs to an unrecognized process." }
        }
    }

    $phase = 'Prerequisites'
    $backupName = 'CareAcademy-Local-' + [DateTimeOffset]::UtcNow.ToString('yyyyMMdd-HHmmss')
    & (Join-Path $env:SystemRoot 'System32\inetsrv\appcmd.exe') add backup $backupName | Out-Null
    if ($LASTEXITCODE -ne 0) { throw 'Could not create an administrator-protected IIS configuration backup.' }
    $iisTouched = $true
    foreach ($entry in $mapped | Where-Object ExistingSite) {
        $manager.Sites[$entry.ActualSite].Stop() | Out-Null
        $manager.Sites[$entry.ActualSite].ServerAutoStart = $false
    }
    $manager.CommitChanges()
    $manager.Dispose(); $manager = $null
    Install-VerifiedPackage 'HostingBundle' (Join-Path $env:ProgramFiles 'IIS\Asp.Net Core Module\V2\aspnetcorev2.dll')
    Install-VerifiedPackage 'UrlRewrite' (Join-Path $env:SystemRoot 'System32\inetsrv\rewrite.dll')
    Install-VerifiedPackage 'Arr' (Join-Path $env:ProgramFiles 'IIS\Application Request Routing\requestRouter.dll')
    if (Get-Command Install-WindowsFeature -ErrorAction SilentlyContinue) {
        $feature = Install-WindowsFeature -Name Web-Static-Content,Web-Default-Doc,Web-AppInit
        if (-not $feature.Success) { throw 'Required IIS role services could not be enabled.' }
    } else {
        foreach ($name in @('IIS-StaticContent','IIS-DefaultDocument','IIS-ApplicationInit')) {
            $feature = Get-WindowsOptionalFeature -Online -FeatureName $name
            if ($feature.State -ne 'Enabled') { Enable-WindowsOptionalFeature -Online -FeatureName $name -All -NoRestart | Out-Null }
        }
    }

    $phase = 'IisConfiguration'
    $manager = New-Object Microsoft.Web.Administration.ServerManager
    foreach ($entry in $mapped) {
        $pool = $manager.ApplicationPools[$entry.PoolName]
        if ($pool) {
            if ([string]$pool.State -eq 'Started') {
                $pool.Stop() | Out-Null
                for ($attempt = 0; $attempt -lt 40 -and [string]$pool.State -ne 'Stopped'; $attempt++) { Start-Sleep -Milliseconds 250 }
                if ([string]$pool.State -ne 'Stopped') { throw 'A previously owned application pool did not stop.' }
            }
        } else { $pool = $manager.ApplicationPools.Add($entry.PoolName) }
        $pool.ManagedRuntimeVersion = ''; $pool.ManagedPipelineMode = 'Integrated'; $pool.Enable32BitAppOnWin64 = $false
        $pool.AutoStart = $false; $pool.StartMode = 'AlwaysRunning'; $pool.ProcessModel.IdleTimeout = [TimeSpan]::Zero
        $pool.ProcessModel.IdentityType = 'ApplicationPoolIdentity'
        $pool.GetCollection('environmentVariables').Clear()
        Add-PoolVariable $pool 'ASPNETCORE_ENVIRONMENT' 'Development'
        Add-PoolVariable $pool 'DOTNET_ENVIRONMENT' 'Development'
        foreach ($flag in @('StudentDemoData','AcademicDemoData','AttendanceDemoData')) { Add-PoolVariable $pool ($flag + '__Enabled') 'false' }
        # IIS pool environment values cannot be empty. Bootstrap is disabled in
        # the prepared appsettings.json instead; this pool has no inherited overrides.
        $site = $manager.Sites[$entry.ActualSite]
        if (-not $site) { $site = $manager.Sites.Add($entry.ActualSite, 'http', ('127.0.0.1:' + $entry.Port + ':'), $entry.Physical) }
        $site.ServerAutoStart = $false
        $site.Applications['/'].ApplicationPoolName = $entry.PoolName
        $site.Applications['/'].VirtualDirectories['/'].PhysicalPath = $entry.Physical
        $site.Applications['/'].SetAttributeValue('preloadEnabled', $true)
        $site.Bindings.Clear()
        $site.Bindings.Add(('127.0.0.1:' + $entry.Port + ':'), 'http') | Out-Null
        $site.Bindings.Add(('[::1]:' + $entry.Port + ':'), 'http') | Out-Null
        $compatibilityPort = Get-CompatibilityPort $entry
        if ($null -ne $compatibilityPort) {
            $site.Bindings.Add(('127.0.0.1:' + $compatibilityPort + ':'), 'http') | Out-Null
            $site.Bindings.Add(('[::1]:' + $compatibilityPort + ':'), 'http') | Out-Null
        }
    }
    $serverConfig = $manager.GetApplicationHostConfiguration()
    $serverConfig.GetSection('system.webServer/proxy').SetAttributeValue('enabled', $true)
    foreach ($entry in $mapped) {
        $anonymous = $serverConfig.GetSection('system.webServer/security/authentication/anonymousAuthentication', $entry.ActualSite)
        $anonymous.SetAttributeValue('enabled', $true); $anonymous.SetAttributeValue('userName', ''); $anonymous.SetAttributeValue('password', '')
        foreach ($type in @('windowsAuthentication','basicAuthentication')) {
            try { $section = $serverConfig.GetSection(('system.webServer/security/authentication/' + $type), $entry.ActualSite) }
            catch { $section = $null }
            if ($section) { $section.SetAttributeValue('enabled', $false) }
        }
        $serverConfig.GetSection('system.webServer/httpErrors', $entry.ActualSite).SetAttributeValue('existingResponse', 'PassThrough')
        foreach ($spec in @(@('modules','WebDAVModule'), @('handlers','WebDAV'))) {
            $collection = $serverConfig.GetSection(('system.webServer/' + $spec[0]), $entry.ActualSite).GetCollection()
            foreach ($element in @($collection)) { if ($element.GetAttributeValue('name') -eq $spec[1]) { $collection.Remove($element) } }
        }
    }
    $manager.CommitChanges()
    foreach ($entry in $mapped) {
        $acl = Get-Acl -LiteralPath $entry.Physical
        $rule = New-Object Security.AccessControl.FileSystemAccessRule(('IIS AppPool\' + $entry.PoolName), 'ReadAndExecute', 'ContainerInherit,ObjectInherit', 'None', 'Allow')
        $acl.SetAccessRule($rule); Set-Acl -LiteralPath $entry.Physical -AclObject $acl
    }

    $phase = 'Cutover'
    foreach ($native in $nativeProcesses) {
        $process = Get-CimInstance Win32_Process -Filter ('ProcessId=' + $native.ProcessId)
        if ($null -eq $process) { continue }
        if ($process.CommandLine -notlike ('*' + $native.Dll + '*')) { throw 'A native process changed before cutover.' }
        Stop-Process -Id $native.ProcessId -ErrorAction Stop
        $stoppedNative += $native
    }
    foreach ($port in @($nativeProcesses.Port)) {
        for ($attempt = 0; $attempt -lt 40; $attempt++) {
            $listeners = @(Get-NetTCPConnection -State Listen -LocalPort $port -ErrorAction SilentlyContinue | Where-Object OwningProcess -ne 4)
            if (-not $listeners.Count) { break }; Start-Sleep -Milliseconds 250
        }
        if ($listeners.Count) { throw 'A native backend port did not become available.' }
    }

    $phase = 'Warmup'
    foreach ($name in @('Identity','Attendance','Academic','Students','Devices','Accounts','Exams','Gateway','Web')) {
        $entry = @($mapped | Where-Object Name -eq $name)[0]
        Write-DeploymentLog ("Starting " + $name + ' on ' + $entry.Port)
        $manager.ApplicationPools[$entry.PoolName].Start() | Out-Null
        $manager.Sites[$entry.ActualSite].Start() | Out-Null
        $ready = $false
        for ($attempt = 0; $attempt -lt 30; $attempt++) {
            try {
                $uri = 'http://127.0.0.1:' + $entry.Port + '/health'
                $response = Invoke-WebRequest -Uri $uri -UseBasicParsing -TimeoutSec 10
                if ($response.StatusCode -eq 200) { $ready = $true; break }
            } catch { }
            Start-Sleep -Milliseconds 500
        }
        if (-not $ready) { throw "$name failed its IIS health check. See Windows Application Event Log for startup details." }
    }
    foreach ($entry in $mapped) {
        $manager.ApplicationPools[$entry.PoolName].AutoStart = $true
        $manager.Sites[$entry.ActualSite].ServerAutoStart = $true
    }
    $manager.CommitChanges()
    $phase = 'Complete'
    Save-Result $true 'All nine applications are running in local IIS; existing local data was retained.'
    Write-DeploymentLog 'Local IIS deployment completed: http://localhost:8180'
    if ($nativeManifest -and $null -ne $nativeManifestSnapshot) {
        try {
            # Retire native ownership metadata only after all IIS work has succeeded.
            if ([IO.File]::ReadAllText($nativeManifest) -cne $nativeManifestSnapshot) {
                throw 'The native process manifest changed during deployment.'
            }
            $nativeBackup = Join-Path $stateDirectory 'native-processes-before-iis.json'
            if (-not (Test-Path -LiteralPath $nativeBackup)) {
                [IO.File]::WriteAllText($nativeBackup, $nativeManifestSnapshot, [Text.UTF8Encoding]::new($false))
            }
            [IO.File]::WriteAllText($nativeManifest, '[]', [Text.UTF8Encoding]::new($false))
        } catch {
            Write-Warning 'IIS is healthy, but the old native process manifest needs to be archived and cleared before it is reused.'
        }
    }
} catch {
    $message = $_.Exception.Message
    Write-DeploymentLog ('Deployment stopped during ' + $phase + ' at script line ' + $_.InvocationInfo.ScriptLineNumber + ': ' + $message)
    if ($stoppedNative.Count) {
        try {
            if ($manager) { $manager.Dispose() }; $manager = New-Object Microsoft.Web.Administration.ServerManager
            foreach ($entry in $mapped) {
                if ($manager.Sites[$entry.ActualSite]) { $manager.Sites[$entry.ActualSite].Stop() | Out-Null }
                if ($manager.ApplicationPools[$entry.PoolName]) { $manager.ApplicationPools[$entry.PoolName].Stop() | Out-Null }
            }
            Restore-NativeProcesses
            Write-DeploymentLog 'Previously owned native backends were restarted after the failed cutover.'
        } catch { Write-DeploymentLog 'Automatic native restart needs administrator inspection.' }
    }
    if ($iisTouched) { try {
        if ($manager) { $manager.Dispose() }; $manager = New-Object Microsoft.Web.Administration.ServerManager
        foreach ($entry in $mapped | Where-Object ExistingSite) {
            $site = $manager.Sites[$entry.ActualSite]
            if (-not $site) { continue }
            $site.Applications['/'].VirtualDirectories['/'].PhysicalPath = $entry.ExistingSite.Path
            $site.Applications['/'].ApplicationPoolName = $entry.ExistingSite.Pool
            $site.ServerAutoStart = $entry.ExistingSite.AutoStart
            $site.Bindings.Clear()
            foreach ($binding in $entry.ExistingSite.Bindings) { $site.Bindings.Add($binding.Information, $binding.Protocol) | Out-Null }
        }
        $manager.CommitChanges()
        foreach ($entry in $mapped | Where-Object ExistingSite) {
            if ($entry.ExistingSite.Started) {
                $pool = $manager.ApplicationPools[$entry.ExistingSite.Pool]
                if ($pool -and [string]$pool.State -eq 'Stopped') { $pool.Start() | Out-Null }
                $manager.Sites[$entry.ActualSite].Start() | Out-Null
            }
        }
    } catch { Write-DeploymentLog 'An adopted IIS site needs inspection; the IIS backup is available to the administrator.' } }
    Save-Result $false $message
    throw
} finally {
    if ($manager) { $manager.Dispose() }
}
