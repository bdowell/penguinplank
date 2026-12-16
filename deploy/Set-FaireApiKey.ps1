<#
.SYNOPSIS
Stores the Faire Brand API key in this computer's .NET user-secrets for the Penguin Plank API.
.DESCRIPTION
You type the key at a hidden prompt. It is never echoed, never written to a file, never passed as a process argument, and never logged.
The key is passed to the secrets tool through standard input as JSON, so it never appears in the process list.
The key is stored under the configuration name Faire:ApiKey in the user-secrets store of src\PenguinPlank.Api, which lives in
your Windows profile, outside the repository. For a server, set the environment variable Faire__ApiKey instead.
Run it again to replace the key. Use -Remove to delete it.
.EXAMPLE
.\deploy\Set-FaireApiKey.ps1
#>
[CmdletBinding()]
param([switch]$Remove)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$project = Join-Path (Split-Path -Parent $PSScriptRoot) 'src\PenguinPlank.Api'
if ($Remove) {
    $exitCode = 0
    dotnet user-secrets remove 'Faire:ApiKey' --project $project
    $exitCode = $LASTEXITCODE
    if ($exitCode -ne 0) {
        throw "dotnet user-secrets remove failed with exit code $exitCode."
    }
    return
}
$secure = Read-Host 'Faire Brand API key' -AsSecureString
$key = [System.Net.NetworkCredential]::new('', $secure).Password
try {
    if ([string]::IsNullOrWhiteSpace($key)) { throw 'No key entered; nothing was saved.' }
    
    # Build JSON payload in memory and pipe through stdin to avoid process arguments.
    $json = @{ 'Faire:ApiKey' = $key } | ConvertTo-Json -Compress
    $exitCode = 0
    $json | dotnet user-secrets set --project $project | Out-Null
    $exitCode = $LASTEXITCODE
    
    if ($exitCode -ne 0) {
        throw "dotnet user-secrets set failed with exit code $exitCode."
    }
    
    Write-Host 'Faire API key saved to your user-secrets (value not shown).'
}
finally {
    Remove-Variable key, secure, json -ErrorAction SilentlyContinue
}
