<#
.SYNOPSIS
Registers the nightly backup and daily capacity-check jobs in Windows Task Scheduler and creates the
"PenguinPlankOps" Event Log source. Run once, elevated, on the application host.

.DESCRIPTION
Task Scheduler is used because SQL Server Express has no SQL Server Agent. Both tasks run as a
dedicated low-privilege account (-RunAsUser; a group Managed Service Account such as
"DOMAIN\ppbackup$" is preferred so no password is stored). That account needs: SQL login with
db_backupoperator (deploy/sql/03-create-backup-principal.sql), read access to the media folder, and
write access to the local backup folder and the off-host destination. The SQL Server service account
needs write access to the local backup folder.

Configuration (instance, database, paths) is passed to the tasks as machine-level environment
variables PP_SQL_INSTANCE, PP_SQL_DATABASE, PP_MEDIA_ROOT, PP_BACKUP_ROOT, PP_OFFHOST_ROOT, set by
the operator (see the runbook). No secret is stored by this script.

.PARAMETER RunAsUser     Account the tasks run as, e.g. "DOMAIN\ppbackup$" (gMSA) or ".\ppbackup".
.PARAMETER Credential    Required only for a non-gMSA account (password stored by Task Scheduler).
.PARAMETER BackupTime    Local time of the nightly backup (default 02:00).
.PARAMETER CapacityTime  Local time of the daily capacity check (default 06:00).
#>
[CmdletBinding(SupportsShouldProcess)]
param(
    [Parameter(Mandatory)][string]$RunAsUser,
    [pscredential]$Credential,
    [string]$BackupTime = '02:00',
    [string]$CapacityTime = '06:00'
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$scriptDir = $PSScriptRoot
$powershell = Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\powershell.exe'

function New-OpsTask([string]$Name, [string]$ScriptFile, [string]$At) {
    $arguments = "-NoProfile -NonInteractive -ExecutionPolicy RemoteSigned -File `"$(Join-Path $scriptDir $ScriptFile)`""
    $action = New-ScheduledTaskAction -Execute $powershell -Argument $arguments
    $trigger = New-ScheduledTaskTrigger -Daily -At $At
    $settings = New-ScheduledTaskSettingsSet -StartWhenAvailable -ExecutionTimeLimit (New-TimeSpan -Hours 3) -MultipleInstances IgnoreNew

    if ($PSCmdlet.ShouldProcess($Name, "Register scheduled task as $RunAsUser")) {
        if ($Credential) {
            Register-ScheduledTask -TaskName $Name -Action $action -Trigger $trigger -Settings $settings `
                -User $Credential.UserName -Password $Credential.GetNetworkCredential().Password -RunLevel Limited -Force | Out-Null
        }
        else {
            $principal = New-ScheduledTaskPrincipal -UserId $RunAsUser -LogonType Password -RunLevel Limited
            Register-ScheduledTask -TaskName $Name -Action $action -Trigger $trigger -Settings $settings -Principal $principal -Force | Out-Null
        }
    }
}

if ($PSCmdlet.ShouldProcess('PenguinPlankOps', 'Create Event Log source')) {
    if (-not [System.Diagnostics.EventLog]::SourceExists('PenguinPlankOps')) {
        New-EventLog -LogName Application -Source 'PenguinPlankOps'
    }
}

New-OpsTask -Name 'PenguinPlank Nightly Backup' -ScriptFile 'Backup-PenguinPlank.ps1' -At $BackupTime
New-OpsTask -Name 'PenguinPlank Capacity Check' -ScriptFile 'Test-DatabaseCapacity.ps1' -At $CapacityTime
Write-Output 'Registered. Verify with: Get-ScheduledTask -TaskName "PenguinPlank*". Run the backup once on a NON-production instance before relying on it.'
