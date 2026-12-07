#Requires -Version 5.1
<#
Exercises the portable server installer's read-only preflight using fixture files.
Never starts IIS, opens infrastructure connections, or changes application data.
#>
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
$repositoryRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..'))
$installer = Join-Path $repositoryRoot 'deploy\Install-ServerIis.ps1'
$wrapper = Join-Path $repositoryRoot 'deploy\Deploy-CareAcademyServer.ps1'
$powershell = Join-Path $PSHOME 'powershell.exe'
$tempParent = [IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd('\', '/')
$fixtureRoot = Join-Path $tempParent ('care-server-iis-tests-' + [Guid]::NewGuid().ToString('N'))
$checks = [Collections.Generic.List[string]]::new()
$junctions = [Collections.Generic.List[string]]::new()

function Assert-Server([bool]$Condition, [string]$Message) {
    if (-not $Condition) { throw $Message }
    $checks.Add($Message)
}

function Write-Fixture([string]$Path, [string]$Value) {
    [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($Path)) | Out-Null
    [IO.File]::WriteAllText($Path, $Value, [Text.UTF8Encoding]::new($false))
}

function New-ServerFixture([string]$Name) {
    $root = Join-Path $fixtureRoot $Name
    $release = Join-Path $root 'copied release'
    foreach ($name in @('Gateway','Identity','Academic','Students','Attendance','Devices','Accounts','Exams')) {
        $component = Join-Path $release $name.ToLowerInvariant()
        $assembly = if ($name -eq 'Gateway') { 'ApiGateway.dll' } else { $name + '.Api.dll' }
        Write-Fixture (Join-Path $component $assembly) 'fixture assembly, never executed'
        Write-Fixture (Join-Path $component 'web.config') ('<configuration><system.webServer><aspNetCore processPath="dotnet" arguments=".\' + $assembly + '" /></system.webServer></configuration>')
        $settings = [ordered]@{
            Jwt = @{ Issuer='fixture'; Audience='fixture'; SigningKey='fixture-only-signing-secret' }
            RabbitMq = @{ Host='unreachable-fixture.invalid'; User='fixture'; Password='fixture-only-rabbit-secret'; VirtualHost='/' }
            ConnectionStrings = @{ Default='Host=unreachable-fixture.invalid;Database=fixture_db;Username=fixture;Password=fixture-only-db-secret'; Mongo='mongodb://unreachable-fixture.invalid/fixture_db' }
        }
        Write-Fixture (Join-Path $component 'appsettings.json') ($settings | ConvertTo-Json -Depth 10)
    }
    Write-Fixture (Join-Path $release 'frontend\index.html') '<app-root>fixture</app-root>'
    Copy-Item -LiteralPath (Join-Path $repositoryRoot 'deploy\iis\frontend.web.config.example') -Destination (Join-Path $release 'frontend\web.config')
    return [pscustomobject]@{ Root=$root; Release=$release; Stage=(Join-Path $root 'new server releases') }
}

function Invoke-ServerFixture($Fixture, [string[]]$Extra=@(), [string]$Release='', [string]$Stage='') {
    if (-not $Release) { $Release=$Fixture.Release }
    if (-not $Stage) { $Stage=$Fixture.Stage }
    $savedPreference=$ErrorActionPreference
    try {
        $ErrorActionPreference='Continue'
        $outputLines=@(& $powershell -NoLogo -NoProfile -ExecutionPolicy Bypass -File $installer -ReleasePath $Release -StageRoot $Stage -WhatIf @Extra 2>&1)
        return [pscustomobject]@{ Code=$LASTEXITCODE; Output=($outputLines|Out-String) }
    } finally { $ErrorActionPreference=$savedPreference }
}

function Get-FixtureHashes([string]$Path) {
    return @(Get-ChildItem -LiteralPath $Path -File -Recurse | Sort-Object FullName | ForEach-Object { $_.FullName + ':' + (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash }) -join "`n"
}

function Invoke-PasswordPromptFixture([string]$FunctionSource, [string[]]$Responses) {
    # Load only the prompt function, never the wrapper's deployment entry point.
    & {
        param([string]$Source, [string[]]$Samples)
        $state=[pscustomobject]@{Prompts=0;Pending=[Collections.Generic.Queue[Security.SecureString]]::new()}
        $provided=[Collections.Generic.List[Security.SecureString]]::new()
        foreach($sample in $Samples){
            $secret=[Security.SecureString]::new()
            foreach($character in $sample.ToCharArray()){$secret.AppendChar($character)}
            $provided.Add($secret)
            $state.Pending.Enqueue($secret)
        }
        function Read-Host {
            [CmdletBinding()]
            param([Parameter(Position=0)][string]$Prompt,[switch]$AsSecureString)
            if(-not $AsSecureString){throw 'Administrator password input must remain hidden.'}
            $state.Prompts++
            if(-not $state.Pending.Count){throw 'The password prompt did not accept the supplied valid response.'}
            return $state.Pending.Dequeue()
        }
        . ([scriptblock]::Create($Source))
        $warnings=@()
        $accepted=Read-NewAdministratorPassword -WarningVariable warnings -WarningAction SilentlyContinue
        return [pscustomobject]@{Accepted=$accepted;Prompts=$state.Prompts;Warnings=@($warnings);Provided=$provided}
    } $FunctionSource $Responses
}

function Invoke-IisAuthenticationFixture([string]$FunctionSource,[string]$Failure='') {
    # Model IIS's committed site registry independently of pending topology edits.
    & {
        param($Source,$FailureMode)
        $state=[pscustomobject]@{Registered=$false;Disposed=$false;Fresh=$false;AuthCommitted=$false;Failure=$FailureMode;Trace=[Collections.Generic.List[string]]::new();Sections=@{}}
        $configuration=[pscustomobject]@{State=$state}
        $configuration|Add-Member -MemberType ScriptMethod -Name GetSection -Value {
            param($Path,$Location)
            if(-not $this.State.Registered -or -not $this.State.Fresh){throw 'Unrecognized configuration path: the site is not registered in this manager.'}
            $this.State.Trace.Add('section:'+ $Location)
            if($this.State.Failure -eq 'section' -and $Path -like '*/anonymousAuthentication'){throw 'Injected section failure.'}
            $section=[pscustomobject]@{Attributes=@{}}
            $section|Add-Member -MemberType ScriptMethod -Name SetAttributeValue -Value {param($Name,$Value) $this.Attributes[$Name]=$Value}
            $this.State.Sections[$Location+'|'+$Path]=$section
            return $section
        }
        $oldManager=[pscustomobject]@{State=$state}
        $oldManager|Add-Member -MemberType ScriptMethod -Name CommitChanges -Value {
            $this.State.Trace.Add('topology-commit')
            if($this.State.Failure -eq 'commit'){throw 'Injected topology commit failure.'}
            $this.State.Registered=$true
        }
        $oldManager|Add-Member -MemberType ScriptMethod -Name Dispose -Value {$this.State.Trace.Add('dispose');$this.State.Disposed=$true}
        $freshManager=[pscustomobject]@{State=$state;Configuration=$configuration}
        $freshManager|Add-Member -MemberType ScriptMethod -Name GetApplicationHostConfiguration -Value {$this.State.Trace.Add('fresh-configuration');return $this.Configuration}
        $freshManager|Add-Member -MemberType ScriptMethod -Name CommitChanges -Value {$this.State.Trace.Add('authentication-commit');$this.State.AuthCommitted=$true}
        function New-Object {
            param([Parameter(Position=0)]$TypeName)
            if($TypeName -ne 'Microsoft.Web.Administration.ServerManager' -or -not $state.Registered -or -not $state.Disposed){throw 'The manager must reload committed topology after disposing its prior view.'}
            $state.Trace.Add('reload');$state.Fresh=$true
            return $freshManager
        }
        . ([scriptblock]::Create($Source))
        $manager=$oldManager;$failed=$false;$output=@()
        $entries=@([pscustomobject]@{SiteName='Fixture-Identity'},[pscustomobject]@{SiteName='Fixture-Academic'})
        try{$output=@(Set-IisAuthentication ([ref]$manager) $entries)}catch{$failed=$true}
        return [pscustomobject]@{State=$state;Failed=$failed;FreshReference=[object]::ReferenceEquals($manager,$freshManager);OutputCount=$output.Count;Entries=$entries}
    } $FunctionSource $Failure
}

try {
    $installerErrors=$null
    $installerAst=[Management.Automation.Language.Parser]::ParseFile($installer,[ref]$null,[ref]$installerErrors)
    $variableAdders=@($installerAst.FindAll({param($node) $node -is [Management.Automation.Language.FunctionDefinitionAst] -and $node.Name -eq 'Add-Variable'},$true))
    Assert-Server ($installerErrors.Count -eq 0 -and $variableAdders.Count -eq 1) 'The installer exposes one independently testable pool environment helper.'
    # MWA Add returns its element; it must not contaminate the deployment result stream.
    $variableEntry=[pscustomobject]@{Attributes=@{}}
    $variableEntry|Add-Member -MemberType ScriptMethod -Name SetAttributeValue -Value {param($Name,$Value) $this.Attributes[$Name]=$Value}
    $variableCollection=[pscustomobject]@{Entry=$variableEntry;Items=[Collections.Generic.List[object]]::new()}
    $variableCollection|Add-Member -MemberType ScriptMethod -Name CreateElement -Value {param($Name) if($Name -ne 'add'){throw 'Unexpected element type.'};return $this.Entry}
    $variableCollection|Add-Member -MemberType ScriptMethod -Name Add -Value {param($Entry) $this.Items.Add($Entry);return $Entry}
    $variablePool=[pscustomobject]@{Variables=$variableCollection}
    $variablePool|Add-Member -MemberType ScriptMethod -Name GetCollection -Value {param($Name) if($Name -ne 'environmentVariables'){throw 'Unexpected pool collection.'};return $this.Variables}
    . ([scriptblock]::Create($variableAdders[0].Extent.Text))
    $variableOutput=@(Add-Variable $variablePool 'Fixture__Name' 'fixture-value')
    Assert-Server ($variableOutput.Count -eq 0) 'Pool environment writes emit no configuration elements or values onto the deployment result stream.'
    Assert-Server ($variableCollection.Items.Count -eq 1 -and $variableEntry.Attributes.name -eq 'Fixture__Name' -and $variableEntry.Attributes.value -eq 'fixture-value') 'The environment helper still adds the configured name and value exactly once.'

    $authenticationSetters=@($installerAst.FindAll({param($node) $node -is [Management.Automation.Language.FunctionDefinitionAst] -and $node.Name -eq 'Set-IisAuthentication'},$true))
    Assert-Server ($authenticationSetters.Count -eq 1) 'The installer exposes the site registration and authentication transition for behavioral checks.'
    $authentication=Invoke-IisAuthenticationFixture $authenticationSetters[0].Extent.Text
    Assert-Server (-not $authentication.Failed -and $authentication.FreshReference -and $authentication.State.AuthCommitted) 'New sites become registered and the manager reloads before IIS location sections are configured.'
    Assert-Server ($authentication.OutputCount -eq 0) 'Site registration and authentication emit no objects onto the deployment result stream.'
    $trace=$authentication.State.Trace
    Assert-Server ($trace[0] -eq 'topology-commit' -and $trace[1] -eq 'dispose' -and $trace[2] -eq 'reload' -and $trace[3] -eq 'fresh-configuration' -and $trace[$trace.Count-1] -eq 'authentication-commit') 'Topology is committed and reopened before section access, and authentication is committed afterward.'
    $validAuthentication=$true
    foreach($entry in $authentication.Entries){
        $prefix=$entry.SiteName+'|system.webServer/security/authentication/'
        $anonymous=$authentication.State.Sections[$prefix+'anonymousAuthentication'].Attributes
        if($anonymous.enabled -ne $true -or $anonymous.userName -cne '' -or $anonymous.password -cne ''){$validAuthentication=$false}
        foreach($kind in @('basicAuthentication','windowsAuthentication')){if($authentication.State.Sections[$prefix+$kind].Attributes.enabled -ne $false){$validAuthentication=$false}}
    }
    Assert-Server $validAuthentication 'Every registered site receives pool-identity anonymous authentication with Basic and Windows authentication disabled.'
    $authentication=Invoke-IisAuthenticationFixture $authenticationSetters[0].Extent.Text 'commit'
    Assert-Server ($authentication.Failed -and -not $authentication.State.Disposed -and -not $authentication.State.Fresh -and $authentication.State.Sections.Count -eq 0) 'A failed topology commit stops before disposing the manager or changing authentication.'
    $authentication=Invoke-IisAuthenticationFixture $authenticationSetters[0].Extent.Text 'section'
    Assert-Server ($authentication.Failed -and $authentication.State.Registered -and $authentication.FreshReference -and -not $authentication.State.AuthCommitted) 'A section failure leaves the reloaded manager available to the existing rollback handler.'

    $parseErrors=$null
    $wrapperAst=[Management.Automation.Language.Parser]::ParseFile($wrapper,[ref]$null,[ref]$parseErrors)
    $readers=@($wrapperAst.FindAll({param($node) $node -is [Management.Automation.Language.FunctionDefinitionAst] -and $node.Name -eq 'Read-NewAdministratorPassword'},$true))
    Assert-Server ($parseErrors.Count -eq 0 -and $readers.Count -eq 1) 'The setup exposes one independently testable administrator password prompt.'
    $prompt=Invoke-PasswordPromptFixture $readers[0].Extent.Text @('',('x'*11),('y'*129),('z'*12))
    Assert-Server ($prompt.Prompts -eq 4) 'Empty, short, and overlong passwords retry within the same setup instead of aborting deployment.'
    Assert-Server ($prompt.Accepted -is [Security.SecureString] -and $prompt.Accepted.Length -eq 12) 'The minimum-length administrator password is returned securely.'
    Assert-Server ($prompt.Warnings.Count -eq 3) 'Each invalid password produces a retry message.'
    $disposed=0
    foreach($rejected in @($prompt.Provided[0],$prompt.Provided[1],$prompt.Provided[2])){
        try{$copy=$rejected.Copy();$copy.Dispose()}catch{$disposed++}
    }
    Assert-Server ($disposed -eq 3) 'Rejected secure password values are disposed before retrying.'
    $warningText=($prompt.Warnings|ForEach-Object {[string]$_}) -join "`n"
    Assert-Server (-not $warningText.Contains('x'*11) -and -not $warningText.Contains('y'*129)) 'Retry messages do not reveal rejected password values.'
    $prompt.Accepted.Dispose()
    $prompt=Invoke-PasswordPromptFixture $readers[0].Extent.Text @(('q'*128))
    Assert-Server ($prompt.Prompts -eq 1) 'The maximum-length password is accepted on the first attempt.'
    Assert-Server ($prompt.Accepted -is [Security.SecureString] -and $prompt.Accepted.Length -eq 128) 'The maximum-length password remains a secure value.'
    Assert-Server ($prompt.Warnings.Count -eq 0) 'A valid password causes no retry warning.'
    $prompt.Accepted.Dispose()

    $fixture=New-ServerFixture 'valid'
    $before=Get-FixtureHashes $fixture.Root
    $result=Invoke-ServerFixture $fixture
    Assert-Server ($result.Code -eq 0) 'A complete copied release passes loopback preflight without administrator access or reachable infrastructure.'
    Assert-Server ($result.Output -match 'What if:') 'WhatIf describes its proposed deployment.'
    Assert-Server (-not (Test-Path -LiteralPath $fixture.Stage)) 'WhatIf creates no staging output.'
    Assert-Server ((Get-FixtureHashes $fixture.Root) -ceq $before) 'Read-only preflight preserves every input file.'
    Assert-Server ($result.Output -notmatch 'fixture-only-(signing|rabbit|db)-secret') 'Preflight output does not expose fixture credentials.'

    $result=Invoke-ServerFixture $fixture @('-FrontendIp','118.179.158.165','-SslThumbprint',('A'*40))
    Assert-Server ($result.Code -eq 0 -and -not (Test-Path -LiteralPath $fixture.Stage)) 'A public HTTPS plan is inspectable without loading IIS or changing certificate bindings.'
    foreach ($extra in @(
        @('-FrontendIp','118.179.158.165'),
        @('-FrontendIp','not-an-ip'),
        @('-FrontendIp','::1'),
        @('-SslThumbprint','not-a-thumbprint'),
        @('-FrontendPort','5003'),
        @('-BackendBasePort','65529'),
        @('-SitePrefix','..\other-site')
    )) {
        $result=Invoke-ServerFixture $fixture $extra
        Assert-Server ($result.Code -ne 0 -and -not (Test-Path -LiteralPath $fixture.Stage)) 'Unsafe binding or site options fail before staging.'
    }
    foreach ($stage in @($fixture.Release,(Join-Path $fixture.Release 'nested-output'),$fixture.Root,[IO.Path]::GetPathRoot($fixture.Root))) {
        $result=Invoke-ServerFixture $fixture @() '' $stage
        Assert-Server ($result.Code -ne 0) 'Overlapping or drive-root staging paths are rejected.'
    }

    $bad=New-ServerFixture 'missing-assembly'
    [IO.File]::Delete((Join-Path $bad.Release 'accounts\Accounts.Api.dll'))
    $result=Invoke-ServerFixture $bad
    Assert-Server ($result.Code -ne 0 -and -not (Test-Path -LiteralPath $bad.Stage)) 'An incomplete backend cannot produce a deployment.'

    $bad=New-ServerFixture 'invalid-json'
    Write-Fixture (Join-Path $bad.Release 'academic\appsettings.json') '{invalid fixture-only-db-secret'
    $result=Invoke-ServerFixture $bad
    Assert-Server ($result.Code -ne 0 -and $result.Output -notmatch 'fixture-only-db-secret') 'Malformed settings fail without echoing configuration contents.'

    $bad=New-ServerFixture 'invalid-backend-web-config'
    Write-Fixture (Join-Path $bad.Release 'students\web.config') '<configuration><system.webServer /></configuration>'
    $result=Invoke-ServerFixture $bad
    Assert-Server ($result.Code -ne 0 -and -not (Test-Path -LiteralPath $bad.Stage)) 'A backend without its ASP.NET Core handler is rejected.'

    $bad=New-ServerFixture 'inconsistent-broker'
    $path=Join-Path $bad.Release 'exams\appsettings.json'
    $settings=Get-Content -LiteralPath $path -Raw | ConvertFrom-Json
    $settings.RabbitMq.VirtualHost='another-fixture-vhost'
    Write-Fixture $path ($settings|ConvertTo-Json -Depth 10)
    $result=Invoke-ServerFixture $bad
    Assert-Server ($result.Code -ne 0 -and $result.Output -match 'same RabbitMQ') 'Services cannot silently target different RabbitMQ virtual hosts.'

    $bad=New-ServerFixture 'missing-broker-credentials'
    $path=Join-Path $bad.Release 'identity\appsettings.json'
    $settings=Get-Content -LiteralPath $path -Raw | ConvertFrom-Json
    $settings.RabbitMq.Password=''
    Write-Fixture $path ($settings|ConvertTo-Json -Depth 10)
    $result=Invoke-ServerFixture $bad
    Assert-Server ($result.Code -ne 0 -and -not (Test-Path -LiteralPath $bad.Stage)) 'Missing server broker credentials are rejected.'

    $bad=New-ServerFixture 'invalid-mongo-uri'
    $path=Join-Path $bad.Release 'devices\appsettings.json'
    $settings=Get-Content -LiteralPath $path -Raw | ConvertFrom-Json
    $settings.ConnectionStrings.Mongo='https://fixture-only-db-secret.example/'
    Write-Fixture $path ($settings|ConvertTo-Json -Depth 10)
    $result=Invoke-ServerFixture $bad
    Assert-Server ($result.Code -ne 0 -and $result.Output -notmatch 'fixture-only-db-secret') 'Devices requires a MongoDB URI and does not expose rejected connection contents.'

    $bad=New-ServerFixture 'missing-frontend-proxy'
    Write-Fixture (Join-Path $bad.Release 'frontend\web.config') '<configuration><system.webServer /></configuration>'
    $result=Invoke-ServerFixture $bad
    Assert-Server ($result.Code -ne 0 -and -not (Test-Path -LiteralPath $bad.Stage)) 'A frontend without API proxy and Angular rules is rejected.'

    $linked=New-ServerFixture 'linked-release'
    $link=Join-Path $linked.Root 'junction'
    $created=$false
    try { New-Item -ItemType Junction -Path $link -Target $linked.Release -ErrorAction Stop|Out-Null; $junctions.Add($link); $created=$true }
    catch { Write-Host 'Junction assertion skipped because this filesystem disallows fixture junctions.' }
    if ($created) {
        $result=Invoke-ServerFixture $linked @() $link
        Assert-Server ($result.Code -ne 0 -and -not (Test-Path -LiteralPath $linked.Stage)) 'A linked input release cannot escape path validation.'
    }
    Write-Host ('Server IIS preflight checks passed: {0} assertions.' -f $checks.Count)
} finally {
    $resolvedRoot=[IO.Path]::GetFullPath($fixtureRoot)
    if (-not $resolvedRoot.StartsWith($tempParent+'\',[StringComparison]::OrdinalIgnoreCase) -or [IO.Path]::GetFileName($resolvedRoot) -notmatch '^care-server-iis-tests-[0-9a-f]{32}$') { throw 'Refusing cleanup outside this generated fixture root.' }
    foreach ($junction in $junctions) {
        $full=[IO.Path]::GetFullPath($junction)
        if (-not $full.StartsWith($resolvedRoot+'\',[StringComparison]::OrdinalIgnoreCase)) { throw 'Unexpected fixture junction path.' }
        if ((Test-Path -LiteralPath $full) -and ((Get-Item -LiteralPath $full -Force).Attributes -band [IO.FileAttributes]::ReparsePoint)) { [IO.Directory]::Delete($full) }
    }
    if (Test-Path -LiteralPath $resolvedRoot) { Remove-Item -LiteralPath $resolvedRoot -Recurse -Force }
}
