<#
.SYNOPSIS
Restores a Penguin Plank backup set (database + media) into a target environment.

.DESCRIPTION
Verifies the set against its manifest (SHA-256 of database.bak, media file count), restores the
database under -TargetDatabase, and copies media into -TargetMediaRoot. It refuses to overwrite an
existing database or a non-empty media folder unless -Force is given, so a restore cannot silently
replace live data. For a drill, restore to a NEW database name and an empty media folder on a
non-production instance (docs/runbook-deployment-backup-restore.md section 6).

After the restore, point the API at the restored database, run the smoke check from the runbook, and
run the media orphan/missing-media detection to reconcile any file uploaded after the database
backup was taken.

.PARAMETER BackupSetPath      Folder "ppbackup-<stamp>" (local or off-host copy)
.PARAMETER SqlServerInstance  Target instance (env PP_SQL_INSTANCE)
.PARAMETER TargetDatabase     Database name to create
.PARAMETER TargetMediaRoot    Empty folder that becomes FileStore:RootPath
.PARAMETER Force              Allow replacing an existing target database / non-empty media folder
#>
[CmdletBinding(SupportsShouldProcess, ConfirmImpact = 'High')]
param(
    [Parameter(Mandatory)][string]$BackupSetPath,
    [string]$SqlServerInstance = $env:PP_SQL_INSTANCE,
    [Parameter(Mandatory)][string]$TargetDatabase,
    [Parameter(Mandatory)][string]$TargetMediaRoot,
    [switch]$Force
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
Import-Module (Join-Path $PSScriptRoot 'PenguinPlank.Ops.psm1') -Force
$script:SqlcmdAuth = @(Get-SqlcmdAuthArguments -SqlcmdUser $env:SQLCMDUSER)

function Invoke-Sql([string]$Query) {
    $auth = @($script:SqlcmdAuth)
    $output = & sqlcmd -S $SqlServerInstance @auth -b -h -1 -W -Q $Query
    if ($LASTEXITCODE -ne 0) { throw "sqlcmd failed (exit $LASTEXITCODE): $($output -join ' ')" }
    $output
}

try {
    if ([string]::IsNullOrWhiteSpace($SqlServerInstance)) { throw 'SqlServerInstance is required (parameter or PP_SQL_INSTANCE).' }
    Assert-SafeSqlIdentifier $TargetDatabase

    $manifestPath = Join-Path $BackupSetPath 'manifest.json'
    $bakPath = Join-Path $BackupSetPath 'database.bak'
    $mediaSource = Join-Path $BackupSetPath 'media'
    foreach ($p in @($manifestPath, $bakPath)) { if (-not (Test-Path -LiteralPath $p -PathType Leaf)) { throw "Backup set is incomplete: $p is missing." } }
    if (-not (Test-Path -LiteralPath $mediaSource -PathType Container)) { throw "Backup set is incomplete: $mediaSource is missing." }

    $manifest = Get-Content -LiteralPath $manifestPath -Raw | ConvertFrom-Json
    $actualHash = (Get-FileHash -LiteralPath $bakPath -Algorithm SHA256).Hash
    if ($actualHash -ne $manifest.databaseBackup.sha256) { throw 'database.bak does not match the manifest SHA-256; the set is corrupt or altered.' }
    $mediaCount = @(Get-ChildItem -LiteralPath $mediaSource -Recurse -File).Count
    if ($mediaCount -ne [int]$manifest.media.fileCount) { throw "Media file count $mediaCount does not match the manifest ($($manifest.media.fileCount))." }

    $existing = (Invoke-Sql "SET NOCOUNT ON; SELECT COUNT(*) FROM sys.databases WHERE name = N'$(ConvertTo-SqlLiteral $TargetDatabase)';" | Where-Object { $_ -match '^\d+$' } | Select-Object -First 1)
    if ([int]$existing -gt 0 -and -not $Force) { throw "Database '$TargetDatabase' already exists. Choose a new name or pass -Force." }

    if (Test-Path -LiteralPath $TargetMediaRoot) {
        $nonEmpty = @(Get-ChildItem -LiteralPath $TargetMediaRoot -Force).Count -gt 0
        if ($nonEmpty -and -not $Force) { throw "TargetMediaRoot '$TargetMediaRoot' is not empty. Use an empty folder or pass -Force." }
    }

    if (-not $PSCmdlet.ShouldProcess("$SqlServerInstance/$TargetDatabase and $TargetMediaRoot", "Restore $($manifest.setName)")) { return }

    # Place data/log files in the target instance default locations under the new database name.
    $paths = @(Invoke-Sql "SET NOCOUNT ON; SELECT CAST(SERVERPROPERTY('InstanceDefaultDataPath') AS nvarchar(512)) + N'|' + CAST(SERVERPROPERTY('InstanceDefaultLogPath') AS nvarchar(512));" | Where-Object { $_ -match '\|' })[0].Split('|')
    $dataDir = $paths[0].Trim(); $logDir = $paths[1].Trim()

    # '|'-delimited output (sqlcmd -s): LogicalName|PhysicalName|Type are the first three columns.
    $auth = @($script:SqlcmdAuth)
    $fileList = & sqlcmd -S $SqlServerInstance @auth -b -h -1 -W -s '|' -Q "SET NOCOUNT ON; RESTORE FILELISTONLY FROM DISK = N'$(ConvertTo-SqlLiteral $bakPath)';"
    if ($LASTEXITCODE -ne 0) { throw "RESTORE FILELISTONLY failed (exit $LASTEXITCODE)." }
    $moves = @()
    foreach ($line in ($fileList | Where-Object { $_ -match '\|' })) {
        $columns = $line -split '\|'
        $logical = $columns[0]
        $kind = $columns[2]
        $leaf = "$TargetDatabase`_$($logical -replace '[^A-Za-z0-9_]', '_')"
        $dir = if ($kind -eq 'L') { $logDir } else { $dataDir }
        $ext = if ($kind -eq 'L') { '.ldf' } else { '.mdf' }
        $moves += "MOVE N'$(ConvertTo-SqlLiteral $logical)' TO N'$(ConvertTo-SqlLiteral (Join-Path $dir ($leaf + $ext)))'"
    }
    if ($moves.Count -eq 0) { throw 'Could not read the file list from the backup.' }

    $replace = if ($Force) { ', REPLACE' } else { '' }
    Invoke-Sql "RESTORE DATABASE [$TargetDatabase] FROM DISK = N'$(ConvertTo-SqlLiteral $bakPath)' WITH CHECKSUM, $($moves -join ', ')$replace, STATS = 10;" | Out-Null

    New-Item -ItemType Directory -Path $TargetMediaRoot -Force | Out-Null
    Copy-DirectoryTree $mediaSource $TargetMediaRoot

    Write-Output "Restored $($manifest.setName) to $SqlServerInstance/$TargetDatabase and $TargetMediaRoot ($mediaCount media files). Next: grant the runtime login (deploy/sql/02-create-runtime-principal.sql), set FileStore__RootPath, run the smoke check."
    exit 0
}
catch {
    Write-Error "Penguin Plank restore FAILED: $($_.Exception.Message)"
    exit 2
}
