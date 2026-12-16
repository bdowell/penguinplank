<#
.SYNOPSIS
Stores Shopify Client ID and Client Secret in this computer's .NET user-secrets for the Penguin Plank API.
.DESCRIPTION
You type the credentials at hidden prompts. They are never echoed, never written to a file, never passed as process arguments, and never logged.
The credentials are passed to the secrets tool through standard input as JSON, so they never appear in the process list.
The credentials are stored under Shopify:ClientCredentials:<CredentialReference>:ClientId and ClientSecret in the user-secrets store
of src\PenguinPlank.Api, which lives in your Windows profile, outside the repository.
The CredentialReference defaults to 'main' and must match the CredentialReference column in the IntegrationConnections database row.
For a server, set environment variables Shopify__ClientCredentials__<CredentialReference>__ClientId and
Shopify__ClientCredentials__<CredentialReference>__ClientSecret instead.
Run it again to replace the credentials. Use -Remove to delete them.
.PARAMETER CredentialReference
The credential reference name. Must match the database IntegrationConnections.CredentialReference value. Defaults to 'main'.
.PARAMETER Remove
Removes the credentials instead of setting them.
.EXAMPLE
.\deploy\Set-ShopifyCredentials.ps1
.EXAMPLE
.\deploy\Set-ShopifyCredentials.ps1 -CredentialReference 'main'
.EXAMPLE
.\deploy\Set-ShopifyCredentials.ps1 -Remove
#>
[CmdletBinding()]
param(
    [string]$CredentialReference = 'main',
    [switch]$Remove
)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

if ([string]::IsNullOrWhiteSpace($CredentialReference)) {
    throw 'CredentialReference cannot be empty.'
}

$project = Join-Path (Split-Path -Parent $PSScriptRoot) 'src\PenguinPlank.Api'
$clientIdKey = "Shopify:ClientCredentials:${CredentialReference}:ClientId"
$clientSecretKey = "Shopify:ClientCredentials:${CredentialReference}:ClientSecret"

if ($Remove) {
    $exitCode = 0
    dotnet user-secrets remove $clientIdKey --project $project
    $exitCode = $LASTEXITCODE
    if ($exitCode -ne 0) {
        throw "dotnet user-secrets remove failed for ClientId with exit code $exitCode."
    }
    
    dotnet user-secrets remove $clientSecretKey --project $project
    $exitCode = $LASTEXITCODE
    if ($exitCode -ne 0) {
        throw "dotnet user-secrets remove failed for ClientSecret with exit code $exitCode."
    }
    
    Write-Host "Shopify credentials for reference '$CredentialReference' removed from user-secrets."
    return
}

$secureClientId = Read-Host "Shopify Client ID (credential reference '$CredentialReference')" -AsSecureString
$clientId = [System.Net.NetworkCredential]::new('', $secureClientId).Password

$secureClientSecret = Read-Host "Shopify Client Secret (credential reference '$CredentialReference')" -AsSecureString
$clientSecret = [System.Net.NetworkCredential]::new('', $secureClientSecret).Password

try {
    if ([string]::IsNullOrWhiteSpace($clientId)) { throw 'No Client ID entered; nothing was saved.' }
    if ([string]::IsNullOrWhiteSpace($clientSecret)) { throw 'No Client Secret entered; nothing was saved.' }
    
    # Build JSON payload in memory and pipe through stdin to avoid process arguments.
    $json = @{
        $clientIdKey = $clientId
        $clientSecretKey = $clientSecret
    } | ConvertTo-Json -Compress
    
    $exitCode = 0
    $json | dotnet user-secrets set --project $project | Out-Null
    $exitCode = $LASTEXITCODE
    
    if ($exitCode -ne 0) {
        throw "dotnet user-secrets set failed with exit code $exitCode."
    }
    
    Write-Host "Shopify credentials for reference '$CredentialReference' saved to your user-secrets (values not shown)."
}
finally {
    Remove-Variable clientId, clientSecret, secureClientId, secureClientSecret, json -ErrorAction SilentlyContinue
}
