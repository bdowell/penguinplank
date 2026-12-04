# Helpers shared by the Penguin Plank backup, restore, and capacity scripts. Apart from the single
# file-copy helper (Copy-DirectoryTree) every function is pure and takes explicit inputs, so it can be
# exercised without SQL Server or a file system (see Test-OpsModule.ps1). Keep this file ASCII-only.

Set-StrictMode -Version Latest

# The project targets SQL Server 2025 Express, whose per-database size limit is 50 GB
# (design: Data Persistence, A6). Warn at 70% and escalate at 85%.
$script:ExpressDatabaseLimitBytes = 50GB
$script:WarningFraction = 0.70
$script:CriticalFraction = 0.85

function Get-CapacityLevel {
    <#
    .SYNOPSIS
    Classifies database data size against the Express limit: Ok (<70%), Warning (>=70%), Critical (>=85%).
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][ValidateRange(0, [long]::MaxValue)][long]$UsedBytes,
        [ValidateRange(1, [long]::MaxValue)][long]$LimitBytes = $script:ExpressDatabaseLimitBytes,
        [ValidateRange(0.01, 1.0)][double]$WarningFraction = $script:WarningFraction,
        [ValidateRange(0.01, 1.0)][double]$CriticalFraction = $script:CriticalFraction
    )

    if ($WarningFraction -ge $CriticalFraction) {
        throw 'WarningFraction must be lower than CriticalFraction.'
    }

    $fraction = $UsedBytes / $LimitBytes
    $level = 'Ok'
    if ($fraction -ge $CriticalFraction) { $level = 'Critical' }
    elseif ($fraction -ge $WarningFraction) { $level = 'Warning' }

    [pscustomobject]@{
        Level           = $level
        UsedBytes       = $UsedBytes
        LimitBytes      = $LimitBytes
        PercentUsed     = [math]::Round($fraction * 100, 1)
    }
}

function Get-BackupSetName {
    <#
    .SYNOPSIS
    Builds the folder name for a backup set from an explicit UTC instant.
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][datetime]$UtcNow)

    'ppbackup-' + $UtcNow.ToUniversalTime().ToString('yyyyMMddTHHmmssZ')
}

function Get-ExpiredBackupSetNames {
    <#
    .SYNOPSIS
    Returns the backup-set names older than the retention window. Names that do not match the
    ppbackup-<UTC stamp> pattern are never returned, so unrelated folders are never pruned. The
    newest set is always kept, even if it is older than the window.
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][AllowEmptyCollection()][string[]]$SetNames,
        [Parameter(Mandatory)][datetime]$UtcNow,
        [Parameter(Mandatory)][ValidateRange(1, 3650)][int]$RetentionDays
    )

    $parsed = foreach ($name in $SetNames) {
        $stamp = [datetime]::MinValue
        if ($name -match '^ppbackup-(\d{8}T\d{6}Z)$' -and
            [datetime]::TryParseExact($Matches[1], "yyyyMMdd'T'HHmmss'Z'", [cultureinfo]::InvariantCulture,
                [System.Globalization.DateTimeStyles]::AssumeUniversal -bor [System.Globalization.DateTimeStyles]::AdjustToUniversal,
                [ref]$stamp)) {
            [pscustomobject]@{ Name = $name; Stamp = $stamp }
        }
    }

    $ordered = @($parsed | Sort-Object Stamp -Descending)
    if ($ordered.Count -le 1) { return @() }

    $cutoff = $UtcNow.ToUniversalTime().AddDays(-$RetentionDays)
    @($ordered | Select-Object -Skip 1 | Where-Object { $_.Stamp -lt $cutoff } | ForEach-Object { $_.Name })
}

function ConvertTo-SqlLiteral {
    <#
    .SYNOPSIS
    Escapes a value for use inside a single-quoted T-SQL string literal.
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][string]$Value)

    $Value.Replace("'", "''")
}

function Assert-SafeSqlIdentifier {
    <#
    .SYNOPSIS
    Rejects database names that are not plain identifiers, so they can be bracket-quoted safely.
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][string]$Name)

    if ($Name -notmatch '^[A-Za-z0-9_][A-Za-z0-9_\-]{0,127}$') {
        throw "Database name '$Name' is not a plain identifier (letters, digits, underscore, hyphen)."
    }
}

function Get-SqlcmdAuthArguments {
    <#
    .SYNOPSIS
    Returns the sqlcmd arguments that select the authentication mode.
    .DESCRIPTION
    Production uses Windows authentication (-E). When SqlcmdUser is set (the sqlcmd environment
    variable SQLCMDUSER, with SQLCMDPASSWORD read by sqlcmd itself) the scripts use SQL authentication
    instead and trust the server certificate (-C); this is how the restore drill reaches the
    SQL Server container in CI. The password is never an argument, so it cannot appear in a process list.
    #>
    [CmdletBinding()]
    param([AllowNull()][AllowEmptyString()][string]$SqlcmdUser)

    if ([string]::IsNullOrWhiteSpace($SqlcmdUser)) { return @('-E') }
    @('-C')
}

function Test-IsWindowsPlatform {
    <#
    .SYNOPSIS
    True on Windows. Works in Windows PowerShell 5.1, which has no $IsWindows variable.
    #>
    [CmdletBinding()]
    param()

    [System.Environment]::OSVersion.Platform -eq [System.PlatformID]::Win32NT
}

function Copy-DirectoryTree {
    <#
    .SYNOPSIS
    Copies a folder tree without deleting anything at the destination (no mirroring).
    .DESCRIPTION
    Uses robocopy on Windows (retries, timestamps preserved; exit codes below 8 are success) and
    Copy-Item elsewhere, so the backup and restore scripts also run on PowerShell 7 on Linux.
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][string]$Source,
        [Parameter(Mandatory)][string]$Destination
    )

    if (Test-IsWindowsPlatform) {
        & robocopy $Source $Destination /E /COPY:DAT /R:3 /W:5 /NFL /NDL /NP /NJH /NJS | Out-Null
        if ($LASTEXITCODE -ge 8) { throw "robocopy $Source -> $Destination failed (exit $LASTEXITCODE)." }
        return
    }

    New-Item -ItemType Directory -Path $Destination -Force | Out-Null
    Get-ChildItem -LiteralPath $Source -Force | Copy-Item -Destination $Destination -Recurse -Force
}

Export-ModuleMember -Function Get-CapacityLevel, Get-BackupSetName, Get-ExpiredBackupSetNames, ConvertTo-SqlLiteral, Assert-SafeSqlIdentifier, Get-SqlcmdAuthArguments, Test-IsWindowsPlatform, Copy-DirectoryTree
