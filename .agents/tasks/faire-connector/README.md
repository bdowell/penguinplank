# Faire Connector Implementation - Task Summary

## Status: AWAITING PR #73 MERGE

**Current State:** Implementation paused, fixtures prepared, verification plan complete  
**Workflow ID:** wf_8624136579aa2bfe  
**Branch:** feature/faire-connector (based on origin/main commit 8672ef3)  
**Blocking Dependency:** PR #73 (feature/shopify-auto-sync) must merge first

---

## Task Overview

Implement automatic read-only order synchronization from Faire Brand API v2, integrating with the unified Orders screen and Order Planning. Syncs run every 30 minutes (configurable), preserve manually-set SKU mappings and Shopify links, handle API failures gracefully, and prevent duplicate orders.

---

## Critical Dependencies on PR #73

The Faire connector **cannot** be built against origin/main. It requires these files from PR #73:

1. **UnifiedOrders.cs** (NEW FILE)
   - Path: `src/PenguinPlank.Web/Fulfillment/UnifiedOrders.cs`
   - Purpose: Provides `FromImported()` method to convert Faire orders for unified display
   - Impact: Faire sync writes to FaireOrder entities → `FromImported()` → Orders screen

2. **OrdersPage.razor** (REWRITTEN)
   - Path: `src/PenguinPlank.Web/Pages/Costing/OrdersPage.razor`
   - Purpose: Unified Orders screen showing Shopify + Faire + Etsy orders
   - Impact: Faire orders appear automatically via `UnifiedOrders.FromImported(await FaireOrderClient.ListAsync())`

3. **Set-FaireApiKey.ps1** (NEW FILE)
   - Path: `deploy/Set-FaireApiKey.ps1`
   - Purpose: Secure credential setup (stdin JSON, no process arguments)
   - Impact: Required for Faire API key configuration

**Merge Order:**
1. PR #73 (feature/shopify-auto-sync) → main ← **MERGE FIRST**
2. Rebase feature/faire-connector onto new main
3. PR #74 (feature/faire-connector) → main ← **MERGE SECOND**

**Branch Dependency Analysis:** See `BRANCH_DEPENDENCIES.md`

---

## Prepared Verification Fixtures

### Synthetic Faire API Responses

Located in: `fixtures/faire-api-responses/`

1. **order-dedup-test.json**
   - Order: FAIRE-TEST-001 (2 items, Test Retailer LLC)
   - Purpose: Verify deduplication (packing slip import + 2 API syncs = 1 order)

2. **order-page1-success.json**
   - Orders: ORDER-001, ORDER-002 (page 1 of multi-page response)
   - Purpose: Multi-page sync partial success

3. **order-retry-complete.json**
   - Orders: ORDER-001, ORDER-002, ORDER-003 (single-page response)
   - Purpose: Clean retry after page 2 failure

4. **order-concurrency-initial.json**
   - Order: ORDER-CONC-01 (Qty: 5, Ship: 2026-12-25, State: OPEN)
   - Purpose: Initial state for concurrency test

5. **order-concurrency-updated.json**
   - Order: ORDER-CONC-01 (Qty: 3, Ship: 2026-12-22, State: OPEN)
   - Purpose: Quantity and ship-date updates

6. **order-concurrency-cancelled.json**
   - Order: ORDER-CONC-01 (State: CANCELLED)
   - Purpose: Cancellation handling

### Expected Outcomes

Located in: `fixtures/expected-outcomes/`

1. **case1-deduplication.md**
   - Scenario: Packing slip + API sync twice → 1 order, SKU mappings preserved, Shopify link preserved
   - SQL queries, expected counts, Orders screen state, Order Planning demand

2. **case2-failure-recovery.md**
   - Scenario: Page 1 succeeds, page 2 fails → error logged, snapshot preserved, retry succeeds
   - Transactional vs incremental sync behavior, no duplicates after retry

3. **case3-concurrency-updates.md**
   - Scenario: Overlapping syncs → one runs, quantity/ship-date/cancellation updates → reflected in planning
   - Concurrency guard patterns, demand calculation, cancelled order removal

---

## Verification Plan

**Full Plan:** See `VERIFICATION_PLAN.md`

### Case 1: Order Deduplication and Preservation
- Import Faire packing slip for order FAIRE-TEST-001
- Map SKUs manually to catalog variants (BREAD-CH-01, CUTT-WN-02)
- Link to Shopify order #1042
- Sync via API twice
- **Verify:** 1 order in DB, SKU mappings preserved, Shopify link preserved, 1 demand in planning

### Case 2: Multi-Page Sync Failure and Recovery
- Initial sync: page 1 succeeds (2 orders), page 2 fails (HTTP 500)
- **Verify:** Error logged, last successful sync unchanged, snapshot preserved (or rolled back)
- Clean retry: 3 orders in single page
- **Verify:** No duplicates, all 3 orders present, sync state updated

### Case 3: Concurrency Control and Planning Updates
- Initial sync: ORDER-CONC-01 (Qty: 5, Ship: 12-25)
- Trigger manual refresh + scheduled sync simultaneously
- **Verify:** Only one sync runs (concurrency guard works)
- Second sync: Qty 5→3, Ship 12-25→12-22
- **Verify:** Planning shows updated quantity and ship date
- Third sync: State CANCELLED
- **Verify:** Order removed from planning, no demand contribution

### Case 4: Migration and CI Validation
- Rebase onto updated main (after PR #73)
- Verify migration timestamp after AddShopifyOrderCustomerName (20261216144108)
- Verify model snapshot includes FaireOrderSyncStates + CustomerName + MetaConnections
- Build with -warnaserror, format check, run tests
- Push and open PR #74 with verification results

---

## Post-Merge Action Plan

**Detailed Steps:** See `POST_MERGE_ACTIONS.md`

1. **Detect PR #73 merge** (GitHub API or git fetch)
2. **Fetch origin:** `git fetch origin`
3. **Rebase:** `git rebase origin/main` in faire-connector worktree
4. **Verify rebase:** Check UnifiedOrders.cs exists, build succeeds
5. **Resume workflow:** `update_workflow` with status "running"
6. **Monitor progress:** Workflow notifications via send_message
7. **Execute verification cases** after workflow completes
8. **Push and open PR #74** with results

**Expected Timeline:** ~6 hours total after PR #73 merges (workflow automated, verification fixture-based)

---

## Workflow State

**Workflow ID:** wf_8624136579aa2bfe  
**Current Step:** setup (completed)  
**Next Step:** code (paused, awaiting PR #73 merge)  
**Planned Steps:**
1. setup ✓ (completed)
2. build-loop (paused)
   - code (agent: wf-coder, effort: auto)
   - review (agent: wf-code-reviewer, effort: auto)
   - Max 2 iterations, then pause
3. merge (agent: wf-coder, effort: medium)

**To Resume:**
```json
{
  "tool": "update_workflow",
  "workflowId": "wf_8624136579aa2bfe",
  "action": "update_status",
  "status": "running"
}
```

---

## Implementation Scope

### Features to Implement

1. **Faire API Integration**
   - HTTP client with X-FAIRE-ACCESS-TOKEN authentication
   - GET /api/v2/orders endpoint (pagination support)
   - Parse order token, retailer, state, items, ship_date
   - Map to FaireOrder domain model

2. **Automatic Synchronization**
   - IHostedService running on configurable interval (default: 30 min)
   - Configuration: Faire:OrderSyncIntervalMinutes, OrderSyncStartDelaySeconds
   - Upsert pattern: insert new orders, update existing by OrderNumber + Source
   - Preserve manual SKU mappings (VariantId), verified matches, Shopify links
   - Synchronization gate (semaphore or DB lock)

3. **Manual Refresh**
   - POST /api/faire/orders/refresh endpoint (Owner authorization)
   - Share sync gate with automatic sync

4. **Product Matching**
   - Automatic SKU matching: Faire line SKU = catalog variant SKU → set VariantId
   - Preserve existing manual matches and verified matches

5. **Sync State Tracking**
   - FaireOrderSyncState entity: LastSuccessfulSyncUtc, LastAttemptUtc, LastErrorMessage, LastErrorAtUtc
   - EF Core configuration and migration (AddFaireSyncState)
   - GET /api/faire/orders/sync-status endpoint

6. **Error Handling**
   - Tolerate API failures: log error, keep last snapshot, retry on next interval
   - No sensitive data in logs (API keys, PII)

### Integration Points

- **Orders Screen:** Already shows Faire orders via `UnifiedOrders.FromImported()` (from PR #73)
- **Order Planning:** Already includes Faire orders via `ListOpenDeadlinesAsync()` (exists on main)
- **Domain Model:** FaireOrder, FaireOrderLine entities exist on main
- **Application Layer:** IFaireOrderCatalog interface exists on main
- **Infrastructure:** EF Core persistence exists on main

---

## Files Created (This Session)

### Documentation
- `BRANCH_DEPENDENCIES.md` — PR #73 dependency analysis and merge order
- `VERIFICATION_PLAN.md` — Complete verification plan with fixtures and expected outcomes
- `POST_MERGE_ACTIONS.md` — Automated post-merge rebase and workflow resumption steps
- `README.md` — This file

### Fixtures
- `fixtures/faire-api-responses/order-dedup-test.json`
- `fixtures/faire-api-responses/order-page1-success.json`
- `fixtures/faire-api-responses/order-retry-complete.json`
- `fixtures/faire-api-responses/order-concurrency-initial.json`
- `fixtures/faire-api-responses/order-concurrency-updated.json`
- `fixtures/faire-api-responses/order-concurrency-cancelled.json`

### Expected Outcomes
- `fixtures/expected-outcomes/case1-deduplication.md`
- `fixtures/expected-outcomes/case2-failure-recovery.md`
- `fixtures/expected-outcomes/case3-concurrency-updates.md`

---

## Next Steps

**Current:** Awaiting PR #73 merge  
**After Merge:** Fetch, rebase, resume workflow  
**After Implementation:** Execute verification cases  
**After Verification:** Open PR #74 with results

**No live Faire API calls until explicitly authorized**  
**No database migrations applied until approval**  
**All verification uses local fixtures and test infrastructure**

---

## Contact Points

**Workflow:** wf_8624136579aa2bfe  
**Branch:** feature/faire-connector  
**Worktree:** C:\Users\Bret\Documents\GitHub\penguinplank\.worktrees\faire-connector  
**Task Dir:** C:\Users\Bret\Documents\GitHub\penguinplank\.agents\tasks\faire-connector  
**PR #73:** https://github.com/bdowell/penguinplank/pull/73 (feature/shopify-auto-sync)  
**PR #74:** To be opened after verification complete
