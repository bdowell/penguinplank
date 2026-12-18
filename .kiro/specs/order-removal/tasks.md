# Implementation Plan: Order Removal and Exclusion

## Overview

This implementation adds Owner-only order removal and exclusion capabilities to Penguin Plank. The work is organized by architectural layer, starting with foundational database and domain changes, then building up through application services, API endpoints, and finally UI components. Each task builds on previous work to maintain a fully integrated system at every checkpoint.

## Tasks

- [x] 1. Database schema and migration
  - Create `ExcludedOrders` table with audit columns (FaireOrderId, ExcludedAtUtc, ExcludedByUserId, Reason)
  - Add unique constraint on FaireOrderId
  - Add foreign key constraints to FaireOrders and AspNetUsers with RESTRICT behavior
  - Add indexes for performance (unique on FaireOrderId, standard on ExcludedByUserId)
  - Generate EF Core migration with `Add-Migration AddExcludedOrdersTable`
  - Apply migration to local development database
  - Verify schema in SQL Server
  - _Requirements: 3.1, 3.3, 4.3_

- [x] 2. Domain entities and EF Core configuration
  - [x] 2.1 Create ExcludedOrder entity
    - Create `ExcludedOrder.cs` in `PenguinPlank.Domain.Wholesale`
    - Inherit from `VersionedEntity` for concurrency control
    - Define properties: FaireOrderId, ExcludedAtUtc, ExcludedByUserId, Reason
    - _Requirements: 3.1_
  
  - [x] 2.2 Create EF Core configuration
    - Create `ExcludedOrderConfiguration.cs` in `PenguinPlank.Infrastructure.Wholesale`
    - Implement `IEntityTypeConfiguration<ExcludedOrder>`
    - Configure table name, primary key, property constraints
    - Configure unique index on FaireOrderId
    - Configure foreign keys with Restrict delete behavior
    - _Requirements: 3.1, 4.3_
  
  - [x] 2.3 Register ExcludedOrder DbSet
    - Add `DbSet<ExcludedOrder> ExcludedOrders` to `PenguinPlankDbContext`
    - Verify EF Core discovers the configuration
    - _Requirements: 3.1_

- [x] 3. Application layer interfaces and view models
  - [x] 3.1 Create OrderRemovalInfo view model
    - Create `OrderRemovalInfo` and `VariantImpact` records in `PenguinPlank.Application.Wholesale`
    - Define properties: CanRemove, HasWorkshopHistory, HasFulfillmentHistory, IsExcluded, AffectedUnits, AffectedVariants, Marketplace, OrderNumber
    - _Requirements: 2.3, 2.4, 5.3_
  
  - [x] 3.2 Extend IFaireOrderCatalog interface
    - Add `GetRemovalInfoAsync` method signature
    - Add `RemoveOrderAsync` method signature with excludeAfterRemoval parameter
    - Add `ExcludeOrderAsync` method signature with reason parameter
    - Add `RestoreOrderAsync` method signature
    - _Requirements: 2.1, 2.5, 2.6, 2.7, 3.3_
  
  - [x] 3.3 Add IsExcluded to FaireOrderResponse
    - Extend `FaireOrderResponse` record with `bool IsExcluded = false` property
    - This simplifies filtering excluded orders in UI queries
    - _Requirements: 2.6, 3.2_

- [x] 4. Infrastructure repository implementation
  - [x] 4.1 Implement GetRemovalInfoAsync
    - Query order with lines by orderId
    - Check ProductionPlans for FaireOrderId
    - Check ProductionBatches for FaireOrderId
    - Check ShippedAtUtc and ShopifyOrderReference on order
    - Check ExcludedOrders for FaireOrderId
    - Calculate total units from order lines
    - Build VariantImpact list by joining lines with ProductVariants
    - Return OrderRemovalInfo with all eligibility flags and impact data
    - _Requirements: 2.2, 2.3, 2.4, 5.3_
  
  - [x] 4.2 Implement RemoveOrderAsync
    - Begin database transaction
    - Load order by orderId
    - Verify ETag matches for concurrency control
    - Re-check removal eligibility (double-check for race conditions)
    - If ineligible, return validation error
    - If excludeAfterRemoval is true, create and add ExcludedOrder record
    - Remove FaireOrderLines by FaireOrderId
    - Remove FaireOrder
    - Save changes
    - Commit transaction
    - Log structured removal event
    - On exception, rollback transaction and return failure
    - _Requirements: 2.1, 2.2, 2.5, 4.1, 4.2, 4.3_
  
  - [x] 4.3 Implement ExcludeOrderAsync
    - Load order by orderId
    - Verify ETag matches
    - Check if order is already excluded
    - If already excluded, return validation error
    - Create ExcludedOrder with FaireOrderId, current UTC time, actor userId, and optional reason
    - Add to context and save
    - Log structured exclusion event
    - _Requirements: 2.6, 4.2_
  
  - [x] 4.4 Implement RestoreOrderAsync
    - Load order by orderId
    - Verify ETag matches
    - Find ExcludedOrder by FaireOrderId
    - If not found, return validation error
    - Remove ExcludedOrder from context
    - Save changes
    - Log structured restoration event
    - _Requirements: 2.7, 4.2_
  
  - [x] 4.5 Update ListAsync to include IsExcluded
    - Modify the query to check ExcludedOrders table
    - Set IsExcluded = true for orders with matching exclusion
    - Return updated FaireOrderResponse records
    - _Requirements: 2.6, 3.2_

- [x] 5. Checkpoint - Verify repository layer
  - Ensure all tests pass, ask the user if questions arise.

- [ ] 6. API endpoints with authorization
  - [~] 6.1 Add GET /api/v1/orders/{orderId}/removal-info
    - Create endpoint in `FaireOrderEndpoints`
    - Require OwnerOnly authorization
    - Call `GetRemovalInfoAsync` from catalog
    - Map OrderRemovalInfo to response DTO
    - Return 200 OK with removal info, or 404 if order not found
    - _Requirements: 2.3, 3.3, 4.1_
  
  - [~] 6.2 Add DELETE /api/v1/orders/{orderId}
    - Create endpoint in `FaireOrderEndpoints`
    - Require OwnerOnly authorization
    - Require If-Match header (ETag)
    - Accept query parameter `exclude` (boolean)
    - Validate antiforgery token
    - Call `RemoveOrderAsync` with excludeAfterRemoval flag
    - Return 204 No Content on success
    - Return appropriate error codes (400, 404, 412, 500)
    - _Requirements: 2.1, 2.5, 3.3, 4.1_
  
  - [x] 6.3 Add POST /api/v1/orders/{orderId}/exclude
    - Create endpoint in `FaireOrderEndpoints`
    - Require OwnerOnly authorization
    - Require If-Match header (ETag)
    - Accept request body with optional reason
    - Validate antiforgery token
    - Call `ExcludeOrderAsync`
    - Return 204 No Content on success
    - Return appropriate error codes (400, 404, 412)
    - _Requirements: 2.4, 2.6, 3.3, 4.1_
  
  - [x] 6.4 Add POST /api/v1/orders/{orderId}/restore
    - Create endpoint in `FaireOrderEndpoints`
    - Require OwnerOnly authorization
    - Require If-Match header (ETag)
    - Validate antiforgery token
    - Call `RestoreOrderAsync`
    - Return 204 No Content on success
    - Return appropriate error codes (400, 404, 412)
    - _Requirements: 2.7, 3.3, 4.1_

- [ ] 7. Contract types for API
  - [~] 7.1 Create OrderRemovalInfoResponse contract
    - Create in `PenguinPlank.Contracts.Wholesale`
    - Mirror OrderRemovalInfo structure
    - Used by GET /removal-info endpoint
    - _Requirements: 2.3, 5.3_
  
  - [x] 7.2 Create ExcludeOrderRequest contract
    - Create in `PenguinPlank.Contracts.Wholesale`
    - Single property: `string? Reason`
    - Used by POST /exclude endpoint
    - _Requirements: 2.6_

- [ ] 8. Web layer API client
  - [~] 8.1 Extend IFaireOrderApiClient interface
    - Add `GetRemovalInfoAsync` method
    - Add `RemoveOrderAsync` method with exclude parameter
    - Add `ExcludeOrderAsync` method with reason
    - Add `RestoreOrderAsync` method
    - _Requirements: 3.3_
  
  - [~] 8.2 Implement API client methods
    - Implement in `FaireOrderApiClient`
    - Use ApiRequestSender for HTTP calls
    - Include If-Match headers for mutations
    - Include antiforgery tokens
    - Return ApiResult-wrapped responses
    - _Requirements: 3.3_

- [ ] 9. Update planning demand queries
  - [~] 9.1 Update UnifiedOrders.FromImported
    - Filter out orders where `IsExcluded == true`
    - Maintain existing filtering logic (ShippedAtUtc is null)
    - Update method signature if needed to accept exclusion data
    - _Requirements: 1.3.2, 3.2_
  
  - [~] 9.2 Update ListOpenDeadlinesAsync
    - Add exclusion filter to the query
    - Ensure excluded orders don't appear in deadline calculations
    - _Requirements: 1.3.2, 3.2_

- [~] 10. Checkpoint - Verify API and planning layer
  - Ensure all tests pass, ask the user if questions arise.

- [ ] 11. UI components for Order Detail page
  - [~] 11.1 Create OrderRemovalDialog component
    - Display marketplace, order number, order date
    - Show planning impact (variant list with quantities, total units)
    - Show re-import warning
    - Three action buttons: "Remove and Exclude" (default), "Remove Only", "Cancel"
    - Call API client RemoveOrderAsync with appropriate exclude flag
    - Display success/error messages
    - Refresh order list on success
    - _Requirements: 2.3, 5.1, 5.2, 5.3_
  
  - [~] 11.2 Create OrderExclusionDialog component
    - Display marketplace, order number, workshop/fulfillment history summary
    - Show planning impact (variant list with quantities)
    - Optional reason text field (500 char max)
    - Show restoration note
    - Two action buttons: "Exclude from Planning", "Cancel"
    - Call API client ExcludeOrderAsync with reason
    - Display success/error messages
    - Refresh order view on success
    - _Requirements: 2.4, 5.1, 5.2, 5.3_
  
  - [~] 11.3 Create OrderRestorationDialog component
    - Display marketplace, order number
    - Confirm restoration to active planning
    - Two action buttons: "Restore to Planning", "Cancel"
    - Call API client RestoreOrderAsync
    - Display success message
    - Refresh order view on success
    - _Requirements: 2.7, 5.1, 5.2_
  
  - [~] 11.4 Add action buttons to Order Detail page
    - Conditionally render based on Actor role (Owner only)
    - Conditionally render based on order state:
      - If IsExcluded: show "Restore to Planning" button
      - Else if CanRemove (from removal info): show "Remove from Plank HQ" button
      - Else: show "Exclude from Planning" button
    - Fetch removal info on page load to determine button visibility
    - Wire buttons to open respective dialogs
    - _Requirements: 2.1, 3.4, 5.1_

- [ ] 12. UI components for All Orders list
  - [~] 12.1 Add "Excluded" badge to order items
    - Display badge next to order number for excluded orders
    - Style consistently with existing badges
    - Conditionally render based on IsExcluded property
    - _Requirements: 1.3.3, 5.1_
  
  - [~] 12.2 Add "Show excluded orders" filter checkbox
    - Add checkbox to filter controls section
    - Default to unchecked (hide excluded orders)
    - When checked, include excluded orders in the list
    - Update query logic in UnifiedOrders component
    - Persist filter state in component
    - _Requirements: 1.3.3, 3.5_

- [ ] 13. Sync service updates
  - [~] 13.1 Update FaireOrderSyncService deduplication
    - Before importing an order, check ExcludedOrders by order number and source
    - If excluded, log "Skipping excluded order" and continue to next
    - Skip all processing for excluded orders
    - _Requirements: 1.4.2, 3.4_
  
  - [~] 13.2 Update EtsyOrderSyncService deduplication
    - Apply same exclusion check as Faire sync
    - Use order number and OrderSource.Etsy for matching
    - _Requirements: 1.4.2, 3.4_
  
  - [~] 13.3 Update WillaphantOrderSync deduplication
    - Apply same exclusion check as Faire sync
    - Use order number and OrderSource.Willaphant for matching
    - _Requirements: 1.4.2, 3.4_

- [~] 14. Checkpoint - Verify sync services
  - Ensure all tests pass, ask the user if questions arise.

- [ ] 15. Testing with synthetic data
  - [ ]* 15.1 Create test fixture orders
    - Create order with no history (eligible for removal)
    - Create order with ShippedAtUtc set
    - Create order with ShopifyOrderReference
    - Create order with ProductionPlans
    - Create order with ProductionBatches
    - Create already-excluded order
    - _Requirements: 6.1, 6.2, 6.3, 6.4_
  
  - [ ]* 15.2 Unit tests for removal eligibility
    - Test order with no history is eligible
    - Test order with ShippedAtUtc is not eligible
    - Test order with Shopify link is not eligible
    - Test order with ProductionPlans is not eligible
    - Test order with ProductionBatches is not eligible
    - Test excluded order is not eligible
    - _Requirements: 2.2, 6.2_
  
  - [ ]* 15.3 Unit tests for planning impact calculation
    - Test units are summed correctly
    - Test variants are grouped correctly
    - Test unmatched lines are handled
    - _Requirements: 2.3, 5.3_
  
  - [ ]* 15.4 Integration tests for removal
    - Test remove eligible order succeeds
    - Test remove order with workshop history fails
    - Test remove order with fulfillment history fails
    - Test remove with exclusion adds ExcludedOrders record
    - Test transaction rollback on error
    - Test concurrent removal (ETag conflict)
    - _Requirements: 2.5, 4.3, 6.2_
  
  - [ ]* 15.5 Integration tests for exclusion and restoration
    - Test exclude order creates record
    - Test exclude already-excluded order fails
    - Test restore excluded order removes record
    - Test restore non-excluded order fails
    - _Requirements: 2.6, 2.7, 6.3, 6.4_
  
  - [ ]* 15.6 Integration tests for sync services
    - Test Faire sync skips excluded orders
    - Test Etsy sync skips excluded orders
    - Test Willaphant sync skips excluded orders
    - Test removed order (without exclusion) is re-imported
    - Test excluded order is not re-imported
    - _Requirements: 1.4.1, 1.4.2, 3.4_
  
  - [ ]* 15.7 Integration tests for planning demand
    - Test UnifiedOrders filters excluded orders by default
    - Test "Show excluded orders" checkbox toggles visibility
    - Test order deadlines exclude excluded orders
    - _Requirements: 1.3.2, 1.3.3, 3.2_
  
  - [ ]* 15.8 UI component tests with bUnit
    - Test Owner sees removal button for eligible orders
    - Test Owner sees exclusion button for ineligible orders
    - Test Owner sees restoration button for excluded orders
    - Test non-Owner doesn't see any action buttons
    - Test removal dialog displays correct data
    - Test exclusion dialog displays correct data
    - Test success messages appear after actions
    - Test error messages appear on failure
    - Test "Excluded" badge renders
    - Test filter checkbox works
    - _Requirements: 4.1, 5.1, 5.2_
  
  - [ ]* 15.9 End-to-end browser tests with Playwright
    - Test Owner removes eligible order successfully
    - Test Owner excludes order with history
    - Test Owner restores excluded order
    - Test excluded order disappears from Order Planning view
    - Test restored order reappears in Order Planning view
    - Test Faire sync re-imports removed order
    - Test Faire sync skips excluded order
    - _Requirements: 6.1, 6.2, 6.3, 6.4, 6.5_

- [~] 16. Checkpoint - Verify all tests pass
  - Ensure all tests pass, ask the user if questions arise.

- [~] 17. Development cleanup script (separate task)
  - Create PowerShell script `Remove-TestOrders.ps1` in `scripts/` directory
  - Accept array of order GUIDs as parameter
  - Accept connection string parameter (default from appsettings.Development.json)
  - Default to dry-run mode (-WhatIf)
  - Query order details and dependent records (lines, production plans, batches, Shopify links)
  - Display summary table showing what would be deleted
  - Flag orders with dependent history with warnings
  - Require explicit -Confirm for live deletion
  - Execute deletion in SQL transaction with rollback on error
  - Verify deletion succeeded by querying for deleted records
  - Log all actions to console and optional log file
  - _Requirements: 1.1.1, 1.1.2, 1.1.3, 1.1.4, 1.1.5, 6.1_

## Notes

- Tasks marked with `*` are optional test tasks that can be skipped for faster MVP delivery
- Each task references specific requirements for traceability
- Checkpoints ensure incremental validation and allow pausing for review
- The development cleanup script (task 17) is independent and can be implemented in parallel or later
- Authorization enforcement happens at both API and UI layers for defense in depth
- ETag concurrency control prevents lost updates on all mutations
- Database transactions ensure atomicity for removal operations
- Structured logging provides audit trail for all actions
- Sync service updates are critical to prevent re-importing excluded orders

## Task Dependency Graph

```json
{
  "waves": [
    { "id": 0, "tasks": ["1"] },
    { "id": 1, "tasks": ["2.1", "2.2"] },
    { "id": 2, "tasks": ["2.3", "3.1", "3.2"] },
    { "id": 3, "tasks": ["3.3", "4.1"] },
    { "id": 4, "tasks": ["4.2", "4.3", "4.4", "4.5"] },
    { "id": 5, "tasks": ["5"] },
    { "id": 6, "tasks": ["6.1", "6.2", "6.3", "6.4", "7.1", "7.2"] },
    { "id": 7, "tasks": ["8.1"] },
    { "id": 8, "tasks": ["8.2", "9.1", "9.2"] },
    { "id": 9, "tasks": ["10"] },
    { "id": 10, "tasks": ["11.1", "11.2", "11.3"] },
    { "id": 11, "tasks": ["11.4", "12.1", "12.2"] },
    { "id": 12, "tasks": ["13.1", "13.2", "13.3"] },
    { "id": 13, "tasks": ["14"] },
    { "id": 14, "tasks": ["15.1"] },
    { "id": 15, "tasks": ["15.2", "15.3"] },
    { "id": 16, "tasks": ["15.4", "15.5"] },
    { "id": 17, "tasks": ["15.6", "15.7"] },
    { "id": 18, "tasks": ["15.8", "15.9"] },
    { "id": 19, "tasks": ["16"] },
    { "id": 20, "tasks": ["17"] }
  ]
}
```
