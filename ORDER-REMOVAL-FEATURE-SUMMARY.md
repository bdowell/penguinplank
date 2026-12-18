# Order Removal & Exclusion Feature - Summary

**Branch**: feature/order-removal-and-exclusion  
**Status**: Requirements complete, ready for design  
**Date**: 2026-12-18

---

## Overview

Add Owner-only order removal with two modes:
1. **Clean Removal**: Delete order completely (for test data, accidental imports)
2. **Exclusion**: Hide from planning but preserve history (for fulfilled orders)

---

## Key Capabilities

### 1. Development Cleanup ✅ COMPLETE
- **Script**: `scripts/Remove-TestData.ps1`
- **Features**: Dry-run mode, inspection, transaction-safe deletion
- **Status**: Tested and working (found no test data remaining in PenguinPlank_Dev)

### 2. Owner Order Removal (TO BUILD)
- **UI**: "Remove from Plank HQ" button on Order detail page
- **Eligibility**: Only orders with NO workshop/fulfillment history
- **Confirmation**: Shows marketplace, order #, planning impact
- **Options**: "Remove and Exclude" or "Remove Only"
- **Effect**: Removes order + lines, updates planning demand

### 3. Order Exclusion (TO BUILD)
- **UI**: "Exclude from Planning" button (for orders with history)
- **Database**: New `ExcludedOrders` table with audit trail
- **Effect**: Order stays in database but excluded from demand calculations
- **Restoration**: Owner can restore excluded orders later

### 4. Sync Behavior
- **Removed orders**: Will be re-imported on next sync (unless excluded)
- **Excluded orders**: Sync skips re-import (exclusion persists)
- **"Remove and Exclude"**: Removes order AND adds to exclusion list

---

## Technical Design

### Database Changes
**New table**: `ExcludedOrders`
```sql
- OrderId (FK → FaireOrders.Id)
- ExcludedAtUtc
- ExcludedByUserId  
- Reason (optional)
- CreatedAtUtc, UpdatedAtUtc, RowVersion
```

### API Endpoints (Owner-only)
- `DELETE /orders/{orderId}` - Remove order
- `POST /orders/{orderId}/exclude` - Exclude from planning
- `POST /orders/{orderId}/restore` - Restore excluded order
- `GET /orders/{orderId}/removal-info` - Get eligibility + impact

### UI Changes
**Order Detail** (Order Processing view):
- Add removal/exclusion buttons (Owner-only)
- Confirmation dialogs with planning impact
- Success/error messages

**All Orders**:
- "Excluded" badge for excluded orders
- Filter: "Show excluded orders" checkbox

### Planning Demand Updates
All demand queries add filter:
```sql
WHERE FO.ShippedAtUtc IS NULL 
  AND NOT EXISTS (SELECT 1 FROM ExcludedOrders WHERE OrderId = FO.Id)
```

---

## Implementation Plan

### Phase 1: Database + API (4-5 hours)
1. Create `ExcludedOrders` table + migration
2. Add removal eligibility check logic
3. Implement DELETE endpoint with history validation
4. Implement POST exclude/restore endpoints
5. Update sync services to check ExcludedOrders
6. Add authorization (Owner-only)

### Phase 2: UI + UX (3-4 hours)
1. Add removal button to Order detail page
2. Build confirmation dialog with planning impact
3. Add "Excluded" badge to All Orders
4. Add "Show excluded" filter
5. Add success/error toast messages

### Phase 3: Demand Calculation Updates (1-2 hours)
1. Update Order Planning demand queries
2. Update production planning queries
3. Update fulfillment planning queries
4. Add NOT EXISTS (ExcludedOrders) filter

### Phase 4: Testing + Verification (2-3 hours)
1. Test removal of clean order (success)
2. Test removal of order with history (blocked → exclusion)
3. Test exclusion updates demand
4. Test restoration updates demand
5. Test sync skips excluded orders
6. Test "Remove and Exclude" prevents re-import

---

## Testing Strategy

### Synthetic Test Data
1. Create order with NO history → Test removal
2. Create order with workshop history → Test exclusion
3. Create excluded order → Test restoration
4. Seed order + exclude → Test sync skip

### Verification Queries
```sql
-- Check excluded orders
SELECT * FROM ExcludedOrders;

-- Verify demand excludes order
SELECT SUM(Quantity) FROM FaireOrderLines 
WHERE FaireOrderId IN (
    SELECT Id FROM FaireOrders WHERE ShippedAtUtc IS NULL
)
AND FaireOrderId NOT IN (SELECT OrderId FROM ExcludedOrders);

-- Check All Orders shows exclusion
SELECT OrderNumber, 
       CASE WHEN EXISTS (SELECT 1 FROM ExcludedOrders WHERE OrderId = FO.Id) 
            THEN 'Excluded' ELSE 'Active' END AS Status
FROM FaireOrders FO WHERE Source = 2;
```

---

## Safety & Security

### Authorization
- All operations require Owner role
- API enforces authorization
- UI hides buttons for non-Owner

### Data Protection
- Removal blocked if dependent history exists
- Exclusion is non-destructive
- Transactions ensure atomic operations
- Audit trail in ExcludedOrders table

### User Guidance
- Clear confirmations with planning impact
- Explanation of sync behavior
- Warnings about re-import for removed orders

---

## Open Questions

1. **Bulk operations**: Should we support bulk removal/exclusion? → NO (keep it one-at-a-time for safety)

2. **Exclusion reason**: Required or optional? → OPTIONAL (but recommended)

3. **Removal vs Exclusion defaults**: Which should be default in confirmation dialog? → "Remove and Exclude" (safer - prevents re-import)

4. **Excluded order visibility**: Show in All Orders by default or hide? → SHOW with "Excluded" badge (transparency)

5. **Restore notifications**: Should restoring an excluded order show a success message? → YES (consistency)

---

## Next Steps

**Before proceeding with implementation**:
1. Review requirements spec: `.kiro/specs/order-removal/requirements.md`
2. Confirm design approach (ExcludedOrders table vs IsExcluded column)
3. Approve API endpoint names and structure
4. Confirm UI placement (Order detail page)

**To start implementation**:
1. Create design.md from requirements
2. Create tasks.md with implementation breakdown
3. Begin Phase 1 (Database + API)
4. Test each phase before proceeding

**Estimated Total Time**: 10-14 hours for complete feature

---

## Files Created

**Branch**: feature/order-removal-and-exclusion  
**Spec**: `.kiro/specs/order-removal/requirements.md`  
**Cleanup Script**: `scripts/Remove-TestData.ps1` ✅ Working  
**Summary**: `ORDER-REMOVAL-FEATURE-SUMMARY.md` (this file)

**Ready for**: Design phase → Implementation → Testing → PR

---

## Relationship to PR #81

This feature complements the Willaphant sync work:
- Provides cleanup for test data created during PR #81 verification
- Handles accidental imports from future syncs
- Gives Owner control over planning demand accuracy
- Prevents re-import of unwanted orders via exclusion list

**Separate PR recommended** to keep concerns separated and ease review.

