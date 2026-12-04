# Self-test for the pure helpers in PenguinPlank.Ops.psm1. Touches no database or backup location.
# Usage: powershell -NoProfile -File deploy\backup\Test-OpsModule.ps1   (exit code 0 = pass)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
Import-Module (Join-Path $PSScriptRoot 'PenguinPlank.Ops.psm1') -Force

$failures = New-Object System.Collections.Generic.List[string]
function Assert-Equal($Name, $Expected, $Actual) {
    if ("$Expected" -ne "$Actual") { $failures.Add("$Name : expected '$Expected' but got '$Actual'") }
}

$limit = 50GB
Assert-Equal 'cap below 70%'        'Ok'       (Get-CapacityLevel -UsedBytes ([long]($limit * 0.699))).Level
Assert-Equal 'cap exactly 70%'      'Warning'  (Get-CapacityLevel -UsedBytes ([long]($limit * 0.70))).Level
Assert-Equal 'cap below 85%'        'Warning'  (Get-CapacityLevel -UsedBytes ([long]($limit * 0.849))).Level
Assert-Equal 'cap exactly 85%'      'Critical' (Get-CapacityLevel -UsedBytes ([long]($limit * 0.85))).Level
Assert-Equal 'cap empty'            'Ok'       (Get-CapacityLevel -UsedBytes 0).Level

$now = [datetime]::new(2030, 6, 30, 3, 0, 0, [DateTimeKind]::Utc)
Assert-Equal 'set name' 'ppbackup-20300630T030000Z' (Get-BackupSetName -UtcNow $now)

$names = @('ppbackup-20300101T020000Z', 'ppbackup-20300620T020000Z', 'ppbackup-20300629T020000Z', 'unrelated-folder')
$expired = @(Get-ExpiredBackupSetNames -SetNames $names -UtcNow $now -RetentionDays 14)
Assert-Equal 'expired count' 1 $expired.Count
Assert-Equal 'expired name' 'ppbackup-20300101T020000Z' $expired[0]

$oldOnly = @(Get-ExpiredBackupSetNames -SetNames @('ppbackup-20200101T020000Z') -UtcNow $now -RetentionDays 14)
Assert-Equal 'newest set always kept' 0 $oldOnly.Count
Assert-Equal 'empty list' 0 @(Get-ExpiredBackupSetNames -SetNames @() -UtcNow $now -RetentionDays 14).Count

Assert-Equal 'quote escape' "O''Brien" (ConvertTo-SqlLiteral "O'Brien")
try { Assert-SafeSqlIdentifier 'x]; DROP DATABASE y;--'; $failures.Add('unsafe identifier accepted') } catch { }
Assert-SafeSqlIdentifier 'PenguinPlank_Prod'

Assert-Equal 'auth default is Windows' '-E' ((Get-SqlcmdAuthArguments -SqlcmdUser '') -join ' ')
Assert-Equal 'auth null is Windows' '-E' ((Get-SqlcmdAuthArguments -SqlcmdUser $null) -join ' ')
Assert-Equal 'auth SQL login trusts cert' '-C' ((Get-SqlcmdAuthArguments -SqlcmdUser 'sa') -join ' ')

$copySource = Join-Path ([System.IO.Path]::GetTempPath()) ('pp-ops-copy-' + [guid]::NewGuid().ToString('N'))
$copyTarget = $copySource + '-out'
try {
    New-Item -ItemType Directory -Path (Join-Path $copySource 'sub') -Force | Out-Null
    Set-Content -LiteralPath (Join-Path (Join-Path $copySource 'sub') 'a.txt') -Value 'x'
    Copy-DirectoryTree -Source $copySource -Destination $copyTarget
    Assert-Equal 'copy keeps subfolders' 1 @(Get-ChildItem -LiteralPath $copyTarget -Recurse -File).Count
}
finally {
    Remove-Item -LiteralPath $copySource, $copyTarget -Recurse -Force -ErrorAction SilentlyContinue
}

if ($failures.Count -gt 0) { $failures | ForEach-Object { Write-Error $_ -ErrorAction Continue }; exit 1 }
Write-Output 'Ops module self-test passed.'
exit 0
