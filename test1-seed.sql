DELETE FROM FaireOrderLines WHERE FaireOrderId IN (SELECT Id FROM FaireOrders WHERE OrderNumber IN ('99001', 'WP-99001'));
DELETE FROM FaireOrders WHERE OrderNumber IN ('99001', 'WP-99001');

INSERT INTO FaireOrders (Id, Source, OrderNumber, OrderDate, ShipDate, RetailerName, ShippedAtUtc, ShopifyOrderReference, RetailerNameSetManually, CreatedAtUtc, UpdatedAtUtc)
VALUES ('bc59a393-535a-4339-b2ac-26a0b7e4544d', 'Willaphant', '99001', '2026-12-01', '2026-12-15', 'Test Retailer 1', NULL, NULL, 0, GETUTCDATE(), GETUTCDATE());

SELECT 'Seeded' AS Status, Id, OrderNumber FROM FaireOrders WHERE OrderNumber IN ('99001', 'WP-99001');
