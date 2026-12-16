<#
.SYNOPSIS
Repairs incorrectly stored Shopify credentials by copying from <credentialReference> to main.
.DESCRIPTION
This script reads the credentials stored under the literal placeholder name
Shopify:ClientCredentials:<credentialReference>:ClientId and ClientSecret, then writes them
to the correct keys Shopify:ClientCredentials:main:ClientId and ClientSecret.

All operations are performed in memory. Credentials are never displayed, logged, or passed
as process arguments. The original <credentialReference> entries are preserved until you
explicitly remove them.

If main credentials already exist, the script refuses to overwrite them without -Force.
.PARAMETER Force
Overwrite existing main credentials if present.
.EXAMPLE
.\deploy\Repair-ShopifyCredentials.ps1
#>
[CmdletBinding()]
param([switch]$Force)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$project = Join-Path (Split-Path -Parent $PSScriptRoot) 'src\PenguinPlank.Api'

# Read all user-secrets as JSON
$secretsJson = dotnet user-secrets list --json --project $project 2>&1
$exitCode = $LASTEXITCODE
if ($exitCode -ne 0) {
    throw "Failed to read user-secrets with exit code $exitCode."
}

$secrets = $secretsJson | ConvertFrom-Json

# Check if source credentials exist
$sourceIdKey = 'Shopify:ClientCredentials:<credentialReference>:ClientId'
$sourceSecretKey = 'Shopify:ClientCredentials:<credentialReference>:ClientSecret'
$targetIdKey = 'Shopify:ClientCredentials:main:ClientId'
$targetSecretKey = 'Shopify:ClientCredentials:main:ClientSecret'

$sourceId = $secrets.$sourceIdKey
$sourceSecret = $secrets.$sourceSecretKey

if ([string]::IsNullOrWhiteSpace($sourceId) -or [string]::IsNullOrWhiteSpace($sourceSecret)) {
    Write-Host "No credentials found under <credentialReference> placeholder keys."
    Write-Host "Nothing to repair. Use Set-ShopifyCredentials.ps1 to add new credentials."
    return
}

# Check if target credentials already exist
$targetId = $secrets.$targetIdKey
$targetSecret = $secrets.$targetSecretKey
$targetExists = -not [string]::IsNullOrWhiteSpace($targetId) -or -not [string]::IsNullOrWhiteSpace($targetSecret)

if ($targetExists -and -not $Force) {
    Write-Host "Credentials already exist under 'main' reference."
    Write-Host "Use -Force to overwrite them, or verify they are correct with:"
    Write-Host "  dotnet user-secrets list --project $project | Select-String 'Shopify:ClientCredentials:main'"
    return
}

try {
    # Build JSON payload in memory and pipe through stdin
    $payload = @{
        $targetIdKey = $sourceId
        $targetSecretKey = $sourceSecret
    } | ConvertTo-Json -Compress
    
    $exitCode = 0
    $payload | dotnet user-secrets set --project $project | Out-Null
    $exitCode = $LASTEXITCODE
    
    if ($exitCode -ne 0) {
        throw "Failed to write corrected credentials with exit code $exitCode."
    }
    
    Write-Host "Successfully copied credentials from <credentialReference> to 'main' reference."
    Write-Host "The original <credentialReference> entries remain in user-secrets."
    Write-Host ""
    Write-Host "To remove the old entries after verifying the application works:"
    Write-Host "  dotnet user-secrets remove '$sourceIdKey' --project $project"
    Write-Host "  dotnet user-secrets remove '$sourceSecretKey' --project $project"
}
finally {
    Remove-Variable payload, sourceId, sourceSecret -ErrorAction SilentlyContinue
}
