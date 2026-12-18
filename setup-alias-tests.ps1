# Test 1: Legacy unprefixed order receives prefixed import
# Seed: 99001 (without WP-)
# Import: WP-99001 (parser returns this)

$testOrderId1 = [Guid]::NewGuid()
$now = [DateTimeOffset]::UtcNow

Write-Host "=========================================="
Write-Host "Test 1: Legacy Order (99001) + Prefixed Import (WP-99001)"
Write-Host "=========================================="

# Insert legacy format order
$insertLegacy = @"
DELETE FROM FaireOrderLines WHERE FaireOrderId IN (SELECT Id FROM FaireOrders WHERE OrderNumber IN ('99001', 'WP-99001'));
DELETE FROM FaireOrders WHERE OrderNumber IN ('99001', 'WP-99001');

INSERT INTO FaireOrders (Id, Source, OrderNumber, OrderDate, ShipDate, RetailerName, ShippedAtUtc, ShopifyOrderReference, RetailerNameSetManually, CreatedAtUtc, UpdatedAtUtc)
VALUES ('$testOrderId1', 'Willaphant', '99001', '2026-12-01', '2026-12-15', 'Test Retailer 1', NULL, NULL, 0, GETUTCDATE(), GETUTCDATE());

SELECT 'Seeded' AS Status, Id, OrderNumber FROM FaireOrders WHERE OrderNumber IN ('99001', 'WP-99001');
"@

$insertLegacy | Out-File "test1-seed.sql" -Encoding UTF8
Write-Host "Created test1-seed.sql - run this against development database"
Write-Host ""

# Test 2: Prefixed order receives unprefixed import
# Seed: WP-99002
# Import: 99002 (simulated - parser normally adds WP-)

$testOrderId2 = [Guid]::NewGuid()

Write-Host "=========================================="
Write-Host "Test 2: Prefixed Order (WP-99002) + Unprefixed Import (99002)"  
Write-Host "=========================================="

$insertPrefixed = @"
DELETE FROM FaireOrderLines WHERE FaireOrderId IN (SELECT Id FROM FaireOrders WHERE OrderNumber IN ('99002', 'WP-99002'));
DELETE FROM FaireOrders WHERE OrderNumber IN ('99002', 'WP-99002');

INSERT INTO FaireOrders (Id, Source, OrderNumber, OrderDate, ShipDate, RetailerName, ShippedAtUtc, ShopifyOrderReference, RetailerNameSetManually, CreatedAtUtc, UpdatedAtUtc)
VALUES ('$testOrderId2', 'Willaphant', 'WP-99002', '2026-12-01', '2026-12-15', 'Test Retailer 2', NULL, NULL, 0, GETUTCDATE(), GETUTCDATE());

SELECT 'Seeded' AS Status, Id, OrderNumber FROM FaireOrders WHERE OrderNumber IN ('99002', 'WP-99002');
"@

$insertPrefixed | Out-File "test2-seed.sql" -Encoding UTF8
Write-Host "Created test2-seed.sql - run this against development database"
Write-Host ""

Write-Host "Test Order IDs:"
Write-Host "  Test 1 (99001): $testOrderId1"
Write-Host "  Test 2 (WP-99002): $testOrderId2"
