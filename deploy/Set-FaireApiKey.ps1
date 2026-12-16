<#
.SYNOPSIS
Stores the Faire Brand API key in this computer's .NET user-secrets for the Penguin Plank API.
.DESCRIPTION
You type the key at a hidden prompt. It is never echoed, never written to a file in the repository, and never logged. It is passed to the secrets tool as an argument, so it is briefly visible in this computer's process list.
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
    dotnet user-secrets remove 'Faire:ApiKey' --project $project
    return
}
$secure = Read-Host 'Faire Brand API key' -AsSecureString
$key = [System.Net.NetworkCredential]::new('', $secure).Password
try {
    if ([string]::IsNullOrWhiteSpace($key)) { throw 'No key entered; nothing was saved.' }
    dotnet user-secrets set 'Faire:ApiKey' $key --project $project | Out-Null
    Write-Host 'Faire API key saved to your user-secrets (value not shown).'
}
finally {
    Remove-Variable key, secure -ErrorAction SilentlyContinue
}
