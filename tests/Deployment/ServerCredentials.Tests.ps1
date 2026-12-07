#Requires -Version 5.1
<#
Exercises only the wrapper's PostgreSQL credential prompt helper with fixture values.
Never runs the deployment entry point, opens a connection, or displays credentials.
#>
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
$wrapper=Join-Path $PSScriptRoot '..\..\deploy\Deploy-CareAcademyServer.ps1'
$parseErrors=$null
$ast=[Management.Automation.Language.Parser]::ParseFile($wrapper,[ref]$null,[ref]$parseErrors)
if($parseErrors.Count){throw 'The deployment wrapper has PowerShell syntax errors.'}
$functions=@($ast.FindAll({param($node)$node -is [Management.Automation.Language.FunctionDefinitionAst] -and $node.Name -eq 'Read-PostgresCredential'},$true))
if($functions.Count -ne 1){throw 'Expected one PostgreSQL credential helper.'}
$source=$functions[0].Extent.Text
$checks=0

function Test-PostgresCredential([string]$FunctionSource,[string]$Case){
    & {
        param($Source,$Scenario)
        $secret=ConvertTo-SecureString 'fixture-only-password' -AsPlainText -Force
        $emptySecret=[Security.SecureString]::new()
        $provided=[PSCredential]::new('fixture_pg',$secret)
        $state=[pscustomobject]@{Prompts=0;Password=$secret}
        function Read-Host {
            [CmdletBinding()]
            param([Parameter(Position=0)][string]$Prompt,[switch]$AsSecureString)
            $state.Prompts++
            if($state.Prompts -eq 1){
                if($Prompt -cne 'PostgreSQL user for the six application databases [postgres]' -or $AsSecureString){throw 'The PostgreSQL username prompt changed.'}
                switch($Scenario){'default-empty-user'{return ''};'default-space-user'{return ' '};default{return 'fixture_pg'}}
            }
            if($state.Prompts -ne 2 -or $Prompt -cne 'PostgreSQL password (hidden)' -or -not $AsSecureString){throw 'The PostgreSQL password must use its hidden prompt.'}
            return $state.Password
        }
        . ([scriptblock]::Create($Source))
        $arguments=@{}
        switch($Scenario){
            'provided'{$arguments.Credential=$provided}
            'provided-empty'{$arguments.Credential=[PSCredential]::Empty}
            'provided-empty-password'{$arguments.Credential=[PSCredential]::new('fixture_pg',$emptySecret)}
            'provided-space-user'{$arguments.Credential=[PSCredential]::new(' ',$secret)}
            'provided-null'{$arguments.Credential=$null}
            'default-empty-password'{$state.Password=$emptySecret}
        }
        $shouldReject=$Scenario -in @('provided-empty','provided-empty-password','provided-space-user','provided-null','default-empty-password')
        $rejected=$false;$output=@()
        try{$output=@(Read-PostgresCredential @arguments)}catch{
            if($_.Exception.Message -notin @('A PostgreSQL user and password are required.','A PostgreSQL password is required.')){throw}
            $rejected=$true
        }
        if($rejected -ne $shouldReject){throw 'Unexpected PostgreSQL credential validation result.'}
        $expectedPrompts=if($Scenario.StartsWith('provided')){0}else{2}
        if($state.Prompts -ne $expectedPrompts){throw 'Supplied credentials must skip both PostgreSQL prompts.'}
        if(-not $rejected){
            if($output.Count -ne 1 -or $output[0] -isnot [PSCredential]){throw 'The helper must return exactly one credential and no output containing secrets.'}
            $expectedUser=if($Scenario -in @('default-empty-user','default-space-user')){'postgres'}else{'fixture_pg'}
            if($output[0].UserName -cne $expectedUser -or -not [object]::ReferenceEquals($output[0].Password,$secret)){throw 'The helper changed the supplied credential values.'}
            if($Scenario -eq 'provided' -and -not [object]::ReferenceEquals($output[0],$provided)){throw 'The supplied credential must be reused without plaintext conversion.'}
        }
        $secret.Dispose();$emptySecret.Dispose()
    } $FunctionSource $Case
}

foreach($case in @('provided','provided-empty','provided-empty-password','provided-space-user','provided-null','default-user','default-empty-user','default-space-user','default-empty-password')){
    Test-PostgresCredential $source $case
    $checks++
}
Write-Host ('Passed '+$checks+' PostgreSQL credential checks; no deployment or credential output occurred.')
