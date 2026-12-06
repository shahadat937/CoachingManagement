#Requires -Version 5.1
<#
.SYNOPSIS
Builds an IIS release for Care Academy without changing IIS or any database.
.EXAMPLE
.\deploy\Publish-Iis.ps1 -Domain academy.example.com -InstallDependencies
.EXAMPLE
.\deploy\Publish-Iis.ps1 -Domain academy.example.com -WhatIf
.NOTES
Windows build machine. Server credentials belong in IIS application-pool settings.
#>
[CmdletBinding(SupportsShouldProcess = $true, ConfirmImpact = 'Low')]
param(
    [Parameter(Mandatory = $true)]
    [string]$Domain,
    [string]$OutputRoot,
    [string]$ReleaseName,
    [switch]$SkipTests,
    [switch]$InstallDependencies,
    [switch]$SkipArchive
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$repositoryRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$frontendRoot = Join-Path $repositoryRoot 'web\coaching-web'
$runtime = 'win-x64'
$configuration = 'Release'
$separator = [IO.Path]::DirectorySeparatorChar

function Test-WithinPath([string]$Path, [string]$Parent) {
    $candidate = [IO.Path]::GetFullPath($Path).TrimEnd('\', '/')
    $container = [IO.Path]::GetFullPath($Parent).TrimEnd('\', '/')
    return $candidate.Equals($container, [StringComparison]::OrdinalIgnoreCase) -or
        $candidate.StartsWith($container + $separator, [StringComparison]::OrdinalIgnoreCase)
}

function Assert-NoReparseAncestor([string]$Path) {
    $cursor = [IO.Path]::GetFullPath($Path)
    while ($cursor) {
        if (Test-Path -LiteralPath $cursor) {
            $item = Get-Item -LiteralPath $cursor -Force
            if (($item.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) {
                throw "Choose an output path without junctions or symbolic links: $cursor"
            }
        }
        $parent = [IO.Directory]::GetParent($cursor)
        if ($null -eq $parent) { break }
        $cursor = $parent.FullName
    }
}

function Assert-NoReparseTree([string]$Path) {
    Assert-NoReparseAncestor $Path
    # Inspect one directory at a time so a junction is rejected before descent.
    foreach ($item in Get-ChildItem -LiteralPath $Path -Force) {
        if (($item.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) {
            throw "Release content cannot contain a junction or symbolic link: $($item.FullName)"
        }
        if ($item.PSIsContainer) { Assert-NoReparseTree $item.FullName }
    }
}

function Write-Utf8([string]$Path, [string]$Content) {
    [IO.File]::WriteAllText($Path, $Content, (New-Object Text.UTF8Encoding $false))
}

function Invoke-BuildTool([string]$Tool, [string[]]$Arguments, [string]$WorkingDirectory, [string]$Label) {
    Write-Host $Label
    Push-Location -LiteralPath $WorkingDirectory
    try {
        & $Tool @Arguments | Out-Host
        if ($LASTEXITCODE -ne 0) { throw "$Label failed (exit code $LASTEXITCODE)." }
    } finally {
        Pop-Location
    }
}

function Assert-StagingChild([string]$Path) {
    $fullPath = [IO.Path]::GetFullPath($Path)
    if (-not (Test-WithinPath $fullPath $stagingPath) -or $fullPath -eq $stagingPath) {
        throw 'A release operation resolved outside its new staging directory.'
    }
    Assert-NoReparseAncestor $fullPath
}

function Clear-PublishedSecrets([string]$ComponentPath) {
    $settingsPath = Join-Path $ComponentPath 'appsettings.json'
    if (-not (Test-Path -LiteralPath $settingsPath -PathType Leaf)) {
        throw "Published appsettings.json is missing: $ComponentPath"
    }
    $settings = Get-Content -LiteralPath $settingsPath -Raw -Encoding UTF8 | ConvertFrom-Json
    $settings.PSObject.Properties.Remove('ConnectionStrings')
    $settings.PSObject.Properties.Remove('BootstrapAdmin')
    if ($null -ne $settings.PSObject.Properties['Jwt']) {
        $settings.Jwt.PSObject.Properties.Remove('SigningKey')
    }
    if ($null -ne $settings.PSObject.Properties['RabbitMq']) {
        # Empty values fail authentication until IIS supplies production credentials.
        # Removing the keys would enable the existing guest/guest fallback instead.
        $settings.RabbitMq | Add-Member -NotePropertyName User -NotePropertyValue '' -Force
        $settings.RabbitMq | Add-Member -NotePropertyName Password -NotePropertyValue '' -Force
    }
    Write-Utf8 $settingsPath ($settings | ConvertTo-Json -Depth 64)
    foreach ($file in Get-ChildItem -LiteralPath $ComponentPath -File -Force) {
        if ($file.Name -match '^appsettings\..+\.json$') {
            Assert-StagingChild $file.FullName
            Remove-Item -LiteralPath $file.FullName -Force -Confirm:$false
        }
    }
}

if ($Domain -ne $Domain.Trim() -or $Domain.Length -gt 253 -or
    $Domain -notmatch '^(?:[A-Za-z0-9](?:[A-Za-z0-9-]{0,61}[A-Za-z0-9])?\.)*[A-Za-z0-9](?:[A-Za-z0-9-]{0,61}[A-Za-z0-9])?$' -or
    [Uri]::CheckHostName($Domain) -ne [UriHostNameType]::Dns) {
    throw 'Domain must be a DNS hostname, for example academy.example.com, without a scheme, path, port, or wildcard.'
}
$Domain = $Domain.ToLowerInvariant()
if ([string]::IsNullOrWhiteSpace($ReleaseName)) {
    $stamp = [DateTimeOffset]::UtcNow.ToOffset([TimeSpan]::FromHours(6)).ToString('yyyyMMdd-HHmmss')
    $ReleaseName = $stamp + '-' + [Guid]::NewGuid().ToString('N').Substring(0, 8)
}
if ($ReleaseName -notmatch '^[A-Za-z0-9][A-Za-z0-9._-]{0,79}$' -or $ReleaseName.EndsWith('.') -or
    $ReleaseName -match '^(CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])(?:\.|$)') {
    throw 'ReleaseName must be a safe Windows folder name of at most 80 characters.'
}
if ([string]::IsNullOrWhiteSpace($OutputRoot)) {
    $OutputRoot = Join-Path $repositoryRoot '.artifacts\iis'
}
$OutputRoot = [IO.Path]::GetFullPath($OutputRoot).TrimEnd('\', '/')
if ([string]::IsNullOrEmpty($OutputRoot) -or $OutputRoot -eq [IO.Path]::GetPathRoot($OutputRoot).TrimEnd('\', '/') -or
    (Test-WithinPath $repositoryRoot $OutputRoot)) {
    throw 'OutputRoot must be a dedicated build directory, rather than a drive root or repository ancestor.'
}
foreach ($protected in @('src', 'web', 'tests', 'deploy', 'scripts', '.git', '.agents', '.codex', '.aws', '.github', '.vs')) {
    if (Test-WithinPath $OutputRoot (Join-Path $repositoryRoot $protected)) {
        throw "OutputRoot must be outside the repository's $protected directory."
    }
}
Assert-NoReparseAncestor $OutputRoot
if ((Test-Path -LiteralPath $OutputRoot) -and -not (Test-Path -LiteralPath $OutputRoot -PathType Container)) {
    throw 'OutputRoot already exists as a file.'
}
$releasePath = Join-Path $OutputRoot $ReleaseName
$stagingPath = Join-Path $OutputRoot ('.staging-' + $ReleaseName)
$archivePath = Join-Path $OutputRoot ($ReleaseName + '.zip')
$stagingArchive = Join-Path $OutputRoot ('.staging-' + $ReleaseName + '.zip')
foreach ($path in @($releasePath, $stagingPath, $archivePath, $stagingArchive)) {
    if (Test-Path -LiteralPath $path) { throw "Choose a new ReleaseName; this path already exists: $path" }
}

$components = @()
foreach ($name in @('Identity', 'Academic', 'Students', 'Attendance', 'Devices', 'Accounts', 'Exams', 'Gateway')) {
    $relativeProject = if ($name -eq 'Gateway') { 'src\ApiGateway\ApiGateway.csproj' }
        else { "src\Services\$name\$name.Api\$name.Api.csproj" }
    $project = Join-Path $repositoryRoot $relativeProject
    if (-not (Test-Path -LiteralPath $project -PathType Leaf)) { throw "Missing project: $relativeProject" }
    [xml]$projectXml = Get-Content -LiteralPath $project -Raw
    $targetNodes = @($projectXml.SelectNodes('//TargetFramework | //TargetFrameworks'))
    $framework = ($targetNodes | ForEach-Object { $_.InnerText }) -join ';'
    $assembly = if ($name -eq 'Gateway') { 'ApiGateway.dll' } else { $name + '.Api.dll' }
    $components += [ordered]@{ name = $name; folder = $name.ToLowerInvariant(); assembly = $assembly; targetFramework = $framework; project = $project }
}
foreach ($relativeFile in @('CoachingManagement.sln', 'web\coaching-web\package.json', 'web\coaching-web\package-lock.json',
        'deploy\IIS-PUBLISHING.md', 'deploy\iis\frontend.web.config.example')) {
    if (-not (Test-Path -LiteralPath (Join-Path $repositoryRoot $relativeFile) -PathType Leaf)) {
        throw "Required publishing input is missing: $relativeFile"
    }
}

if (-not $PSCmdlet.ShouldProcess($releasePath, "Build and package 8 backend apps and Angular for https://$Domain")) {
    return
}
$dotnet = Get-Command dotnet -CommandType Application -ErrorAction Stop | Select-Object -First 1 -ExpandProperty Source
$npm = Get-Command npm.cmd -CommandType Application -ErrorAction Stop | Select-Object -First 1 -ExpandProperty Source
if (-not $InstallDependencies -and -not (Test-Path -LiteralPath (Join-Path $frontendRoot 'node_modules') -PathType Container)) {
    throw 'Frontend dependencies are missing. Run again with -InstallDependencies to run npm ci.'
}

New-Item -ItemType Directory -Path $OutputRoot -Force | Out-Null
Assert-NoReparseAncestor $OutputRoot
New-Item -ItemType Directory -Path $stagingPath -ErrorAction Stop | Out-Null
$finalized = $false
try {
    if ($InstallDependencies) {
        Invoke-BuildTool $npm @('ci') $frontendRoot 'Installing frontend dependencies from package-lock.json'
    }
    if (-not $SkipTests) {
        Invoke-BuildTool $dotnet @('test', (Join-Path $repositoryRoot 'CoachingManagement.sln'), '--configuration', $configuration, '--verbosity', 'minimal') $repositoryRoot 'Running backend tests'
        Invoke-BuildTool $npm @('test', '--', '--watch=false', '--browsers=ChromeHeadless', '--progress=false', '--reporters=dots') $frontendRoot 'Running frontend browser tests'
    }
    foreach ($component in $components) {
        $destination = Join-Path $stagingPath $component.folder
        # Publish restores its explicit RID; an earlier test restore has no RID guarantee.
        Invoke-BuildTool $dotnet @('publish', $component.project, '--configuration', $configuration,
            '--runtime', $runtime, '--self-contained', 'false', '--output', $destination, '--verbosity', 'minimal') $repositoryRoot ("Publishing " + $component.name)
        foreach ($file in @($component.assembly, 'web.config')) {
            if (-not (Test-Path -LiteralPath (Join-Path $destination $file) -PathType Leaf)) {
                throw "The $($component.name) publish output is incomplete: $file"
            }
        }
        Assert-NoReparseTree $destination
        Clear-PublishedSecrets $destination
    }

    $frontendBuild = Join-Path $stagingPath '.frontend-build'
    Invoke-BuildTool $npm @('run', 'build', '--', '--configuration', 'production', '--output-path', $frontendBuild) $frontendRoot 'Building Angular for production'
    $browser = Join-Path $frontendBuild 'browser'
    if (-not (Test-Path -LiteralPath (Join-Path $browser 'index.html') -PathType Leaf)) {
        throw 'Angular did not produce browser/index.html.'
    }
    Assert-NoReparseTree $frontendBuild
    $frontend = Join-Path $stagingPath 'frontend'
    New-Item -ItemType Directory -Path $frontend | Out-Null
    foreach ($item in Get-ChildItem -LiteralPath $browser -Force) {
        Copy-Item -LiteralPath $item.FullName -Destination $frontend -Recurse
    }
    Assert-StagingChild $frontendBuild
    Remove-Item -LiteralPath $frontendBuild -Recurse -Force -Confirm:$false

    [xml]$frontendConfig = Get-Content -LiteralPath (Join-Path $repositoryRoot 'deploy\iis\frontend.web.config.example') -Raw -Encoding UTF8
    $redirect = $frontendConfig.SelectSingleNode('/configuration/system.webServer/rewrite/rules/rule[@name="Public HTTPS"]/action')
    if ($null -eq $redirect) { throw 'The frontend HTTPS redirect template is missing.' }
    $redirect.SetAttribute('url', ('https://' + $Domain + '/{R:1}'))
    foreach ($comment in @($frontendConfig.SelectNodes('//comment()'))) {
        $null = $comment.ParentNode.RemoveChild($comment)
    }
    $frontendConfig.Save((Join-Path $frontend 'web.config'))

    $docs = Join-Path $stagingPath 'docs'
    New-Item -ItemType Directory -Path (Join-Path $docs 'iis') -Force | Out-Null
    Copy-Item -LiteralPath (Join-Path $repositoryRoot 'deploy\IIS-PUBLISHING.md') -Destination $docs
    Copy-Item -LiteralPath (Join-Path $repositoryRoot 'deploy\iis\frontend.web.config.example') -Destination (Join-Path $docs 'iis')
    $frameworkNote = if (@($components | Where-Object { $_.targetFramework -match '(^|;)net[89]\.0(;|$)' }).Count) {
        'This release targets an out-of-support .NET version; upgrade before a public launch.'
    } else {
        'Check the support lifecycle of the target frameworks before a public launch.'
    }
    $instructions = @"
Care Academy IIS release $ReleaseName
Public domain: https://$Domain

Read docs/IIS-PUBLISHING.md before installing this release.
Use one IIS site/pool per backend folder, plus the frontend site.
The frontend/web.config already contains the requested HTTPS domain.
Configure production JWT, database, broker and service URLs in IIS pool environment variables.
Published settings have no connection strings, JWT signing key or bootstrap credentials.
RabbitMQ credentials are empty until supplied by IIS configuration.
Use a Hosting Bundle matching the target frameworks listed in release.json.
$frameworkNote
Tests skipped: $([bool]$SkipTests)

This package does not create IIS sites, copy databases, or change a running deployment.
The release.json file lists SHA256 hashes of payload files, excluding itself.
"@
    Write-Utf8 (Join-Path $stagingPath 'INSTALL.txt') $instructions
    Assert-NoReparseTree $stagingPath
    $payload = @(Get-ChildItem -LiteralPath $stagingPath -File -Recurse -Force | Sort-Object FullName | ForEach-Object {
        [ordered]@{
            path = $_.FullName.Substring($stagingPath.Length + 1).Replace('\', '/')
            size = $_.Length
            sha256 = (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
        }
    })
    $manifest = [ordered]@{
        schemaVersion = 1
        releaseName = $ReleaseName
        domain = $Domain
        createdAt = [DateTimeOffset]::UtcNow.ToString('O')
        runtime = $runtime
        configuration = $configuration
        selfContained = $false
        tests = [ordered]@{
            backend = $(if ($SkipTests) { 'Skipped' } else { 'Passed' })
            frontend = $(if ($SkipTests) { 'Skipped' } else { 'Passed' })
        }
        archiveRequested = -not [bool]$SkipArchive
        components = @($components | ForEach-Object {
            [ordered]@{ name = $_.name; folder = $_.folder; assembly = $_.assembly; targetFramework = $_.targetFramework }
        }) + @([ordered]@{ name = 'Frontend'; folder = 'frontend'; assembly = $null; targetFramework = $null })
        files = $payload
    }
    Write-Utf8 (Join-Path $stagingPath 'release.json') ($manifest | ConvertTo-Json -Depth 12)
    if (-not $SkipArchive) {
        Write-Host 'Creating release ZIP'
        Add-Type -AssemblyName System.IO.Compression
        Add-Type -AssemblyName System.IO.Compression.FileSystem
        $zip = [IO.Compression.ZipFile]::Open($stagingArchive, [IO.Compression.ZipArchiveMode]::Create)
        try {
            # Windows PowerShell's .NET Framework can otherwise write legacy '\' names.
            foreach ($file in Get-ChildItem -LiteralPath $stagingPath -File -Recurse -Force | Sort-Object FullName) {
                $entryName = $file.FullName.Substring($stagingPath.Length + 1).Replace('\', '/')
                $null = [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, $file.FullName, $entryName, [IO.Compression.CompressionLevel]::Optimal)
            }
        } finally {
            $zip.Dispose()
        }
    }
    # Recheck both absolute paths immediately before moving the newly created tree.
    Assert-NoReparseTree $stagingPath
    Assert-NoReparseAncestor $releasePath
    if (-not (Test-WithinPath $stagingPath $OutputRoot) -or -not (Test-WithinPath $releasePath $OutputRoot) -or
        (Test-Path -LiteralPath $releasePath) -or (Test-Path -LiteralPath $archivePath)) {
        throw 'The output paths changed while publishing. The release was not finalized.'
    }
    Move-Item -LiteralPath $stagingPath -Destination $releasePath -ErrorAction Stop
    if (-not $SkipArchive) {
        Assert-NoReparseAncestor $stagingArchive
        Assert-NoReparseAncestor $archivePath
        Move-Item -LiteralPath $stagingArchive -Destination $archivePath -ErrorAction Stop
    }
    $finalized = $true
    Write-Host "Release ready: $releasePath"
    if (-not $SkipArchive) { Write-Host "ZIP ready: $archivePath" }
    [pscustomobject]@{ ReleaseDirectory = $releasePath; Archive = $(if ($SkipArchive) { $null } else { $archivePath }); Domain = $Domain; TestsSkipped = [bool]$SkipTests }
} catch {
    if (-not $finalized) {
        Write-Warning "Publishing did not complete. Retained build output under $OutputRoot; choose a new ReleaseName for another attempt."
    }
    throw
}
