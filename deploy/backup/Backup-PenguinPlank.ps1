<#
.SYNOPSIS
Nightly Penguin Plank backup: SQL Server database + media file store as ONE backup set, copied to
an off-host protected location.

.DESCRIPTION
Run by Windows Task Scheduler (SQL Server Express has no SQL Server Agent). One run produces a
folder "ppbackup-<UTC stamp>" containing:
  database.bak     full database backup (WITH CHECKSUM, verified with RESTORE VERIFYONLY)
  media\           copy of the media file store
  manifest.json    timestamps, SQL Server/DB names, file counts, and SHA-256 of database.bak

Consistency: the database backup is taken FIRST and the media copy SECOND. Media files are
write-once (randomized keys), so every media row captured in the database backup has its file in the
media copy. A file uploaded between the two steps appears only as an orphan, which the media
orphan/missing-media detection reports after a restore; it never produces a missing file.

Off-host copy: the finished set is copied to -OffHostRoot (a protected UNC path or mounted
encrypted volume that only the backup account and the owner can read). The run fails (exit 2) if the
off-host copy cannot be completed and verified, so a missing off-host copy is never silent.

Secrets: none. The script uses Windows authentication to SQL Server; nothing is read from or written
to a connection string. (Only the restore drill in CI sets SQLCMDUSER/SQLCMDPASSWORD, which sqlcmd reads
itself, to reach a throwaway SQL Server container; production never sets them.) Never point this script at a database you do not intend to back up.

.PARAMETER SqlServerInstance  e.g. ".\SQLEXPRESS" (env PP_SQL_INSTANCE)
.PARAMETER Database           Database name (env PP_SQL_DATABASE)
.PARAMETER MediaRoot          FileStore:RootPath of the API (env PP_MEDIA_ROOT)
.PARAMETER BackupRoot         Local staging folder for backup sets (env PP_BACKUP_ROOT). The SQL
                              Server service account needs write access to it.
.PARAMETER OffHostRoot        Off-host protected destination (env PP_OFFHOST_ROOT)
.PARAMETER RetentionDays      Days to keep sets locally and off-host (default 14; newest set is always kept)
#>
[CmdletBinding(SupportsShouldProcess)]
param(
    [string]$SqlServerInstance = $env:PP_SQL_INSTANCE,
    [string]$Database = $env:PP_SQL_DATABASE,
    [string]$MediaRoot = $env:PP_MEDIA_ROOT,
    [string]$BackupRoot = $env:PP_BACKUP_ROOT,
    [string]$OffHostRoot = $env:PP_OFFHOST_ROOT,
    [ValidateRange(1, 3650)][int]$RetentionDays = 14
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
Import-Module (Join-Path $PSScriptRoot 'PenguinPlank.Ops.psm1') -Force
$script:SqlcmdAuth = @(Get-SqlcmdAuthArguments -SqlcmdUser $env:SQLCMDUSER)

function Write-OpsEvent([string]$Message, [string]$EntryType) {
    try { Write-EventLog -LogName Application -Source 'PenguinPlankOps' -EventId 4000 -EntryType $EntryType -Message $Message }
    catch { Write-Verbose "Event log unavailable: $_" }
}

function Invoke-Sql([string]$Query) {
    $auth = @($script:SqlcmdAuth)
    $output = & sqlcmd -S $SqlServerInstance @auth -b -h -1 -W -Q $Query
    if ($LASTEXITCODE -ne 0) { throw "sqlcmd failed (exit $LASTEXITCODE): $($output -join ' ')" }
    $output
}

function Get-TreeStats([string]$Path) {
    $files = @(Get-ChildItem -LiteralPath $Path -Recurse -File -ErrorAction SilentlyContinue)
    [pscustomobject]@{
        FileCount = $files.Count
        TotalBytes = [long]($files | Measure-Object -Property Length -Sum).Sum
    }
}

try {
    foreach ($required in @('SqlServerInstance', 'Database', 'MediaRoot', 'BackupRoot', 'OffHostRoot')) {
        if ([string]::IsNullOrWhiteSpace((Get-Variable $required).Value)) {
            throw "$required is required (parameter or PP_* environment variable)."
        }
    }
    Assert-SafeSqlIdentifier $Database
    if (-not (Test-Path -LiteralPath $MediaRoot -PathType Container)) { throw "MediaRoot '$MediaRoot' does not exist." }
    if ([System.IO.Path]::GetFullPath($OffHostRoot).TrimEnd('\', '/') -ieq [System.IO.Path]::GetFullPath($BackupRoot).TrimEnd('\', '/')) {
        throw 'OffHostRoot must differ from BackupRoot; the off-host copy has to be on another host or volume.'
    }

    $startedUtc = [datetime]::UtcNow
    $setName = Get-BackupSetName -UtcNow $startedUtc
    $setPath = Join-Path $BackupRoot $setName
    $bakPath = Join-Path $setPath 'database.bak'
    $mediaCopy = Join-Path $setPath 'media'

    if (-not $PSCmdlet.ShouldProcess("$SqlServerInstance/$Database + $MediaRoot", "Back up to $setPath and $OffHostRoot")) { return }

    New-Item -ItemType Directory -Path $setPath -Force | Out-Null

    # 1. Database first (see Consistency above).
    $bakLiteral = ConvertTo-SqlLiteral $bakPath
    Invoke-Sql "BACKUP DATABASE [$Database] TO DISK = N'$bakLiteral' WITH CHECKSUM, INIT, STATS = 10;" | Out-Null
    Invoke-Sql "RESTORE VERIFYONLY FROM DISK = N'$bakLiteral' WITH CHECKSUM;" | Out-Null
    $bakHash = (Get-FileHash -LiteralPath $bakPath -Algorithm SHA256).Hash

    # 2. Media second.
    New-Item -ItemType Directory -Path $mediaCopy -Force | Out-Null
    Copy-DirectoryTree $MediaRoot $mediaCopy
    $mediaStats = Get-TreeStats $mediaCopy

    $manifest = [ordered]@{
        formatVersion   = 1
        setName         = $setName
        startedUtc      = $startedUtc.ToString('o')
        completedUtc    = [datetime]::UtcNow.ToString('o')
        sqlServer       = $SqlServerInstance
        database        = $Database
        databaseBackup  = [ordered]@{ file = 'database.bak'; sha256 = $bakHash; bytes = (Get-Item -LiteralPath $bakPath).Length }
        media           = [ordered]@{ folder = 'media'; fileCount = $mediaStats.FileCount; totalBytes = $mediaStats.TotalBytes }
    }
    $manifest | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath (Join-Path $setPath 'manifest.json') -Encoding UTF8

    # 3. Off-host protected copy, then verify it by hash and file count.
    $offHostSet = Join-Path $OffHostRoot $setName
    New-Item -ItemType Directory -Path $offHostSet -Force | Out-Null
    Copy-DirectoryTree $setPath $offHostSet
    $offHash = (Get-FileHash -LiteralPath (Join-Path $offHostSet 'database.bak') -Algorithm SHA256).Hash
    $offStats = Get-TreeStats (Join-Path $offHostSet 'media')
    if ($offHash -ne $bakHash -or $offStats.FileCount -ne $mediaStats.FileCount) {
        throw "Off-host copy verification failed for $setName (hash or media file count differs)."
    }

    # 4. Retention: prune only well-formed ppbackup-* folders, never the newest set.
    foreach ($root in @($BackupRoot, $OffHostRoot)) {
        $names = @(Get-ChildItem -LiteralPath $root -Directory | ForEach-Object { $_.Name })
        foreach ($expired in (Get-ExpiredBackupSetNames -SetNames $names -UtcNow ([datetime]::UtcNow) -RetentionDays $RetentionDays)) {
            Remove-Item -LiteralPath (Join-Path $root $expired) -Recurse -Force
        }
    }

    $summary = "Backup $setName succeeded: database $([math]::Round($manifest.databaseBackup.bytes / 1MB, 1)) MB, $($mediaStats.FileCount) media files, off-host copy verified."
    Write-Output $summary
    Write-OpsEvent $summary 'Information'
    exit 0
}
catch {
    $failure = "Penguin Plank backup FAILED: $($_.Exception.Message)"
    Write-OpsEvent $failure 'Error'
    Write-Error $failure
    exit 2
}
