# Faire Connector Branch Dependencies

## Branch Status

- **feature/faire-connector:** Based on origin/main (commit 8672ef3), clean origin/main HEAD
- **feature/shopify-auto-sync (PR #73):** Based on origin/main (commit 8672ef3), 3 commits ahead
- **origin/main:** Current HEAD 8672ef3

## Dependencies from PR #73

The Faire connector **DEPENDS** on the following changes from PR #73:

### 1. **UnifiedOrders.cs** (CRITICAL DEPENDENCY)
- **Path:** `src/PenguinPlank.Web/Fulfillment/UnifiedOrders.cs`
- **Change:** Entire file is new in PR #73
- **Purpose:** Provides `UnifiedOrders.FromImported(IReadOnlyList<FaireOrderResponse>? orders)` method that converts Faire orders to unified display format
- **Impact:** Faire connector sync must write to `FaireOrder` entities that get read via `IFaireOrderCatalog.ListAsync()`, converted by `FromImported()`, and displayed on Orders screen
- **Status:** File does not exist on origin/main

### 2. **OrdersPage.razor** (CRITICAL DEPENDENCY)
- **Path:** `src/PenguinPlank.Web/Pages/Costing/OrdersPage.razor`
- **Change:** Completely rewritten in PR #73 as unified Orders screen
- **Purpose:** Displays Shopify + Faire + Etsy orders in one view with counts, filters, search, sort
- **Impact:** Faire orders appear automatically via `UnifiedOrders.FromImported(await FaireOrderClient.ListAsync())`
- **Status:** Exists on origin/main but as single-marketplace screen; PR #73 rewrites it

### 3. **Set-FaireApiKey.ps1** (MEDIUM DEPENDENCY)
- **Path:** `deploy/Set-FaireApiKey.ps1`
- **Change:** Created and corrected in PR #73 (passes key via stdin, checks exit codes)
- **Purpose:** Secure credential setup for Faire API key
- **Impact:** Required for local Faire connector testing and deployment instructions
- **Status:** File does not exist on origin/main

### 4. **Recipient Labeling** (LOW DEPENDENCY)
- **Changed:** `Customer` → `Recipient` in UnifiedOrders parameter and OrdersPage.razor
- **Purpose:** Accurate labeling (shipping recipient vs purchaser)
- **Impact:** Faire connector uses same `Recipient` field for retailer business name
- **Status:** Cosmetic consistency; Faire could use "Customer" on origin/main without breaking

## Independent Components (No PR #73 Dependency)

### Order Planning
- **Path:** `src/PenguinPlank.Web/Pages/Costing/OrderPlanningPage.razor`
- **Status:** Already integrates Faire orders via `IFaireOrderCatalog.ListOpenDeadlinesAsync()` on origin/main
- **Impact:** Faire sync writes to FaireOrder entities → automatically appears in Order Planning
- **Dependency:** None; works with origin/main

### Faire Domain and Application Layer
- **Paths:** `src/PenguinPlank.Domain/Wholesale/FaireOrder.cs`, `src/PenguinPlank.Application/Wholesale/FaireOrders.cs`
- **Status:** Exist on origin/main with OrderNumber, RetailerName, ShipDate, Source fields
- **Impact:** Faire sync can write to existing schema
- **Dependency:** None; works with origin/main

### Faire Infrastructure
- **Path:** `src/PenguinPlank.Infrastructure/Wholesale/`
- **Status:** EF configuration and persistence exist on origin/main
- **Dependency:** None; works with origin/main

## Recommended Merge Order

### Option A: Sequential Merge (Recommended)
1. **Merge PR #73 first** (feature/shopify-auto-sync → main)
   - Delivers unified Orders screen (high user value)
   - Delivers Shopify auto-sync (high user value)
   - Delivers secure credential scripts
   - Establishes UnifiedOrders.FromImported() pattern

2. **Rebase feature/faire-connector onto new main**
   - `git rebase main` in faire-connector worktree
   - Picks up UnifiedOrders.cs, rewritten OrdersPage.razor, Set-FaireApiKey.ps1

3. **Open Faire connector PR** (feature/faire-connector → main)
   - Base: main (after PR #73 merge)
   - Clean build on established unified Orders foundation
   - No file conflicts (Faire sync is new code)

### Option B: Parallel Development with Dependency Declaration
1. **Open both PRs simultaneously**
   - PR #73: feature/shopify-auto-sync → main
   - PR #74 (new): feature/faire-connector → main

2. **Mark PR #74 as blocked by PR #73**
   - GitHub dependency annotation
   - PR description: "Depends on #73 for unified Orders screen"

3. **Merge order: #73 then #74**
   - CI runs on #74 will fail until #73 merges (missing UnifiedOrders.cs)
   - After #73 merges, rebase #74 and re-run CI

### Option C: Stack PRs (Not Recommended)
1. **Base Faire connector on feature/shopify-auto-sync branch**
   - PR #73: feature/shopify-auto-sync → main
   - PR #74: feature/faire-connector → feature/shopify-auto-sync

2. **Issues:**
   - Harder to review (mixed concerns)
   - Rebase complexity if #73 changes
   - GitHub doesn't show clean diff for #74

## Intended PR Base and Merge Order

**INTENDED BASE:** feature/faire-connector should be rebased onto main **after PR #73 merges**

**MERGE ORDER:**
1. PR #73 (feature/shopify-auto-sync) → main
2. PR #74 (feature/faire-connector) → main (after rebase)

**RATIONALE:**
- UnifiedOrders.cs is a hard dependency (file doesn't exist on origin/main)
- OrdersPage.razor unified screen is the integration point for Faire orders
- Set-FaireApiKey.ps1 provides consistent credential handling
- Sequential merge is cleanest: no cross-branch dependencies, clear review scope, independent CI runs

## Current State

- **feature/faire-connector:** Currently based on origin/main (8672ef3), will need rebase after PR #73 merges
- **Workflow status:** Faire connector workflow is running in faire-connector worktree
- **Recommendation:** Complete Faire connector implementation and verification on current base, then rebase onto main after PR #73 merges and before opening PR #74
