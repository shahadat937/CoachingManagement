#Requires -Version 5.1
<#
Checks EPMD launch, MSI output contracts, and readiness with test doubles.
Never launches an installer or daemon, changes services, or opens a network port.
#>
$ErrorActionPreference = 'Stop'
$source = Join-Path $PSScriptRoot '..\..\deploy\Prepare-ServerPrerequisites.ps1'
$errors = $null
$ast = [Management.Automation.Language.Parser]::ParseFile($source,[ref]$null,[ref]$errors)
if ($errors.Count) { throw 'Prerequisite helper has PowerShell syntax errors.' }
$function = @($ast.FindAll({param($node) $node -is [Management.Automation.Language.FunctionDefinitionAst] -and $node.Name -eq 'Start-LoopbackEpmd'},$true))
if ($function.Count -ne 1) { throw 'Expected one EPMD launch helper.' }
$checks = 0

function Test-EpmdLaunch([string]$Source,[string]$Case) {
    & {
        param($FunctionSource,$Scenario)
        $launchState = [pscustomobject]@{Started=$false;Waited=$false;Refreshed=$false;Failed=$false}
        $process = [pscustomobject]@{Id=1234;HasExited=($Scenario -eq 'exited')}
        $process | Add-Member -MemberType ScriptMethod -Name Refresh -Value { $launchState.Refreshed=$true }
        function Start-Process {
            param($FilePath,$ArgumentList,$WindowStyle,[switch]$PassThru,[switch]$Wait)
            if ($FilePath -ne 'fixture-epmd.exe' -or $WindowStyle -ne 'Hidden' -or -not $PassThru -or $Wait) { throw 'EPMD must start independently in a hidden process without waiting for exit.' }
            if (($ArgumentList -join ' ') -ne '-address 127.0.0.1') { throw 'EPMD must explicitly bind to loopback without forking a daemon child.' }
            $launchState.Started=$true
            return $process
        }
        function Wait-LocalPort {
            param($Port)
            if (-not $launchState.Started -or $Port -ne 4369) { throw 'Readiness must follow EPMD startup on its expected port.' }
            $launchState.Waited=$true
        }
        function Get-NetTCPConnection {
            param($State,$LocalPort,$ErrorAction)
            if (-not $launchState.Waited -or -not $launchState.Refreshed -or $State -ne 'Listen' -or $LocalPort -ne 4369) { throw 'Listener ownership must be checked after readiness and process refresh.' }
            switch ($Scenario) {
                'missing' { return }
                'foreign' { return [pscustomobject]@{OwningProcess=5678;LocalAddress='127.0.0.1'} }
                'public' { return [pscustomobject]@{OwningProcess=1234;LocalAddress='0.0.0.0'} }
                default { return @([pscustomobject]@{OwningProcess=1234;LocalAddress='127.0.0.1'},[pscustomobject]@{OwningProcess=1234;LocalAddress='::1'}) }
            }
        }
        . ([scriptblock]::Create($FunctionSource))
        try { Start-LoopbackEpmd 'fixture-epmd.exe' } catch {
            if ($_.Exception.Message -ne 'The new Erlang port mapper did not own its expected loopback-only listener.') { throw }
            $launchState.Failed=$true
        }
        if (-not $launchState.Started -or -not $launchState.Waited -or -not $launchState.Refreshed) { throw 'The EPMD startup/readiness sequence was incomplete.' }
        if ($launchState.Failed -ne ($Scenario -ne 'ready')) { throw ('Unexpected EPMD readiness result: '+$Scenario) }
    } $Source $Case
}

foreach ($case in @('ready','missing','foreign','public','exited')) {
    Test-EpmdLaunch $function[0].Extent.Text $case
    $checks++
}

# COM void methods can emit literal nulls, which poison the helper's single-result
# contract under StrictMode. Execute the actual source statements with a double
# that preserves this behavior; never open or execute an installer.
$msiCalls=@($ast.FindAll({param($node)
    $node -is [Management.Automation.Language.InvokeMemberExpressionAst] -and
    $node.Expression -is [Management.Automation.Language.VariableExpressionAst] -and
    $node.Expression.VariablePath.UserPath -eq 'view' -and
    $node.Member.Value -in @('Execute','Close')
},$true)|Sort-Object {$_.Extent.StartOffset})
if($msiCalls.Count -ne 2){throw 'Expected the MSI view execution and cleanup statements.'}
$msiStatements=foreach($call in $msiCalls){
    $statement=$call
    while($statement.Parent -and $statement.Parent -isnot [Management.Automation.Language.StatementBlockAst]){$statement=$statement.Parent}
    $statement.Extent.Text
}
& {
    param($Statements)
    Set-StrictMode -Version Latest
    $state=[pscustomobject]@{Executed=0;Closed=0}
    $view=[pscustomobject]@{}
    $view|Add-Member -MemberType ScriptMethod -Name Execute -Value {$state.Executed++;return $null}
    $view|Add-Member -MemberType ScriptMethod -Name Close -Value {$state.Closed++;return $null}
    $control=@(& {$view.Execute();$view.Close();[pscustomobject]@{Ready=$true}})
    if($control.Count -ne 3 -or $null -ne $control[0] -or $null -ne $control[1]){throw 'The MSI fixture must preserve COM null emissions.'}
    $controlRejected=$false
    try{$null=$control.Ready}catch{$controlRejected=$true}
    if(-not $controlRejected){throw 'The control fixture must reproduce StrictMode readiness failure.'}
    $state.Executed=0;$state.Closed=0
    $output=@(& ([scriptblock]::Create(($Statements -join "`n")+"`n[pscustomobject]@{Ready=`$true}")))
    if($state.Executed -ne 1 -or $state.Closed -ne 1){throw 'The MSI view must still execute and close.'}
    if($output.Count -ne 1 -or -not $output[0].Ready -or -not $output.Ready){throw 'MSI validation must leave exactly one usable readiness result.'}
} $msiStatements
$checks++

# Load pure repair preflight functions only, never the recovery entry point.
$repairSource=Join-Path $PSScriptRoot '..\..\deploy\Repair-ServerPrerequisites.ps1'
$repairAst=[Management.Automation.Language.Parser]::ParseFile($repairSource,[ref]$null,[ref]$errors)
if($errors.Count){throw 'Prerequisite repair helper has PowerShell syntax errors.'}
foreach($name in @('Assert-RepairOwnership','Get-ServiceExecutable','Assert-RepairBrokerConfig')){
    $definitions=@($repairAst.FindAll({param($node) $node -is [Management.Automation.Language.FunctionDefinitionAst] -and $node.Name -eq $name},$true))
    if($definitions.Count -ne 1){throw 'Expected one pure repair preflight function.'}
    . ([scriptblock]::Create($definitions[0].Extent.Text))
}
function Assert-RepairRejected([scriptblock]$Action){
    $rejected=$false
    try{& $Action}catch{$rejected=$true}
    if(-not $rejected){throw 'Unsafe repair input was accepted.'}
}
$marker=[pscustomobject]@{schemaVersion=1;machine='FIXTURE';releasePath='D:\fixture';phase='Failed'}
Assert-RepairOwnership $marker 'FIXTURE' 'D:\fixture'
$checks++
foreach($change in @(@('schemaVersion',2),@('machine','OTHER'),@('releasePath','D:\other'),@('phase','Installing'),@('phase','Complete'))){
    $invalid=[pscustomobject]@{schemaVersion=1;machine='FIXTURE';releasePath='D:\fixture';phase='Failed'}
    $invalid.($change[0])=$change[1]
    Assert-RepairRejected {Assert-RepairOwnership $invalid 'FIXTURE' 'D:\fixture'}
    $checks++
}
if((Get-ServiceExecutable '"C:\Program Files\owned\erlsrv.exe" CareAcademy-RabbitMQ') -cne 'C:\Program Files\owned\erlsrv.exe'){throw 'Quoted service path was parsed incorrectly.'}
if((Get-ServiceExecutable 'C:\owned\mongod.exe --service') -cne 'C:\owned\mongod.exe'){throw 'Unquoted service path was parsed incorrectly.'}
$checks+=2
$fixtureSecret=[pscustomobject]@{RabbitAdminUser='fixture_admin';RabbitAdminPassword='fixture-password'}
$configuration=@'
listeners.tcp.1 = 127.0.0.1:5672
management.tcp.ip = 127.0.0.1
management.tcp.port = 15672
distribution.listener.interface = 127.0.0.1
default_user = fixture_admin
default_pass = fixture-password
default_vhost = care-academy
default_user_tags.administrator = true
'@
Assert-RepairBrokerConfig $configuration $fixtureSecret
$checks++
foreach($invalidConfig in @(
    $configuration.Replace('127.0.0.1:5672','0.0.0.0:5672'),
    $configuration.Replace('fixture-password','changed-password'),
    ($configuration+"`nlisteners.tcp.2 = 0.0.0.0:5673"),
    ($configuration+"`ndefault_vhost = care-academy")
)){
    Assert-RepairRejected {Assert-RepairBrokerConfig $invalidConfig $fixtureSecret}
    $checks++
}
Write-Host ('Passed '+$checks+' prerequisite startup/repair checks; no processes, services, or credentials were changed.')
