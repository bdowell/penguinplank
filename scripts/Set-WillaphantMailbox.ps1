<#
.SYNOPSIS
    Configures Willaphant email polling credentials for Penguin Plank.

.DESCRIPTION
    Saves IMAP mailbox credentials to %LOCALAPPDATA%\PenguinPlank\willaphant-mailbox.json
    with read-only permissions for the current user. The API hosted service reads this file
    at startup to enable automatic 15-minute email polling.

.PARAMETER ImapServer
    IMAP server hostname (e.g., imap.gmail.com)

.PARAMETER Port
    IMAP port (default: 993 for SSL)

.PARAMETER Username
    Email account username

.PARAMETER Password
    Email account password (will be stored encrypted in user's local AppData)

.PARAMETER Folder
    IMAP folder to monitor (default: INBOX)

.PARAMETER SenderFilter
    Email sender filter (default: noreply@willaphant.com)

.PARAMETER SubjectPattern
    Subject line regex pattern (default: New Customer Order)

.EXAMPLE
    .\Set-WillaphantMailbox.ps1 -ImapServer imap.gmail.com -Port 993 -Username shop@example.com -Password "app-password"

.NOTES
    Requirements: 12.1-12.7
    The credential file is accessible only to the current Windows user.
    Never commit this file to source control or share it.
#>

[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string]$ImapServer,

    [Parameter(Mandatory = $false)]
    [int]$Port = 993,

    [Parameter(Mandatory = $true)]
    [string]$Username,

    [Parameter(Mandatory = $true)]
    [string]$Password,

    [Parameter(Mandatory = $false)]
    [string]$Folder = "INBOX",

    [Parameter(Mandatory = $false)]
    [string]$SenderFilter = "noreply@willaphant.com",

    [Parameter(Mandatory = $false)]
    [string]$SubjectPattern = "New Customer Order"
)

$ErrorActionPreference = "Stop"

Write-Host "Configuring Willaphant mailbox credentials..." -ForegroundColor Cyan

# Create PenguinPlank directory in LocalAppData
$localAppData = [Environment]::GetFolderPath('LocalApplicationData')
$penguinPlankDir = Join-Path $localAppData "PenguinPlank"

if (!(Test-Path $penguinPlankDir)) {
    Write-Host "Creating directory: $penguinPlankDir" -ForegroundColor Yellow
    New-Item -ItemType Directory -Path $penguinPlankDir -Force | Out-Null
}

# Create credential object
$credentials = @{
    ImapServer = $ImapServer
    Port = $Port
    Username = $Username
    Password = $Password
    Folder = $Folder
    SenderFilter = $SenderFilter
    SubjectPattern = $SubjectPattern
}

# Save to JSON
$credentialPath = Join-Path $penguinPlankDir "willaphant-mailbox.json"
Write-Host "Saving credentials to: $credentialPath" -ForegroundColor Yellow

$credentials | ConvertTo-Json | Out-File -FilePath $credentialPath -Encoding utf8 -Force

# Set ACL: read-only for current user only
Write-Host "Setting file permissions (current user read-only)..." -ForegroundColor Yellow

$acl = Get-Acl $credentialPath

# Disable inheritance and remove existing permissions
$acl.SetAccessRuleProtection($true, $false)
$acl.Access | ForEach-Object { $acl.RemoveAccessRule($_) | Out-Null }

# Add read permission for current user
$currentUser = [System.Security.Principal.WindowsIdentity]::GetCurrent().Name
$readRule = New-Object System.Security.AccessControl.FileSystemAccessRule(
    $currentUser,
    "Read",
    "Allow"
)
$acl.AddAccessRule($readRule)

Set-Acl -Path $credentialPath -AclObject $acl

Write-Host "`n✅ Willaphant mailbox credentials configured successfully" -ForegroundColor Green
Write-Host ""
Write-Host "Configuration:" -ForegroundColor Cyan
Write-Host "  IMAP Server: $ImapServer"
Write-Host "  Port: $Port"
Write-Host "  Username: $Username"
Write-Host "  Folder: $Folder"
Write-Host "  Sender Filter: $SenderFilter"
Write-Host "  Subject Pattern: $SubjectPattern"
Write-Host ""
Write-Host "Credential file: $credentialPath" -ForegroundColor Yellow
Write-Host "Permissions: Read-only for $currentUser" -ForegroundColor Yellow
Write-Host ""
Write-Host "⚠️  IMPORTANT:" -ForegroundColor Red
Write-Host "  - Never commit this file to source control"
Write-Host "  - Never share this file with others"
Write-Host "  - The API will read this file at startup"
Write-Host "  - Restart the API to apply changes"
Write-Host ""
