<#
.SYNOPSIS
Warns when the Penguin Plank database data size reaches 70% (Warning) or 85% (Critical) of the
SQL Server Express 50 GB limit, and when free disk space on the data/backup volumes is low.

.DESCRIPTION
Read-only: runs one SELECT against sys.master_files. Exit code 0 = Ok, 1 = Warning, 2 = Critical or
error. Schedule it daily (Register-BackupTask.ps1 does this) and alert on a non-zero exit code.
Connects with Windows authentication; the account needs VIEW ANY DEFINITION or membership of a role
that can read sys.master_files for the database.

.PARAMETER SqlServerInstance
Instance name, e.g. ".\SQLEXPRESS". Defaults to env PP_SQL_INSTANCE.

.PARAMETER Database
Database name. Defaults to env PP_SQL_DATABASE.

.PARAMETER BackupRoot
Optional local backup staging folder whose volume free space is also checked.

.PARAMETER MinimumFreeDiskPercent
Free-space percentage on checked volumes below which the result is escalated to Warning.
#>
[CmdletBinding()]
param(
    [string]$SqlServerInstance = $env:PP_SQL_INSTANCE,
    [string]$Database = $env:PP_SQL_DATABASE,
    [string]$BackupRoot = $env:PP_BACKUP_ROOT,
    [ValidateRange(1, 90)][int]$MinimumFreeDiskPercent = 15
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
Import-Module (Join-Path $PSScriptRoot 'PenguinPlank.Ops.psm1') -Force

function Write-OpsEvent([string]$Message, [string]$EntryType) {
    # Best effort: the Event Log source is created by Register-BackupTask.ps1 (needs admin once).
    try { Write-EventLog -LogName Application -Source 'PenguinPlankOps' -EventId 4100 -EntryType $EntryType -Message $Message }
    catch { Write-Verbose "Event log unavailable: $_" }
}

try {
    if ([string]::IsNullOrWhiteSpace($SqlServerInstance) -or [string]::IsNullOrWhiteSpace($Database)) {
        throw 'SqlServerInstance and Database are required (parameters or PP_SQL_INSTANCE / PP_SQL_DATABASE).'
    }
    Assert-SafeSqlIdentifier $Database

    $query = "SET NOCOUNT ON; SELECT CAST(COALESCE(SUM(CAST(size AS bigint)), 0) * 8192 AS bigint) FROM sys.master_files WHERE database_id = DB_ID(N'$(ConvertTo-SqlLiteral $Database)') AND type = 0;"
    $raw = & sqlcmd -S $SqlServerInstance -E -b -h -1 -W -Q $query
    if ($LASTEXITCODE -ne 0) { throw "sqlcmd failed with exit code $LASTEXITCODE." }
    $usedBytes = [long](($raw | Where-Object { $_ -match '^\d+$' } | Select-Object -First 1))

    $capacity = Get-CapacityLevel -UsedBytes $usedBytes
    $level = $capacity.Level
    $messages = @("Database '$Database' data size is $($capacity.PercentUsed)% of the Express limit ($([math]::Round($usedBytes / 1GB, 2)) GB of $([math]::Round($capacity.LimitBytes / 1GB)) GB): $level.")

    $roots = @($BackupRoot) | Where-Object { -not [string]::IsNullOrWhiteSpace($_) }
    foreach ($root in $roots) {
        $driveName = [System.IO.Path]::GetPathRoot((Resolve-Path -LiteralPath $root).Path).TrimEnd('\').TrimEnd(':')
        $drive = Get-PSDrive -Name $driveName -PSProvider FileSystem -ErrorAction Stop
        $total = $drive.Used + $drive.Free
        $freePercent = if ($total -gt 0) { [math]::Round(100.0 * $drive.Free / $total, 1) } else { 0 }
        if ($freePercent -lt $MinimumFreeDiskPercent) {
            $messages += "Volume ${driveName}: has only $freePercent% free (minimum $MinimumFreeDiskPercent%)."
            if ($level -eq 'Ok') { $level = 'Warning' }
        }
    }

    $messages | ForEach-Object { Write-Output $_ }
    switch ($level) {
        'Critical' { Write-OpsEvent ($messages -join ' ') 'Error'; exit 2 }
        'Warning'  { Write-OpsEvent ($messages -join ' ') 'Warning'; exit 1 }
        default    { exit 0 }
    }
}
catch {
    Write-OpsEvent "Capacity check failed: $($_.Exception.Message)" 'Error'
    Write-Error "Capacity check failed: $($_.Exception.Message)"
    exit 2
}
