# Order Removal and Exclusion - Requirements

**Feature**: Owner-only order removal with safe deletion and planning exclusion  
**Date**: 2026-12-18  
**Context**: Allow cleanup of test data and accidental imports while preserving orders with fulfillment history

---

## 1. Business Requirements

### 1.1 Test Data Cleanup
As the Owner, I need to remove synthetic test orders (like PR #81 verification fixtures) from development without affecting real orders or related data.

**Acceptance Criteria**:
- 1.1.1 Development cleanup script can inspect test order IDs before deletion
- 1.1.2 Script shows exact records (orders, lines, review items) that will be deleted
- 1.1.3 Script flags orders with dependent history (Shopify links, shipments)
- 1.1.4 Script defaults to dry-run mode and requires explicit confirmation
- 1.1.5 Deletion happens in a transaction and verifies success

### 1.2 Accidental Import Removal  
As the Owner, I need to remove orders that were imported by mistake (wrong email, test sync, duplicate that wasn't caught) if they have no fulfillment history.

**Acceptance Criteria**:
- 1.2.1 Order detail page shows "Remove from Plank HQ" action for Owner
- 1.2.2 Removal is blocked if order has workshop history (ProductionPlans, ProductionBatches)
- 1.2.3 Removal is blocked if order has fulfillment history (ShippedAtUtc set, Shopify link exists)
- 1.2.4 Confirmation dialog shows marketplace, order number, and planning impact
- 1.2.5 Successful removal updates All Orders list and Order Processing planning demand

### 1.3 Planning Exclusion for Historical Orders
As the Owner, I need to exclude orders from planning (production and fulfillment) while preserving their workshop and fulfillment history for record-keeping.

**Acceptance Criteria**:
- 1.3.1 Orders with workshop or fulfillment history offer "Exclude from Planning" instead of removal
- 1.3.2 Excluded orders don't appear in Order Planning demand calculations
- 1.3.3 Excluded orders remain visible in All Orders with "Excluded" indicator
- 1.3.4 Exclusion persists across marketplace syncs (won't be re-imported)
- 1.3.5 Owner can restore excluded orders to active planning

### 1.4 Marketplace Sync Behavior
As the Owner, I need to understand what happens after removing or excluding an order if the same order appears in a future marketplace sync.

**Acceptance Criteria**:
- 1.4.1 Removed orders (clean deletion): Will be re-imported on next sync
- 1.4.2 Excluded orders: Sync recognizes exclusion and skips re-import
- 1.4.3 Documentation clearly explains sync behavior for both cases
- 1.4.4 Owner can choose "Remove and exclude" to prevent re-import

---

## 2. Functional Requirements

### 2.1 Order Removal Action
- Order detail page (Order Processing view) shows removal action
- Action is Owner-only (not visible to non-Owner users)
- Action appears for all marketplace orders (Faire, Etsy, Willaphant)

### 2.2 Removal Eligibility Check
Before showing removal option, system checks:
- Order has NOT been shipped (ShippedAtUtc IS NULL)
- Order has NO Shopify link (ShopifyOrderReference IS NULL)
- Order has NO workshop history (no ProductionPlans or ProductionBatches referencing this order)

If order fails checks → Show "Exclude from Planning" instead

### 2.3 Removal Confirmation Dialog
Shows:
- Marketplace source (Faire, Etsy, Willaphant)
- Order number
- Order date
- Planning impact: "X units of Y variants will be removed from demand"
- Warning: "This order will be re-imported if it appears in future syncs"
- Actions: "Remove and Exclude" (default), "Remove Only", "Cancel"

### 2.4 Exclusion Confirmation Dialog  
Shows:
- Marketplace source
- Order number
- Workshop history summary (if any)
- Fulfillment status
- Impact: "X units of Y variants will be excluded from planning"
- Note: "Order history will be preserved. You can restore this order later."
- Actions: "Exclude", "Cancel"

### 2.5 Removal Execution
- Delete FaireOrderLines (cascade)
- Delete FaireOrder
- Remove from review queue (if present)
- Optionally: Add to exclusion list
- Transaction-safe
- Update planning demand immediately

### 2.6 Exclusion Execution
- Add order to exclusion list (new table: ExcludedOrders)
- Mark order as excluded (or use exclusion list lookup)
- Keep order and lines intact
- Update planning demand calculations to skip excluded orders

### 2.7 Restore Excluded Order
- Remove from exclusion list
- Order becomes active in planning again
- Demand calculations include it immediately

---

## 3. Technical Requirements

### 3.1 Database Schema
**New table**: `ExcludedOrders`
- OrderId (FK to FaireOrders.Id)
- ExcludedAtUtc
- ExcludedByUserId
- Reason (optional text)
- CreatedAtUtc, UpdatedAtUtc, RowVersion

**Alternative**: Add `IsExcluded` bit column to FaireOrders
- Pro: Simpler queries
- Con: Loses audit trail of who/when/why

Decision: Use separate `ExcludedOrders` table for audit trail

### 3.2 Planning Demand Calculation Changes
Update all queries that calculate planning demand to exclude ExcludedOrders:
- Order Planning page demand totals
- Production planning queries  
- Fulfillment planning queries

Filter: `WHERE FO.ShippedAtUtc IS NULL AND NOT EXISTS (SELECT 1 FROM ExcludedOrders WHERE OrderId = FO.Id)`

### 3.3 API Endpoints (Owner-only)
- `DELETE /orders/{orderId}` - Remove order (checks eligibility)
- `POST /orders/{orderId}/exclude` - Exclude from planning
- `POST /orders/{orderId}/restore` - Restore excluded order
- `GET /orders/{orderId}/removal-info` - Get removal eligibility and impact

### 3.4 Sync Deduplication Changes
Willaphant/Faire/Etsy sync services must check ExcludedOrders:
- If incoming order matches excluded order → Skip import, log "Order excluded"
- If incoming order is new → Import normally

### 3.5 UI Changes
**Order Detail Page** (Order Processing view):
- Add "Remove from Plank HQ" button (Owner-only)
- Add "Exclude from Planning" button (Owner-only, if has history)
- Add "Restore to Planning" button (Owner-only, if excluded)

**All Orders Page**:
- Show "Excluded" badge for excluded orders
- Filter: "Show excluded orders" checkbox

---

## 4. Security Requirements

### 4.1 Authorization
- All removal/exclusion actions require Owner role
- API endpoints enforce Owner-only access
- UI hides actions for non-Owner users

### 4.2 Audit Trail
- Log all removals: who, when, which order, reason
- Log all exclusions: who, when, which order
- Log all restorations: who, when, which order

### 4.3 Data Integrity
- Removal blocked if dependent history exists
- Exclusion preserves all data
- Transactions ensure atomic operations

---

## 5. User Experience Requirements

### 5.1 Confirmation Messages
- Removal: "Order [number] removed from Plank HQ. It will be re-imported if it appears in future syncs."
- Exclusion: "Order [number] excluded from planning. Workshop and fulfillment history preserved."
- Restoration: "Order [number] restored to active planning."

### 5.2 Error Messages
- Removal blocked: "Cannot remove order [number]. It has workshop or fulfillment history. Use 'Exclude from Planning' instead."
- Not found: "Order not found or already removed."
- Permission denied: "Only the Owner can remove or exclude orders."

### 5.3 Planning Impact Display
Show before confirmation:
- "3 units of Walnut Cutting Board (PP-BOARD-01)"
- "2 units of Cherry Serving Spoon (PP-SPOON-02)"
- "Total: 5 units across 2 variants"

---

## 6. Testing Requirements

### 6.1 Development Cleanup Script
- Test dry-run mode (no changes)
- Test with synthetic order IDs
- Test warning for orders with history
- Test transaction rollback on error
- Test verification after deletion

### 6.2 Order Removal
- Test removal of order with no history (success)
- Test removal of shipped order (blocked)
- Test removal of order with Shopify link (blocked)
- Test removal of order with workshop history (blocked)
- Test planning demand update after removal
- Test "Remove and Exclude" vs "Remove Only"

### 6.3 Order Exclusion
- Test exclusion of order with history (success)
- Test planning demand calculation excludes order
- Test All Orders shows "Excluded" badge
- Test exclusion persists across app restart
- Test sync skips excluded order

### 6.4 Order Restoration
- Test restore updates planning demand
- Test restore removes "Excluded" badge
- Test restored order appears in Order Planning

### 6.5 Sync Behavior
- Test removed order is re-imported on next sync
- Test excluded order is skipped on next sync
- Test "Remove and Exclude" prevents re-import

---

## 7. Documentation Requirements

### 7.1 Development Cleanup
- Script usage guide with examples
- Dry-run vs live mode explanation
- Safety checks and warnings

### 7.2 Order Removal
- When to use removal vs exclusion
- Sync behavior after removal
- Impact on planning demand

### 7.3 Order Exclusion
- Use cases for exclusion
- How exclusion affects planning
- Restoring excluded orders

---

## 8. Constraints and Assumptions

### 8.1 Constraints
- Removal only allowed for orders with no dependent history
- Exclusion is non-destructive (preserves all data)
- All actions require Owner role
- Removal/exclusion operations are logged for audit

### 8.2 Assumptions
- Test data cleanup is a one-time development activity
- Accidental imports are rare and caught quickly
- Orders with fulfillment history should never be fully deleted
- Planning demand calculations are performant with exclusion filter

### 8.3 Out of Scope
- Bulk removal/exclusion (one order at a time)
- Scheduled automatic cleanup
- Order archival (separate from exclusion)
- Cascading deletion to production batches (not allowed)

---

## 9. Success Criteria

This feature is successful if:
1. Owner can safely remove test orders from development without manual SQL
2. Accidental imports can be removed without affecting planning or history
3. Orders with history can be excluded from planning while preserving records
4. Sync behavior is clear and predictable for removed/excluded orders
5. Planning demand calculations reflect current active orders accurately
6. All operations have clear confirmations and audit trails

---

## 10. Priority and Timeline

**Priority**: Medium (developer quality-of-life improvement + safety feature)  
**Complexity**: Medium (new table, API endpoints, UI changes, demand calculation updates)  
**Estimated Effort**: 8-12 hours
- Database schema + migration: 1-2 hours
- API endpoints + authorization: 2-3 hours
- UI components + confirmations: 2-3 hours  
- Planning demand calculation updates: 1-2 hours
- Testing + verification: 2-3 hours

**Delivery**: Single PR with all functionality  
**Testing**: Synthetic test orders + manual verification
