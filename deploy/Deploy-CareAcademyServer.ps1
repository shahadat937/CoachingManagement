#Requires -Version 5.1
<#
.SYNOPSIS
Runs the prepared Care Academy setup interactively on the target Windows server.
.NOTES
Run manually in 64-bit Administrator PowerShell. Passwords are entered on the server,
never placed in command arguments. This does not restore or overwrite database records.
Without an existing valid IP certificate, the frontend stays on server loopback.
.EXAMPLE
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\Deploy-CareAcademyServer.ps1 -ReleasePath D:\iis-local\releases\local-20261206-01
#>
[CmdletBinding(SupportsShouldProcess = $true)]
param(
    [Parameter(Mandatory = $true)][string]$ReleasePath,
    [string]$PublicIp = '118.179.158.165',
    [ValidateRange(1024,65535)][int]$FrontendPort = 8180,
    [string]$SslThumbprint,
    [ValidateRange(1024,65528)][int]$BackendBasePort = 5000,
    [string]$SitePrefix = 'CareAcademy-Services',
    [PSCredential]$PostgresCredential
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$prerequisiteScript = Join-Path $PSScriptRoot 'Prepare-ServerPrerequisites.ps1'
$iisScript = Join-Path $PSScriptRoot 'Install-ServerIis.ps1'
foreach($file in @($prerequisiteScript,$iisScript)){if(-not(Test-Path -LiteralPath $file -PathType Leaf)){throw 'Keep all three setup scripts in the same directory.'}}
$frontendIp = if($SslThumbprint){$PublicIp}else{'127.0.0.1'}
$iisArguments = @{ReleasePath=$ReleasePath;SitePrefix=$SitePrefix;BackendBasePort=$BackendBasePort;FrontendPort=$FrontendPort;FrontendIp=$frontendIp}
if($SslThumbprint){$iisArguments.SslThumbprint=$SslThumbprint}
function Read-NewAdministratorPassword {
    [CmdletBinding()]
    param()
    while($true){
        $candidate=Read-Host 'New administrator password, 12-128 characters (hidden)' -AsSecureString
        if($candidate.Length -ge 12 -and $candidate.Length -le 128){return $candidate}
        $candidate.Dispose()
        Write-Warning 'The administrator password must contain 12-128 characters. Please try again.'
    }
}
function Read-PostgresCredential {
    [CmdletBinding()]
    param([PSCredential]$Credential)
    if($PSBoundParameters.ContainsKey('Credential')){
        if($null -eq $Credential -or [string]::IsNullOrWhiteSpace($Credential.UserName) -or $Credential.Password.Length -eq 0){throw 'A PostgreSQL user and password are required.'}
        return $Credential
    }
    $postgresUser=Read-Host 'PostgreSQL user for the six application databases [postgres]'
    if([string]::IsNullOrWhiteSpace($postgresUser)){$postgresUser='postgres'}
    $postgresPassword=Read-Host 'PostgreSQL password (hidden)' -AsSecureString
    if($postgresPassword.Length -eq 0){throw 'A PostgreSQL password is required.'}
    return [PSCredential]::new($postgresUser,$postgresPassword)
}
if($WhatIfPreference){
    & $prerequisiteScript -ReleasePath $ReleasePath -WhatIf
    & $iisScript @iisArguments -WhatIf
    return
}
if(-not ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator) -or -not [Environment]::Is64BitProcess){throw 'Open 64-bit PowerShell as Administrator on the target server.'}
if(-not $PSCmdlet.ShouldProcess($ReleasePath,'Install the isolated prerequisites and deploy nine IIS applications')){return}

Write-Host 'This setup preserves existing websites and records. It does not copy records from another computer.'
Write-Host 'NEW: initialize the empty application databases with your first administrator.'
Write-Host 'RESTORED: use databases and accounts you have already restored.'
$databaseMode = (Read-Host 'Enter NEW or RESTORED').Trim().ToUpperInvariant()
if($databaseMode -notin @('NEW','RESTORED')){throw 'No changes made. Run again and select NEW or RESTORED.'}
$iisArguments.PostgresCredential = if($PSBoundParameters.ContainsKey('PostgresCredential')){Read-PostgresCredential -Credential $PostgresCredential}else{Read-PostgresCredential}
$adminPassword = $null; $adminEmail=$null
if($databaseMode -eq 'NEW'){
    $adminEmail=(Read-Host 'First administrator email').Trim()
    try{$mail=[Net.Mail.MailAddress]::new($adminEmail);if($mail.Address -ne $adminEmail){throw 'Invalid'}}catch{throw 'Enter a valid administrator email address.'}
    $adminName=Read-Host 'Administrator full name [Care Academy Administrator]'
    if([string]::IsNullOrWhiteSpace($adminName)){$adminName='Care Academy Administrator'}
    $adminPassword=Read-NewAdministratorPassword
    $iisArguments.BootstrapAdminEmail=$adminEmail
    $iisArguments.BootstrapAdminFullName=$adminName
    $iisArguments.BootstrapAdminPassword=$adminPassword
}else{
    $adminEmail=(Read-Host 'Existing administrator email for verification').Trim()
    $adminPassword=Read-Host 'Existing administrator password (hidden)' -AsSecureString
    if(-not $adminEmail -or $adminPassword.Length -eq 0){throw 'An existing administrator account is required to verify the restored installation.'}
}

try{
    $prerequisites = & $prerequisiteScript -ReleasePath $ReleasePath -Install
    if(-not $prerequisites -or -not $prerequisites.Ready -or -not $prerequisites.InfrastructureSettingsPath){throw 'Prerequisite setup has not completed. Review its protected readiness report.'}
    $iisArguments.InfrastructureSettingsPath=$prerequisites.InfrastructureSettingsPath
    $deployment = & $iisScript @iisArguments
    if(-not $deployment -or -not $deployment.Success){throw 'IIS startup verification has not completed.'}

    $authenticatedApis=0
    if($adminPassword){
        $adminCredential=[PSCredential]::new($adminEmail,$adminPassword)
        $loginBody=@{email=$adminEmail;password=$adminCredential.GetNetworkCredential().Password}|ConvertTo-Json -Compress
        try{$login=Invoke-RestMethod -Method Post -Uri ('http://127.0.0.1:'+($BackendBasePort+1)+'/api/auth/login') -ContentType 'application/json' -Body $loginBody -TimeoutSec 30}
        catch{throw 'Services started, but administrator sign-in verification failed. Check the server-side account setup; no records were reset.'}
        finally{$loginBody=$null;$adminCredential=$null}
        if(-not $login.accessToken){throw 'Administrator sign-in did not return an access token.'}
        $headers=@{Authorization=('Bearer '+$login.accessToken)}
        $paths=@('/api/access/me','/api/academic/classes','/api/students?page=1&pageSize=1','/api/attendance/sessions','/api/devices','/api/fee-invoices?page=1&pageSize=1','/api/exams','/api/notifications?pageSize=1','/api/audit-logs?pageSize=1')
        try{
            foreach($path in $paths){
                try{$null=Invoke-RestMethod -Uri ('http://127.0.0.1:'+$BackendBasePort+$path) -Headers $headers -TimeoutSec 30}
                catch{throw ('Services started, but an authenticated API check failed: '+$path)}
                $authenticatedApis++
            }
        }finally{$headers=$null;$login=$null}
    }
    $brokerCredential=Import-Clixml -LiteralPath $prerequisites.ManagementCredentialPath
    $basic=[Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes($brokerCredential.UserName+':'+$brokerCredential.GetNetworkCredential().Password))
    try{
        $queueChecks=@('identity-audit-recorded','identity-notification-raised','attendance-device-punch-received','attendance-student-enrolled')
        $consumersReady=$false
        for($attempt=0;$attempt -lt 20;$attempt++){
            $queues=Invoke-RestMethod -Uri ('http://127.0.0.1:15672/api/queues/'+[Uri]::EscapeDataString([string]$prerequisites.VirtualHost)) -Headers @{Authorization=('Basic '+$basic)} -TimeoutSec 15
            $missing=@($queueChecks|Where-Object {$name=$_;@($queues|Where-Object {$_.name -eq $name -and $_.consumers -gt 0}).Count -eq 0})
            if($missing.Count -eq 0){$consumersReady=$true;break}
            Start-Sleep -Seconds 1
        }
        if(-not $consumersReady){throw 'One or more required RabbitMQ consumers are not connected.'}
    }catch{throw 'Services started, but RabbitMQ consumer verification failed. Inspect the protected broker logs.'}
    finally{$basic=$null;$brokerCredential=$null}
    $result=[ordered]@{startupVerified=$true;authenticatedApis=$authenticatedApis;brokerConsumersVerified=$true;recordsTransferred=$false;frontendUrl=$deployment.FrontendUrl;publicFrontendConfigured=[bool]$SslThumbprint;releasePath=$deployment.ReleasePath}
    [IO.File]::WriteAllText((Join-Path $deployment.ReleasePath 'verification-result.json'),($result|ConvertTo-Json -Depth 5),[Text.UTF8Encoding]::new($false))
    Write-Host ('All nine applications passed startup verification. Frontend: '+$deployment.FrontendUrl)
    Write-Host ('Authenticated API checks: '+$authenticatedApis+'; required RabbitMQ consumers: connected.')
    if(-not $SslThumbprint){Write-Host ('Public access on '+$PublicIp+' remains pending a valid certificate. Use the frontend inside the server session for now.')}
    [PSCustomObject]$result
}finally{
    $adminPassword=$null;$PostgresCredential=$null
    $iisArguments.Clear()
}
