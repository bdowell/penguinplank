DELETE FROM FaireOrderLines WHERE FaireOrderId IN (SELECT Id FROM FaireOrders WHERE OrderNumber IN ('99002', 'WP-99002'));
DELETE FROM FaireOrders WHERE OrderNumber IN ('99002', 'WP-99002');

INSERT INTO FaireOrders (Id, Source, OrderNumber, OrderDate, ShipDate, RetailerName, ShippedAtUtc, ShopifyOrderReference, RetailerNameSetManually, CreatedAtUtc, UpdatedAtUtc)
VALUES ('00067e58-ced7-4aae-8bf4-d5aeb37e5bb0', 'Willaphant', 'WP-99002', '2026-12-01', '2026-12-15', 'Test Retailer 2', NULL, NULL, 0, GETUTCDATE(), GETUTCDATE());

SELECT 'Seeded' AS Status, Id, OrderNumber FROM FaireOrders WHERE OrderNumber IN ('99002', 'WP-99002');
