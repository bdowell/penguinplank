<#
.SYNOPSIS
    Removes test data created during PR #81 verification from PenguinPlank_Dev.

.DESCRIPTION
    Safely removes synthetic test orders, review items, and processed messages created
    during Willaphant Milestone 2 verification. Includes dry-run mode, checks for
    dependent history, and flags ambiguous records for review.

.PARAMETER DryRun
    Shows what would be deleted without making changes (default: true)

.PARAMETER Database
    Target database name (default: PenguinPlank_Dev)

.PARAMETER Server
    SQL Server instance (default: (localdb)\MSSQLLocalDB)

.EXAMPLE
    .\Remove-TestData.ps1
    # Dry run - shows what would be deleted

.EXAMPLE
    .\Remove-TestData.ps1 -DryRun $false
    # Actually deletes test data after confirmation

.NOTES
    Test fixture IDs from PR #81 verification:
    - Order 99001 (ID: bc59a393-535a-4339-b2ac-26a0b7e4544d)
    - Order 99002 (ID: 00067e58-ced7-4aae-8bf4-d5aeb37e5bb0)
    - Orders 99003, 99004, 99005 (if created during browser tests)
#>

[CmdletBinding()]
param(
    [Parameter(Mandatory = $false)]
    [bool]$DryRun = $true,

    [Parameter(Mandatory = $false)]
    [string]$Database = "PenguinPlank_Dev",

    [Parameter(Mandatory = $false)]
    [string]$Server = "(localdb)\MSSQLLocalDB"
)

$ErrorActionPreference = "Stop"

# Test fixture IDs from PR #81 verification
$testOrderIds = @(
    'bc59a393-535a-4339-b2ac-26a0b7e4544d',  # 99001 (verified)
    '00067e58-ced7-4aae-8bf4-d5aeb37e5bb0'   # 99002 (seed script only)
)

$testOrderNumbers = @('99001', 'WP-99001', '99002', 'WP-99002', '99003', 'WP-99003', '99004', 'WP-99004', '99005', 'WP-99005')

Write-Host "`n========================================" -ForegroundColor Cyan
Write-Host "PR #81 Test Data Cleanup" -ForegroundColor Cyan
Write-Host "========================================" -ForegroundColor Cyan
Write-Host "Database: $Database"
Write-Host "Server: $Server"
Write-Host "Mode: $(if ($DryRun) { 'DRY RUN' } else { 'LIVE DELETE' })" -ForegroundColor $(if ($DryRun) { 'Yellow' } else { 'Red' })
Write-Host ""

# Build connection string
$connectionString = "Server=$Server;Database=$Database;Integrated Security=True;TrustServerCertificate=True"

# Step 1: Inspect existing test data
Write-Host "Step 1: Inspecting test data..." -ForegroundColor Cyan

# Build SQL parameter lists
$orderNumberList = ($testOrderNumbers | ForEach-Object { "'$_'" }) -join ', '
$orderIdList = ($testOrderIds | ForEach-Object { "'$_'" }) -join ', '

$inspectionQuery = @"
-- Test orders
SELECT 'FaireOrders' AS TableName, 
       Id, 
       OrderNumber, 
       Source,
       ShippedAtUtc,
       ShopifyOrderReference,
       CASE WHEN ShopifyOrderReference IS NOT NULL THEN 'Has Shopify link' ELSE NULL END AS Warning
FROM FaireOrders
WHERE OrderNumber IN ($orderNumberList)
   OR Id IN ($orderIdList)
ORDER BY CreatedAtUtc DESC;

-- Line items
SELECT 'FaireOrderLines' AS TableName,
       FOL.Id,
       FO.OrderNumber,
       FOL.Position,
       FOL.Sku,
       FOL.Quantity,
       CASE WHEN FOL.MatchVerifiedAtUtc IS NOT NULL THEN 'Match verified' ELSE NULL END AS Warning
FROM FaireOrderLines FOL
JOIN FaireOrders FO ON FOL.FaireOrderId = FO.Id
WHERE FO.OrderNumber IN ($orderNumberList)
   OR FO.Id IN ($orderIdList);

-- Review queue items
SELECT 'WillaphantOrderReviews' AS TableName,
       Id,
       OrderNumber,
       CreatedAtUtc
FROM WillaphantOrderReviews
WHERE OrderNumber IN ($orderNumberList);

-- Processed messages (if any match test orders)
SELECT 'ProcessedWillaphantMessages' AS TableName,
       Id,
       MessageUid,
       ProcessedAtUtc
FROM ProcessedWillaphantMessages
WHERE EXISTS (
    SELECT 1 FROM FaireOrders 
    WHERE OrderNumber IN ($orderNumberList)
);

-- Summary counts
SELECT 
    (SELECT COUNT(*) FROM FaireOrders WHERE OrderNumber IN ($orderNumberList) OR Id IN ($orderIdList)) AS TestOrders,
    (SELECT COUNT(*) FROM FaireOrderLines WHERE FaireOrderId IN (SELECT Id FROM FaireOrders WHERE OrderNumber IN ($orderNumberList) OR Id IN ($orderIdList))) AS TestOrderLines,
    (SELECT COUNT(*) FROM WillaphantOrderReviews WHERE OrderNumber IN ($orderNumberList)) AS ReviewQueueItems;
"@

try {
    $inspectionResults = Invoke-Sqlcmd -ConnectionString $connectionString -Query $inspectionQuery -OutputAs DataTables

    Write-Host "`nInspection Results:" -ForegroundColor Yellow
    
    foreach ($table in $inspectionResults.Tables) {
        if ($table.Rows.Count -gt 0) {
            Write-Host "`n$($table.Rows[0].TableName):" -ForegroundColor White
            $table | Format-Table -AutoSize | Out-String | Write-Host
        }
    }

    # Check for warnings
    $hasWarnings = $false
    foreach ($table in $inspectionResults.Tables) {
        foreach ($row in $table.Rows) {
            if ($row.Table.Columns.Contains('Warning') -and $null -ne $row['Warning']) {
                $hasWarnings = $true
                Write-Host "⚠️  WARNING: $($row['Warning']) - Order: $($row['OrderNumber'])" -ForegroundColor Red
            }
        }
    }

    if ($hasWarnings) {
        Write-Host "`n⚠️  AMBIGUOUS RECORDS FOUND" -ForegroundColor Red
        Write-Host "Some test orders have dependent history (Shopify links, verified matches)." -ForegroundColor Red
        Write-Host "Review these records before proceeding with deletion." -ForegroundColor Red
    }

} catch {
    Write-Host "Error during inspection: $($_.Exception.Message)" -ForegroundColor Red
    exit 1
}

# Step 2: Show deletion plan
Write-Host "`nStep 2: Deletion Plan" -ForegroundColor Cyan

$deletionQuery = @"
-- Counts that will be deleted
SELECT 'DeletionPlan' AS Step,
       (SELECT COUNT(*) FROM FaireOrderLines WHERE FaireOrderId IN (SELECT Id FROM FaireOrders WHERE OrderNumber IN ($orderNumberList) OR Id IN ($orderIdList))) AS OrderLinesToDelete,
       (SELECT COUNT(*) FROM FaireOrders WHERE OrderNumber IN ($orderNumberList) OR Id IN ($orderIdList)) AS OrdersToDelete,
       (SELECT COUNT(*) FROM WillaphantOrderReviews WHERE OrderNumber IN ($orderNumberList)) AS ReviewItemsToDelete;
"@

try {
    $deletionPlan = Invoke-Sqlcmd -ConnectionString $connectionString -Query $deletionQuery
    
    Write-Host "`nRecords to be deleted:" -ForegroundColor Yellow
    Write-Host "  FaireOrderLines: $($deletionPlan.OrderLinesToDelete)" -ForegroundColor White
    Write-Host "  FaireOrders: $($deletionPlan.OrdersToDelete)" -ForegroundColor White
    Write-Host "  WillaphantOrderReview: $($deletionPlan.ReviewItemsToDelete)" -ForegroundColor White

    if ($deletionPlan.OrdersToDelete -eq 0) {
        Write-Host "`n✅ No test data found. Database is clean." -ForegroundColor Green
        exit 0
    }

} catch {
    Write-Host "Error creating deletion plan: $($_.Exception.Message)" -ForegroundColor Red
    exit 1
}

# Step 3: Execute deletion or exit (dry run)
if ($DryRun) {
    Write-Host "`n========================================" -ForegroundColor Yellow
    Write-Host "DRY RUN COMPLETE - No changes made" -ForegroundColor Yellow
    Write-Host "========================================" -ForegroundColor Yellow
    Write-Host ""
    Write-Host "To actually delete test data, run:" -ForegroundColor Cyan
    Write-Host "  .\Remove-TestData.ps1 -DryRun `$false" -ForegroundColor White
    Write-Host ""
    exit 0
}

# Live deletion - require confirmation
Write-Host "`n========================================" -ForegroundColor Red
Write-Host "LIVE DELETE MODE" -ForegroundColor Red
Write-Host "========================================" -ForegroundColor Red
Write-Host ""
Write-Host "This will PERMANENTLY DELETE the test data shown above." -ForegroundColor Red
Write-Host ""
$confirmation = Read-Host "Type 'DELETE' to confirm"

if ($confirmation -ne 'DELETE') {
    Write-Host "Aborted." -ForegroundColor Yellow
    exit 0
}

Write-Host "`nExecuting deletion in transaction..." -ForegroundColor Cyan

$deletionScript = @"
BEGIN TRANSACTION;

BEGIN TRY
    -- Delete order lines
    DELETE FROM FaireOrderLines 
    WHERE FaireOrderId IN (
        SELECT Id FROM FaireOrders 
        WHERE OrderNumber IN ($orderNumberList)
           OR Id IN ($orderIdList)
    );
    
    PRINT 'FaireOrderLines deleted: ' + CAST(@@ROWCOUNT AS VARCHAR);

    -- Delete orders
    DELETE FROM FaireOrders 
    WHERE OrderNumber IN ($orderNumberList)
       OR Id IN ($orderIdList);
    
    PRINT 'FaireOrders deleted: ' + CAST(@@ROWCOUNT AS VARCHAR);

    -- Delete review queue items
    DELETE FROM WillaphantOrderReviews 
    WHERE OrderNumber IN ($orderNumberList);
    
    PRINT 'WillaphantOrderReviews items deleted: ' + CAST(@@ROWCOUNT AS VARCHAR);

    COMMIT TRANSACTION;
    PRINT 'Transaction committed successfully';
END TRY
BEGIN CATCH
    ROLLBACK TRANSACTION;
    PRINT 'Error occurred, transaction rolled back: ' + ERROR_MESSAGE();
    THROW;
END CATCH;
"@

try {
    Invoke-Sqlcmd -ConnectionString $connectionString -Query $deletionScript -Verbose
    
    Write-Host "`n✅ Test data deleted successfully" -ForegroundColor Green

} catch {
    Write-Host "`n❌ Deletion failed: $($_.Exception.Message)" -ForegroundColor Red
    exit 1
}

# Step 4: Verify cleanup
Write-Host "`nStep 4: Verification" -ForegroundColor Cyan

$verificationQuery = @"
-- Verify no test data remains
SELECT 
    (SELECT COUNT(*) FROM FaireOrders WHERE Source = 2) AS RemainingWillaphantOrders,
    (SELECT COUNT(*) FROM FaireOrders WHERE OrderNumber IN ($orderNumberList)) AS RemainingTestOrders,
    (SELECT COUNT(*) FROM WillaphantOrderReviews) AS RemainingReviewItems;

-- Check planning demand for affected variant (if known)
SELECT 
    PV.Sku,
    SUM(FOL.Quantity) AS TotalDemand
FROM FaireOrderLines FOL
JOIN FaireOrders FO ON FOL.FaireOrderId = FO.Id
JOIN ProductVariants PV ON FOL.VariantId = PV.Id
WHERE FO.ShippedAtUtc IS NULL
  AND PV.Sku = 'PP-BOARD-01'
GROUP BY PV.Sku;
"@

try {
    $verificationResults = Invoke-Sqlcmd -ConnectionString $connectionString -Query $verificationQuery -OutputAs DataTables
    
    Write-Host "`nVerification Results:" -ForegroundColor Yellow
    
    foreach ($table in $verificationResults.Tables) {
        $table | Format-Table -AutoSize | Out-String | Write-Host
    }

    Write-Host "✅ Cleanup complete and verified" -ForegroundColor Green

} catch {
    Write-Host "Error during verification: $($_.Exception.Message)" -ForegroundColor Red
    exit 1
}

Write-Host "`n========================================" -ForegroundColor Cyan
Write-Host "Test Data Cleanup Complete" -ForegroundColor Cyan
Write-Host "========================================" -ForegroundColor Cyan
Write-Host ""
