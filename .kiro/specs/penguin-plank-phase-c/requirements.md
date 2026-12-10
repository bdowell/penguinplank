# Requirements Document

## Introduction

This document defines the Phase C requirements for the Penguin Plank private business application: **Costing and event analysis**. Phase C delivers the remaining parts of master requirements **R05** (Event profitability) and **R06** (Product costing and pricing), plus the owner-only dashboard panels that R09 reserved for the owning phase (event contribution and costing gaps) and plan items C1 to C3 of the master specification (`Steering/Penguin-Plank-Kiro-Spec.md`, Section 12). The master report-export item of C4 is included as an optional requirement. The import part of C4 is out of scope here (see Open question OQ-9).

This is a **draft for owner review**. No Phase C code is written. The baseline is the master specification plus the code actually present at `origin/main` commit `cf73ebec0537acaecc099875fee11cfaf9af3780`. Where the two disagree, the disagreement is listed in "Conflicts and open questions for review" and no answer is forced there. Acceptance criteria that depend on an open decision say so.

Every acceptance criterion carries a status tag from reading the code:

- **[Implemented]**: the behavior exists today. The evidence names the file or type.
- **[Partial]**: part of the behavior or its data exists. The evidence names what exists and the criterion text says what is missing.
- **[Missing]**: nothing implements it.

### Phase C scope decisions

- **Reuse first:** Phase C reuses the Phase A and B foundations without redefining them: `IdempotencyPipeline`, ETag and `If-Match`, `AuditSaveChangesInterceptor`, `Result`/`ErrorCode`, `PageRequest`/`Page<T>`, `ITransactionRunner`, `TimeProvider`, `ActorContext`, `AuthorizationPolicyNames.OwnerOnly`, `StaffFieldExclusionPolicy`, and the Blazor shell with typed API clients.
- **Owner only:** Every Phase C cost, expense, margin, contribution and report field is Owner-only. Staff never receive these fields, in any projection.
- **Unknown is not zero:** An unknown cost is stored as `NULL` and shown as unknown. It is never stored or displayed as `0`.
- **Operational estimate:** Event contribution is an operational estimate and not accounting net profit or tax inventory valuation.
- **Snapshots, not recalculation:** Posted sales keep the cost, price, discount, tax and fee values captured when they were recorded. A later cost or price change never rewrites them.
- **Existing Phase B sales:** Existing sale rows have `NULL` cost (verified in `EfSaleStore.RecordAsync`). They stay `NULL` unless the owner decides otherwise (OQ-7).

### Scope exclusions (no Phase C requirements are written for these)

- Photo and listing readiness, wholesale contacts, marketing and social publishing (Phase D, G).
- Concrete platform connectors, external-order posting, outgoing inventory publishing (Phases E, F).
- CSV import of opening stock or external sales (master C4 import part; OQ-9). The catalog CSV import is a separate completed spec (`.kiro/specs/catalog-csv-import`).
- Accounting ledger, tax filing, tax inventory valuation, payroll, payment processing.
- Profitability for non-event sales (Faire, Etsy, Shopify orders are not `Sale` rows today; see OQ-14).
- Serialized (piece-level) cost, unless OQ-2 is answered to reinstate piece tracking.

## Evidence basis: verified directly versus assumed

### Verified directly in code (read in the worktree at `cf73ebe`)

| # | Fact | Where |
|---|---|---|
| V1 | `CostEstimate` and `CostEstimateLine` exist as entities, DbSets and tables. They are marked "designed-only"; no service, endpoint, UI or test uses them. `CostEstimate` has `Version`, `VariantId`, `PieceId`, `LaborCost`, `WasteCost`, `OverheadCost`, `TotalCost`, `IsApproved`. | `Domain/Costing/CostEstimate.cs`, `CostEstimateLine.cs`, `Infrastructure/Costing/CostEstimate*Configuration.cs`, `PenguinPlankDbContext.cs` |
| V2 | Lumber recipes, wood prices and the lumber estimator exist and are Owner-only. A "wood type" is a `WoodSpecies` row with a nullable `PricePerBoardFoot`; recipe strips reference `WoodSpeciesId`. Prices are live values with no price history. | `Domain/Costing/LumberRecipe*.cs`, `LumberEstimator.cs`, `Domain/Catalog/WoodSpecies.cs`, `Infrastructure/Costing/EfWoodPriceReader.cs`, `Api/Endpoints/LumberCostingEndpoints.cs`, `WoodTypeEndpoints.cs` |
| V3 | `EventExpense` exists as entity and table (`Category` varchar 64, `Amount`, `ReceiptMediaId`, `WorkHours`, index on `EventId`). It has no foreign keys, no service, no endpoint, no UI. | `Domain/Sales/EventExpense.cs`, `Infrastructure/Sales/EventExpenseConfiguration.cs` |
| V4 | `Event` has Owner-only `ApplicationFee` and `BoothFee`. `StaffFieldExclusionPolicy` lists them as Owner-only. | `Domain/Markets/Event.cs`, `Application/IdentityAdministration/Authorization/StaffFieldExclusionPolicy.cs` |
| V5 | `BusinessExpense` (date, free-text category, vendor, amount, currency, deductible percent) and `ExpenseReceipt` exist for the owner's tax-review ledger. They are not linked to events. The `/expenses` page and `/api/v1/expenses` are Owner-only. | `Domain/Expenses/*`, `Application/Expenses/*`, `Api/Endpoints/ExpenseEndpoints.cs` |
| V6 | `Sale` has `Subtotal`, `DiscountTotal`, `TaxTotal`, `FeeTotal`, `GrandTotal`, `CostSnapshot` (nullable), `EventId`, `ReversalOfSaleId`. `SaleLine` has `UnitPrice`, `LineDiscount`, `CostSnapshot` (nullable). | `Domain/Sales/Sale.cs`, `SaleLine.cs` |
| V7 | `EfSaleStore.RecordAsync` writes `FeeTotal = 0m` and `CostSnapshot = null` on the sale and every line. `EfSaleReversalStore.SaveReversalAsync` does the same. | `Infrastructure/Sales/EfSaleStore.cs` (lines ~167-200), `EfSaleReversalStore.cs` (~160-175) |
| V8 | Sale money uses `SaleMoneyRounding` (2 decimal places, away from zero). `Domain/Common/MoneyRounding` (4 places, banker's rounding) exists and is documented as "the single authoritative policy" but nothing in `src` calls it. | `Domain/Sales/SaleMoneyRounding.cs`, `Domain/Common/MoneyRounding.cs` |
| V9 | Every inventory movement line is written with `CarriedCost = 0m`. New balances copy `UnitCost` from the source location or default to `0`, and insert `TotalCost = 0`. Nothing computes weighted-average cost. Transfers to an existing destination balance do not re-average. | `Infrastructure/Inventory/EfStockCommandService.cs` (~343, ~495-515) |
| V10 | `ReceiveStockRequest`, `IStockCommandService.ReceiveAsync` and `CompleteBatchUseCase` have no cost input. Batch completion receives accepted output at the Workshop. | `Application/Inventory/ReceiveStockRequest.cs`, `Application/Production/CompleteBatchUseCase.cs` |
| V11 | Cost fields on balances, movement lines and sales are Owner-only (`null` for Staff). `SaleResponse.FeeTotal` is deliberately visible to Staff and the code records that as an open owner question. | `StaffFieldExclusionPolicy.cs`, `Api/Endpoints/InventoryContractMapper.cs`, `SaleContractMapper.cs` |
| V12 | Event reconciliation lines carry quantities and variance only, with no cost field. Staff may close an event with no nonzero variance. | `Application/Sales/EventReconciliationView.cs`, `CloseEventUseCase.cs` |
| V13 | A return line has a free-entered `RefundAmount`, a disposition (Restock, Quarantine, Scrap) and an optional reason. A reversal row has amount `-(GrandTotal - refundedTotal)`, which includes tax. No return or reversal records cost or a merchandise/tax split. | `Domain/Sales/SaleReturnLine.cs`, `SaleReversalPolicy.cs` |
| V14 | No event profitability or contribution code, endpoint, page or contract exists. No `/reports` endpoint exists. The dashboard has no contribution or costing panel. | repository search for `Contribution`, `Profitab`, `/reports` |
| V15 | All variants were converted to quantity tracking and all pieces deleted by migration `ConvertToQuantityTracking`. Shopify sync records stock differences as corrections and skips serialized variants. | `Infrastructure/Persistence/Migrations/20261206171028_ConvertToQuantityTracking.cs`, `docs/shopify-sync.md` |
| V16 | Production batches can be linked to a source order (Faire, Shopify, Etsy). Navigation has no top-level Costing entry; `/costing` redirects to `/workshop/recipes`; Wood Types and Recipes are Owner-only tabs under Workshop. | `Domain/Production/BatchSourceOrderPolicy.cs`, `Web/Shell/NavigationCatalog.cs`, `Web/Pages/Placeholders/Costing.razor` |
| V17 | `BusinessSettings` has `Timezone` (default America/Los_Angeles), `Currency`, `DefaultLaborRate`, `DefaultOverheadRate`, `DefaultRecipeWastePercent`. `LocalDateConverter.BusinessTimeZoneId` is a constant. `Event.Timezone` is stored per event. | `Domain/IdentityAdministration/BusinessSettings.cs`, `Domain/Common/LocalDateConverter.cs`, `Domain/Markets/Event.cs` |
| V18 | Test infrastructure present: xUnit, CsCheck 4.9.1 (UnitTests and IntegrationTests), real SQL Server integration tests, component tests under `tests/UnitTests/Web`, a BrowserTests project. Model-wide `DeleteBehavior.Restrict` is set in `PenguinPlankDbContext`. | `tests/*/*.csproj`, `PenguinPlankDbContext.cs` |

### Assumptions (not verified; confirm during review)

| # | Assumption |
|---|---|
| A1 | The test projects run against a SQL Server instance available to the implementer, as in Phase B. No test was run for this spec. |
| A2 | All existing `InventoryMovementLines.CarriedCost` and `InventoryBalances.UnitCost/TotalCost` values in production are `0`, because the only code path that writes them writes `0` or copies `0` (V9). Production data was not inspected. The migration checks this at apply time. |
| A3 | Existing production sale rows all have `NULL` cost, by V7. Production data was not inspected. |
| A4 | The owner enters all event expenses after the fact, usually on a phone or desktop, and may add them after an event is Closed. |
| A5 | Event "notes" in the comparison report means `Event.Notes`, the internal notes field. |
| A6 | Online sales (Shopify, Etsy, Faire) do not create `Sale` rows, because only `EfSaleStore` and `EfSaleReversalStore` add `Sale` rows (searched for `Sales.Add(` and `new Sale`) and neither is called from the order import code. Not traced end to end. |
| A7 | The Owner wants Phase C commands to be retry-safe through `Idempotency-Key`, the way `BusinessExpense` creation is, even though the master list requires the key only for stock, sale, completion and import commands. |
| A8 | The label "contribution after estimated labor" subtracts imputed product labor already inside recognized cost plus optional event labor (hours x labor rate). Master wording is ambiguous (OQ-1). |
| A9 | No mobile (MAUI) client work is needed for Phase C. `docs/mobile-app.md` was not read in detail. |
| A10 | No other code path writes `Sales` or `InventoryBalances` rows. Only the `Sales.Add(` call sites and the raw SQL in `EfStockCommandService` were searched. |

## Glossary

- **System**: The Penguin Plank application as a whole (API, application and domain services, infrastructure, Blazor WebAssembly client), unless a more specific component is named.
- **Owner / Staff / Actor**: As defined in Phase B. Staff never receive cost, margin, profit, contribution or event expense data.
- **Cost_Estimate**: An Owner-created, versioned estimate of the unit cost of one product variant, with components and line items. Statuses: Draft, Approved, Superseded.
- **Cost_Snapshot**: The unit cost components assigned to stock or recorded on a sale line at the time of the event, with a `CostSource`. It is immutable after posting.
- **Cost_Components**: Cash cost (materials, consumables, packaging), Imputed_Labor, and Allocated_Overhead. Total cost is their sum.
- **Cost_Source**: One of ApprovedEstimate, ActualCost, OwnerAdjustment, CarriedFromTransfer, RestoredFromSale, Unknown.
- **Unknown_Cost**: A cost that is `NULL`. Never zero.
- **Weighted_Average_Cost**: The per variant and location average cost of the units whose cost is known, with the units of unknown cost tracked separately.
- **Net_Merchandise_Revenue**: Line prices times quantities, minus discounts and refunded or reversed merchandise, excluding sales tax.
- **Recognized_COGS**: The sum of Cost_Snapshot totals for sold lines, less cost reversed by restocked returns and reversals.
- **Event_Contribution**: Net_Merchandise_Revenue - Recognized_COGS - event expenses - processing fees. An operational estimate.
- **Cash_Contribution / Contribution_After_Labor**: Contribution computed on cash cost only, and after imputed labor. See OQ-1 for the headline basis.
- **Incomplete / Provisional**: Report labels. Incomplete means a sold line has Unknown_Cost. Provisional means expense data is not confirmed complete.
- **Money_Rounding_Policy**: The single centralized rounding rule chosen under OQ-3.
- **Event_Financial_Profile**: A new one-to-one Owner-only record of an event holding work hours, processing-fee basis and the expenses-complete confirmation.

## Requirements

### Requirement 1: C1 - Versioned cost estimates (R06)

**User Story:** As the Owner, I want to record and revise a cost estimate for each product variant while keeping every earlier version, so that I can see how cost assumptions changed and every sale keeps the cost that applied when it was made.

#### Acceptance Criteria

1. [Partial] WHEN the Owner creates a Cost_Estimate for a variant, THE System SHALL capture material quantities and rates, a waste allowance, consumables, labor minutes and labor rate, packaging, and optional overhead. _Evidence: `CostEstimate` and `CostEstimateLine` tables exist with Version, labor, waste, overhead and total money columns (V1); lumber recipes hold material board feet and waste percent (V2); `BusinessSettings` holds default labor, overhead and waste rates (V17). Missing: labor minutes, consumables, packaging, line kind, scope foreign key, use cases, API._
2. [Missing] THE System SHALL scope a Cost_Estimate to one variant by a foreign key to `ProductVariants`, and SHALL treat the legacy `PieceId` column as unused unless OQ-2 reinstates piece tracking. _Evidence: scalar `VariantId` and `PieceId` seams without foreign keys (V1)._
3. [Missing] WHEN a Cost_Estimate is revised, THE System SHALL create a new version with the next version number and SHALL leave every prior version unchanged and readable.
4. [Missing] WHEN a Cost_Estimate is approved, THE System SHALL record the approving Owner and instant, mark it as the current approved version of its variant, and mark the previously approved version Superseded, in one transaction.
5. [Missing] THE System SHALL allow at most one current approved Cost_Estimate per variant, enforced by a filtered unique index.
6. [Missing] THE System SHALL reject edits to an approved or superseded Cost_Estimate and SHALL require a revision instead.
7. [Missing] WHEN a Cost_Estimate is saved, THE System SHALL store the input values it used (wood price per board foot, board feet, labor rate, overhead rate), so that a later change of a wood price or default rate does not change a saved estimate.
8. [Implemented] THE System SHALL never cascade-delete costing history. _Evidence: model-wide `DeleteBehavior.Restrict` in `PenguinPlankDbContext` (V18)._
9. [Missing] WHEN a Cost_Estimate command is retried with the same `Idempotency-Key` and payload, THE System SHALL return the original result, and a changed payload under the same key SHALL be an idempotency conflict. (A7)
10. [Missing] WHEN a Cost_Estimate is stale in the Owner's editor, THE System SHALL reject the edit with a stale-version error that requires `If-Match`.

### Requirement 2: C1 - Cost calculation (R06)

**User Story:** As the Owner, I want the estimate to be calculated by tested rules from my recipes and rates, so that the numbers are reproducible and missing prices are visible.

#### Acceptance Criteria

1. [Partial] THE System SHALL calculate material cost from a lumber recipe as board feet including waste times the wood price per board foot. _Evidence: `LumberEstimator` and `LumberPlanCalculator` compute board feet, waste and cost per wood and price for an order, with `PriceSource` of WoodType, Recipe or Missing (V2). Missing: a per-unit estimate result and the rounding policy._
2. [Missing] THE System SHALL provide a pure `CostEstimateCalculator` that takes explicit decimal inputs and returns Cost_Components (cash cost, Imputed_Labor, Allocated_Overhead), per-line costs and the total, with no clock, database or configuration access.
3. [Partial] WHEN a material price is unknown, THE System SHALL mark the estimate incomplete and SHALL NOT price the material at zero. _Evidence: `LumberPlanRowContract.PricePerBoardFoot` is null with `PriceSource` "Missing" in the lumber plan (V2). Missing for estimates._
4. [Partial] THE System SHALL use the `BusinessSettings` default labor rate, overhead rate and recipe waste percent as defaults that the Owner can override per estimate. _Evidence: the settings fields exist (V17); no costing code reads them._
5. [Implemented] THE System SHALL use decimal arithmetic for all cost values and SHALL NOT use floating point. _Evidence: `LumberEstimator`, `CostEstimate`, `CostEstimateLine` use `decimal`._
6. [Missing] THE System SHALL round every stored cost component with the Money_Rounding_Policy (OQ-3) and SHALL NOT round intermediate values within one calculation.
7. [Missing] WHEN a recipe is missing or invalid for a variant, THE System SHALL report the variant as having no material basis and SHALL NOT create an approved estimate from it.

### Requirement 3: C1 - Margin, markup and price proposals (R06)

**User Story:** As the Owner, I want margin and markup shown correctly and price proposals shown with their assumptions, so that I can set retail and wholesale prices on evidence.

#### Acceptance Criteria

1. [Missing] WHEN margin is displayed, THE System SHALL calculate margin as (price - cost) / price and markup as (price - cost) / cost, label them separately, and return "not defined" when the denominator is zero.
2. [Missing] WHEN a proposed retail or wholesale price is calculated, THE System SHALL show the cost basis, the target margin or markup, the channel fee assumption, rounding and any case-pack minimum used. _Evidence for data reuse: `ProductVariant.RetailPrice`, `WholesalePrice`, `CasePack` exist in `Domain/Catalog/ProductVariant.cs`._
3. [Missing] THE System SHALL take channel fee assumptions (percentage and fixed amount) from an Owner-maintained reference and SHALL NOT hard-code them. (OQ-4)
4. [Missing] WHEN a wholesale price is proposed for a variant with a case pack, THE System SHALL show the case total and SHALL flag a case-pack minimum that the proposal does not meet.
5. [Missing] WHEN the Owner applies a proposed price to a variant, THE System SHALL treat it as an explicit audited catalog price edit and SHALL NOT alter any posted sale.
6. [Missing] WHEN cost is unknown for a variant, THE System SHALL show margin and markup as unknown and SHALL NOT treat cost as zero.

### Requirement 4: C1 - Cost assignment to stock (R06)

**User Story:** As the Owner, I want each unit of stock to carry a known cost or a visible unknown, so that sales recognize the cost that applied when stock was made.

#### Acceptance Criteria

1. [Missing] WHEN production output is received through batch completion, THE System SHALL assign the variant's current approved Cost_Estimate snapshot, or an explicit actual cost supplied by the Owner, to the received quantity. _Evidence: `CompleteBatchUseCase` receives accepted output through `IStockCommandService.ReceiveAsync`, whose request has no cost input (V10)._
2. [Missing] WHEN no approved estimate or actual cost exists at receipt, THE System SHALL record the received units with Unknown_Cost and a cost source of Unknown. _Evidence: today movement lines write `CarriedCost = 0m` (V9), which is a known-zero cost and contradicts this criterion._
3. [Missing] THE System SHALL store Unknown_Cost on movement lines and balances as `NULL`, and SHALL convert existing zero carried-cost values to `NULL` in an additive migration. (A2)
4. [Missing] WHEN stock is received into a balance that already holds units, THE System SHALL recompute the Weighted_Average_Cost per variant and location from the quantity and total cost of the units with known cost, and SHALL track the units with Unknown_Cost separately so that they do not dilute the average.
5. [Partial] WHEN stock is transferred, THE System SHALL carry cost unchanged from the source. _Evidence: `EfStockCommandService` copies `UnitCost` from the source location only when it creates the destination balance, and does not maintain `TotalCost` or re-average into an existing destination balance (V9)._
6. [Missing] WHEN a Restock return is recorded, THE System SHALL return the units to stock at the cost of the original sale line.
7. [Missing] WHEN the Owner adjusts cost for a balance, THE System SHALL record an audited Owner cost adjustment with a required reason, and SHALL NOT change any posted sale.
8. [Missing] WHEN stock is added by a Shopify sync correction or an opening-stock correction, THE System SHALL record the added units with Unknown_Cost unless the Owner supplies a cost. (OQ-5)
9. [Missing] THE System SHALL report variants that have stock with Unknown_Cost, or no approved estimate, as costing gaps to the Owner.
10. [Missing] WHEN two receipts or sales change the same balance at once, THE System SHALL keep quantity, total cost and the unknown-cost quantity consistent, and SHALL never leave a negative quantity or a total cost that disagrees with the ledger.

### Requirement 5: C2 - Event expenses (R05)

**User Story:** As the Owner, I want to enter categorized costs for an event, so that its contribution reflects what the event cost me.

#### Acceptance Criteria

1. [Partial] WHEN event expenses are entered, THE System SHALL support booth fees, mileage or transport, parking, lodging, processing fees and other categorized costs. _Evidence: the `EventExpenses` table has `Category`, `Amount`, `ReceiptMediaId`, `WorkHours` and an `EventId` index (V3). Missing: foreign key, category list, services, API, UI._
2. [Missing] THE System SHALL keep the expense categories in an Owner-editable reference list seeded with Booth fee, Mileage or transport, Parking, Lodging, Processing fee and Other, and SHALL NOT hard-code them as an enum. _Evidence: `BusinessExpense.Category` is free text (V5); master Section 10 requires seeded editable expense categories._
3. [Missing] WHEN an expense is created, THE System SHALL require an event, a category, an amount of zero or more in the precision set by OQ-3, a date and a currency of USD, and SHALL accept an optional note and optional receipt.
4. [Missing] THE System SHALL restrict event expense create, edit, void and read to the Owner, and SHALL require `If-Match` for edits.
5. [Missing] WHEN the Owner voids an expense, THE System SHALL keep the row with a void reason and exclude it from totals, and SHALL NOT delete it.
6. [Missing] THE System SHALL allow expenses to be added or voided after an event is Closed, and SHALL record the Actor and instant for each change.
7. [Partial] WHEN a receipt is attached to an event expense, THE System SHALL store it in a protected file store and expose it only to the Owner. _Evidence: `ExpenseReceipt` and `ReceiptService` exist for `BusinessExpense` (V5); `EventExpense.ReceiptMediaId` is an unlinked scalar. Storage choice is OQ-6._
8. [Missing] THE System SHALL prevent a booth or application fee from being counted both in `Event.BoothFee`/`ApplicationFee` and in an expense row. (OQ-11)
9. [Missing] THE System SHALL add a foreign key from `EventExpenses.EventId` to `Events` with restrict delete behavior.

### Requirement 6: C2 - Sale snapshots (R05)

**User Story:** As the Owner, I want each sale to keep the cost, price, discount, tax and fees it had when it was recorded, so that later changes do not rewrite results.

#### Acceptance Criteria

1. [Implemented] WHEN a sale posts, THE System SHALL capture its selling price, discount and tax. _Evidence: `SaleLine.UnitPrice/LineDiscount`, `Sale.DiscountTotal/TaxTotal`, `SaleTotalsCalculator` (V6)._
2. [Missing] WHEN a sale posts, THE System SHALL capture on each sale line the unit Cost_Snapshot (cash cost, Imputed_Labor, Allocated_Overhead, cost source, and the Cost_Estimate id when applicable) from the weighted average of the source balance, in the same transaction as the sale movement. _Evidence: cost is always `NULL` (V7)._
3. [Implemented] WHEN cost is unavailable at a sale, THE System SHALL store the sale cost as `NULL`, not zero. _Evidence: `EfSaleStore.RecordAsync` writes `CostSnapshot = null` (V7); Phase B requirement 9.13._
4. [Missing] THE System SHALL define the header `Sale.CostSnapshot` as the sum of line unit cost times quantity, or `NULL` when any line is Unknown_Cost, and SHALL document the line unit cost versus header total semantics in the contract.
5. [Missing] WHEN a sale posts, THE System SHALL capture processing fees per OQ-4, and SHALL NOT count the same fee in the sale and in an expense row. _Evidence: `Sale.FeeTotal` exists but is always `0m` (V7)._
6. [Missing] WHEN the Owner revises a Cost_Estimate or changes a variant price after a sale, THE System SHALL leave that sale's captured cost, price, discount, tax and fee values unchanged. (master acceptance scenario 8)
7. [Missing] WHEN a sale line draws stock whose units have mixed known and unknown cost, THE System SHALL treat the line as Unknown_Cost unless all drawn units have known cost, and SHALL document that rule.
8. [Missing] THE System SHALL leave Phase B sales with `NULL` cost and SHALL NOT silently backfill them. (OQ-7)

### Requirement 7: C2 - Event contribution and completeness (R05)

**User Story:** As the Owner, I want a contribution figure for each event that says when it cannot be trusted yet, so that I do not treat missing data as zero.

#### Acceptance Criteria

1. [Missing] THE System SHALL provide a pure `EventContributionCalculator` that takes explicit decimal inputs (net merchandise revenue, recognized cost of goods sold, event expenses, processing fees) and returns net merchandise revenue minus the other three.
2. [Partial] THE System SHALL calculate Net_Merchandise_Revenue as line price times quantity minus discounts and minus refunded or reversed merchandise, excluding sales tax. _Evidence: sale prices, discounts and tax are stored separately (V6). Missing: refund and reversal amounts include tax and have no merchandise split (V13); OQ-12._
3. [Missing] WHEN any sold line at the event has Unknown_Cost, THE System SHALL label the event result Incomplete, SHALL show Recognized_COGS as covering known lines only with the count of unknown lines, and SHALL NOT show a contribution without the Incomplete label.
4. [Missing] WHEN expense data is not confirmed complete, THE System SHALL label the report Provisional. (OQ-8)
5. [Missing] THE System SHALL show the Event_Contribution with the label "Operational estimate, not accounting net profit".
6. [Missing] THE System SHALL NOT count a processing fee both in sale fees and in expense rows, and SHALL flag an event that has both as a double-count warning and Provisional.
7. [Missing] THE System SHALL build the report only from stored snapshots, expense rows and posted sales, and SHALL NOT recalculate sold cost from a current estimate or balance.
8. [Missing] THE System SHALL treat sale reversal rows (`ReversalOfSaleId`) as negative revenue and as a cost reversal for the unreturned quantity.
9. [Missing] THE System SHALL produce identical results for identical stored data regardless of the current time.

### Requirement 8: C2 - Returns and reversals in profitability (R05)

**User Story:** As the Owner, I want returns and reversals to change event results correctly, so that revenue and cost are not overstated.

#### Acceptance Criteria

1. [Missing] WHEN a return with disposition Restock is recorded, THE System SHALL reverse the matching Recognized_COGS at the original sale line cost.
2. [Partial] WHEN a return is damaged or not restocked, THE System SHALL require an explicit loss treatment. _Evidence: dispositions Restock, Quarantine and Scrap exist, and Scrap requires a reason (V13). Missing: what loss means for cost (kept in COGS, shown as a separate loss line, or held in Quarantine). OQ-1 and OQ-12 apply._
3. [Missing] WHEN a sale is reversed, THE System SHALL reverse cost only for the unreturned quantity, consistent with the compensating stock movement. _Evidence: the reversal restores stock for the unreturned quantity (Phase B requirement 10) but records no cost (V7)._
4. [Missing] THE System SHALL record, for each return line, the merchandise portion and the tax portion of the refund, or a documented equivalent. (OQ-12)

### Requirement 9: C2 - Labor, work hours and cash contribution (R05)

**User Story:** As the Owner, I want to see cash contribution and contribution after estimated labor separately, so that I can judge whether the event paid for my time.

#### Acceptance Criteria

1. [Missing] WHEN cost components are supplied, THE System SHALL show Cash_Contribution and Contribution_After_Labor separately, and SHALL state which one is the headline figure per OQ-1.
2. [Partial] THE System SHALL store optional work hours for an event. _Evidence: `EventExpense.WorkHours` exists as a per-expense column (V3). No event-level hours field exists; the design adds `EventFinancialProfile.WorkHours`._
3. [Missing] THE System SHALL calculate contribution per hour only when work hours are greater than zero, and SHALL show "not available" otherwise.
4. [Missing] THE System SHALL NOT double-count product labor in event labor: Imputed_Labor inside sale Cost_Snapshots covers production time, and event labor covers only the event work hours recorded for the event.
5. [Missing] WHERE Allocated_Overhead is part of a Cost_Snapshot, THE System SHALL show it as its own line and SHALL state whether it is included in the headline contribution. (OQ-1)

### Requirement 10: C2 - Event comparison reports (R05) and Owner dashboard (R09)

**User Story:** As the Owner, I want to compare events side by side, so that I can decide which markets to repeat.

#### Acceptance Criteria

1. [Missing] WHEN events are compared, THE System SHALL report for each event units sold, Net_Merchandise_Revenue, sales by product, costs, contribution, completeness labels and notes.
2. [Missing] THE System SHALL expose an Owner-only list report with filters (date range, status), stable sorting, and paging with default page size 50, maximum 200 and a total count. _Reuse: `PageRequest` and `Page<T>`._
3. [Missing] THE System SHALL expose an Owner-only single-event report with expenses by category, sales by product (units, revenue, cost, contribution), fees, labor, completeness labels and notes.
4. [Missing] THE System SHALL return timestamps with offsets, USD currency and explicit units in report responses, and SHALL NOT serialize persistence entities.
5. [Missing] THE System SHALL interpret report date ranges as local dates in the timezone chosen under OQ-13.
6. [Missing] THE System SHALL include events with no sales in the list report with zero units and an explicit "no sales" label, and SHALL NOT omit them silently.
7. [Missing] WHERE the viewer is the Owner, THE System SHALL show event contribution and costing gaps panels on the dashboard. _Evidence: `DashboardView` states contribution and costing panels are not part of Phase B (V14)._
8. [Missing] WHERE the viewer is Staff, THE System SHALL omit those dashboard panels and fields entirely.

### Requirement 11: C3 - Authorization, audit and data protection

**User Story:** As the Owner, I want Staff to be unable to obtain any cost, margin, profit or expense data by any route, so that private financial information stays private.

#### Acceptance Criteria

1. [Implemented] THE System SHALL restrict the existing costing endpoints (recipes, wood types, lumber plan, estimate) and business expense endpoints to the Owner. _Evidence: `RequireAuthorization(AuthorizationPolicyNames.OwnerOnly)` on `LumberCostingEndpoints`, `WoodTypeEndpoints`, `ExpenseEndpoints` (V2, V5)._
2. [Implemented] THE System SHALL return `null` and omit existing cost fields (balance unit and total cost, movement carried cost, sale and sale line cost snapshot, event booth and application fee) for Staff. _Evidence: `StaffFieldExclusionPolicy.OwnerOnlyResponseFields`, `InventoryContractMapper`, `SaleContractMapper` (V4, V11)._
3. [Missing] THE System SHALL restrict every new Phase C endpoint (estimates, pricing, cost adjustments, cost gaps, event expenses, financial profile, event reports, exports) to the Owner, and a Staff request SHALL receive 403.
4. [Missing] THE System SHALL add every new Phase C response field that matches an Owner-only word (Cost, Margin, Profit, Fee, Expense, Contribution) to the Owner-only contract guard, so that a Staff contract cannot carry it. _Evidence: `StaffFieldExclusionPolicy.IsOwnerOnlyFieldName` and `StaffFieldExclusionPropertyTests` exist._
5. [Partial] THE System SHALL record an audit entry for every Phase C mutation (estimate create, revise, approve, cost adjustment, expense create, edit, void, financial profile change, price apply). _Evidence: the audit interceptor records business mutations generically (reuse); Phase C entities are not yet covered by tests._
6. [Implemented] THE System SHALL keep event reconciliation and close responses free of cost fields. _Evidence: `EventReconciliationLineView` has no cost field (V12)._
7. [Partial] THE System SHALL apply the owner decision on whether Staff see `SaleResponse.FeeTotal`. _Evidence: the field is deliberately Staff-visible and recorded as an open question (V11); OQ-4._
8. [Missing] WHEN a Staff user closes an event, THE System SHALL NOT include contribution or cost in the response, and the "review contribution" step SHALL be Owner-only.
9. [Missing] THE System SHALL NOT write cost values, margins or expense amounts to logs or error messages.

### Requirement 12: C3 - Owner browser experience

**User Story:** As the Owner, I want costing and event profitability screens that work on a phone and a desktop, so that I can review an event from the car park or the workshop.

#### Acceptance Criteria

1. [Implemented] THE System SHALL hide Owner-only navigation entries from Staff and keep the page-level owner check. _Evidence: `NavigationCatalog` `OwnerOnly` entries, `Session.IsOwner` checks (V16)._
2. [Implemented] THE System SHALL provide Owner-only Wood Types and Recipes pages and redirect `/costing` to the recipes page. _Evidence: `WoodTypesPage.razor`, `RecipesPage.razor`, `Placeholders/Costing.razor` (V16)._
3. [Missing] THE System SHALL provide an Owner screen to list variants with their cost state (approved estimate, draft, none, stock with unknown cost) and to create, revise, approve and compare estimate versions.
4. [Missing] THE System SHALL provide an Owner pricing panel showing margin, markup, proposal assumptions, channel fee and case-pack minimum.
5. [Missing] THE System SHALL provide Owner event expense entry and list on the event details page, with category, amount, date, note, receipt and void.
6. [Missing] THE System SHALL provide an Owner event profitability view with completeness labels and the operational-estimate label, and a comparison view with sort and filter.
7. [Missing] AT narrow widths, THE System SHALL show cards or detail sheets instead of wide tables, keep keyboard access, and give controls accessible labels.
8. [Missing] WHEN a command fails or the connection is lost, THE System SHALL show an unsaved or error state with retry, and SHALL NOT show success until the API confirms.
9. [Missing] WHEN an edit returns a stale-version conflict, THE System SHALL prompt the Owner to refresh and SHALL NOT overwrite silently.

### Requirement 13: C1/C2 - Data, schema, rounding and currency

**User Story:** As the Owner, I want money stored and rounded consistently with real constraints, so that totals reconcile to the cent and history is never lost.

#### Acceptance Criteria

1. [Missing] THE System SHALL deliver Phase C schema changes as additive, reviewed EF Core migrations tested against real SQL Server with the actual migrations.
2. [Implemented] THE System SHALL store money as `decimal(19,4)` and rates as `decimal(19,6)`. _Evidence: `DecimalPrecision` constants used by the costing, sales and expense configurations (V1, V3, V6)._
3. [Partial] THE System SHALL use one centralized Money_Rounding_Policy for sale amounts, cost snapshots, expenses and contribution. _Evidence: two policies exist and disagree: `SaleMoneyRounding` (2 places, away from zero) is used; `MoneyRounding` (4 places, banker's rounding) is unused (V8). OQ-3 decides._
4. [Missing] THE System SHALL add foreign keys for the Phase A scalar seams that Phase C uses (`CostEstimates.VariantId` and `EventExpenses.EventId`), with restrict delete behavior and a data-validity check in the migration.
5. [Missing] THE System SHALL convert existing zero carried-cost and balance unit-cost values to `NULL` (Unknown_Cost) in a migration that fails safely and is documented. (A2)
6. [Implemented] THE System SHALL protect mutable aggregates with `rowversion` and expose it as an ETag. _Evidence: `VersionedEntity` base type used by `CostEstimate`, `EventExpense`, `Sale`._
7. [Missing] THE System SHALL use USD as the only currency in Phase C, and SHALL reject any other currency on an event expense, estimate or report request. (`BusinessExpense` stores a currency per row; V5.)
8. [Missing] THE System SHALL keep cost-estimate and event-expense data out of exports and responses available to Staff.

### Requirement 14: C4 (partial) - Report export (optional)

**User Story:** As the Owner, I want to export the event comparison report, so that I can keep a copy or open it in a spreadsheet.

#### Acceptance Criteria

1. [Missing] WHERE report export is in scope (OQ-9), THE System SHALL export the event comparison report as CSV for the Owner only, including completeness labels and the operational-estimate label.
2. [Missing] WHERE report export is in scope, THE System SHALL neutralize spreadsheet formula injection in text cells.
3. [Partial] WHERE report export is in scope, THE System SHALL reuse the existing CSV summary pattern. _Evidence: `Web/Expenses/ExpenseReport.ToCsv` produces a CSV for yearly expense summaries._

### Requirement 15: Verification and acceptance

**User Story:** As the Owner, I want Phase C proven by repeatable tests, so that I can trust the numbers.

#### Acceptance Criteria

1. [Missing] THE System SHALL test the pure calculators (estimate, margin and markup, price proposal, weighted average, net merchandise revenue, contribution, completeness) with xUnit and CsCheck properties at 100 or more iterations.
2. [Missing] THE System SHALL test cost assignment, sale cost snapshot, weighted average under concurrency, return and reversal cost, and each new migration against real SQL Server, and SHALL NOT use EF InMemory as evidence.
3. [Missing] THE System SHALL test master acceptance scenario 8: revising cost and price after a sale leaves historical sale cost and event results unchanged.
4. [Missing] THE System SHALL test master acceptance scenario 10 for Phase C endpoints and fields: Staff cannot obtain unit costs, margins, expenses or profits by endpoint or field.
5. [Missing] THE System SHALL test Owner components with bUnit, and SHALL cover one Owner flow (create and approve estimate; add expense and read the event report) and one Staff negative check with minimal Playwright tests.
6. [Missing] THE System SHALL test a reconciliation property: for any event, the sum of line cost snapshots less reversed cost equals Recognized_COGS in the report.
7. [Missing] THE System SHALL run `dotnet format --verify-no-changes`, a warnings-as-errors build and the test suites before each task is marked complete.

## Status summary

Counts are by status tag in this document. Requirement 14 is optional (OQ-9) and is counted in the totals.

| Status | Acceptance criteria |
|---|---|
| Implemented | 11 |
| Partial | 14 |
| Missing | 87 |
| Total | 112 |

## Conflicts and open questions for review

Each item states both sides with file references. None has a recommended answer. Items marked OPEN need an Owner decision before the dependent tasks start. Dependent requirements and tasks are named.

### Conflicts between the master steering document and the current code or later owner requirements

**C-1. Costing location and navigation.**
Master: Section 8 navigation lists a top-level "Costing (owner)" entry (`Steering/Penguin-Plank-Kiro-Spec.md` line 351).
Code: `Web/Shell/NavigationCatalog.cs` has no Costing section; Wood Types and Recipes are Owner-only tabs under Workshop, Order Planning is its own Owner-only section, and `Web/Pages/Placeholders/Costing.razor` redirects `/costing` to `/workshop/recipes`.
Affects: Requirement 12, task 11.8. Status: OPEN (OQ-10).

**C-2. Wood species versus wood types.**
Master: Section 6 defines `WoodSpecies` as a species reference (walnut, maple, ...) with `VariantWood` and `PieceWood` composition; Section 10 seeds the species list.
Code: A "wood type" is a `WoodSpecies` row with a price and a name that carries species, thickness and grade (`Domain/Catalog/WoodSpecies.cs`, `Application/Costing/WoodTypeService.cs`, `WoodTypeEndpoints.cs`). Recipes link strips to `WoodSpeciesId` (`Domain/Costing/LumberRecipeStrip.cs`). The price is a live value with no history.
Affects: Requirements 1.7, 2.1. Phase C estimates must snapshot wood price because the source has no history. Status: OPEN (whether wood types and species are to be separated later).

**C-3. Material model.**
Master: R06 describes generic material quantities and rates plus consumables and packaging (`CostEstimateLine`).
Code: The implemented material model is the board-foot recipe (parts, strips, grain, waste) in `Domain/Costing/LumberRecipe*.cs`; `CostEstimateLine` is an unused generic quantity and rate line (`Domain/Costing/CostEstimateLine.cs`).
Affects: Requirements 1.1, 2.1. Both can coexist (recipe-derived material lines plus manual lines); the design assumes that. Status: OPEN.

**C-4. Serialized piece cost versus quantity-only tracking.**
Master: R06 says "serialized stock uses assigned piece cost"; R04 and Section 6 keep `ProductPiece` and serialized tracking.
Code: Migration `ConvertToQuantityTracking` made every variant quantity-tracked and deleted all pieces. `docs/shopify-sync.md` states serialized variants are skipped. `CostEstimate.PieceId` remains as an unused column.
Affects: Requirements 1.2, 4. Phase C as drafted costs quantity-tracked stock only. Status: OPEN (OQ-2).

**C-5. Order-linked batches.**
Master: R02 production batches are planned stock production with no order link.
Code: A batch can be created from, and linked to, a Faire, Shopify or Etsy order (`Domain/Production/BatchSourceOrderPolicy.cs`; commits `cf0f1b5`, `57139b9`). Batch output still goes to Workshop stock.
Affects: Requirement 4.1. Cost is assigned to the variant at receipt, not to the order. A per-order or per-batch actual cost would need a different design. Status: OPEN (OQ-15).

**C-6. Shopify stock semantics.**
Master: The stock ledger is the authority and inbound channels are Phase E; CSV is a fallback.
Code: `docs/shopify-sync.md` says Shopify is the source of truth for stock, differences are recorded as corrections ("Shopify sync"), event allocations stay local, and online order lines are not `Sale` rows (assumption A6).
Affects: Requirements 4.8, 7. Stock added by corrections has no cost; online sales have no `Sale` row and so no COGS. Status: OPEN (OQ-5, OQ-14).

**C-7. Single workshop location.**
Master: Section 6 and R04 allow Workshop, event and optional quarantine locations and weighted average "per variant/location".
Code: Commit `78f7727` treats the Workshop as the only stock location for Shopify purposes; event locations still exist for transfers and sales (`EventLocationCodePolicy`, `RecordSaleRequest` doc: stock comes from the Event's Location).
Affects: Requirements 4.4, 4.5. The design keeps cost per variant and location because event locations are still real. Status: not forced; confirm in review.

**C-8. Money rounding.**
Master: "USD amounts round to cents at transaction boundaries"; money stored at `decimal(19,4)`.
Code: `SaleMoneyRounding` rounds to 2 places away from zero and is used for sales. `Domain/Common/MoneyRounding` is documented as the single authoritative policy, rounds to 4 places with banker's rounding, and is unused.
Affects: Requirements 2.6, 5.3, 13.3. Status: OPEN (OQ-3).

**C-9. Staff must never see cost data versus the Staff-visible processing fee.**
Master: Section 3 says Staff must not receive unit costs, margins or private financial reports; Section 14 item 2 asks whether Staff should see any additional financial information.
Code: `SaleResponse.FeeTotal` is deliberately sent to Staff (`StaffFieldExclusionPolicy.StaffVisibleFeeFields`), with a comment that this is an open owner question. Phase B always writes it as zero (V7).
Later owner requirement: Staff must never see cost data. A processing fee is arguably cost data once it is real.
Affects: Requirements 6.5, 11.7. Status: OPEN (OQ-4).

**C-10. Three homes for event money.**
Master: R05 and Section 6 define `EventExpense` rows with receipt media.
Code: `Event.BoothFee` and `ApplicationFee` (Owner-only, `Domain/Markets/Event.cs`), the unused `EventExpense` table, and the Owner's `BusinessExpense` tax-review ledger with its own `ExpenseReceipt` storage and free-text categories (`Domain/Expenses`). The same booth fee can appear in more than one.
Affects: Requirements 5.2, 5.7, 5.8. Status: OPEN (OQ-6, OQ-11).

**C-11. Headline contribution formula versus cost components.**
Master (R05): "Event contribution = net merchandise revenue - recognized cost of goods sold - event expenses - processing fees", and separately "Show cash contribution and contribution after estimated labor separately".
The two sentences do not say whether recognized cost of goods sold in the first formula includes imputed labor and overhead.
Affects: Requirements 7, 9. Status: OPEN (OQ-1).

**C-12. Refunds and tax.**
Master: Net merchandise revenue excludes sales tax and subtracts refunded merchandise.
Code: `SaleReturnLine.RefundAmount` is a free-entered amount, and the reversal amount is `-(GrandTotal - refundedTotal)` and so includes tax (`SaleReversalPolicy.cs`). Merchandise cannot be separated from tax exactly.
Affects: Requirements 7.2, 8.4. Status: OPEN (OQ-12).

**C-13. Business timezone.**
Master: `America/Los_Angeles` business timezone; date-only fields keep their intended local date.
Code: three sources: the constant `LocalDateConverter.BusinessTimeZoneId`, the editable `BusinessSettings.Timezone`, and the per-event `Event.Timezone` (with a selectable list in `Web/Markets/TimezoneOptions.cs`). Sale dates are anchored at the start of a local day.
Affects: Requirement 10.5. Status: OPEN (OQ-13).

**C-14. API path naming.**
Master: Section 7 lists `/cost-estimates`, `/cost-estimates/{id}/approve`, `GET /reports/events` and `/reports/events/{id}`.
Code: Existing costing endpoints live under `/api/v1/costing/...`; no `/reports` group exists.
Affects: Design API section. The design uses `/api/v1/costing/estimates` and `/api/v1/reports/events`. Status: OPEN (minor; confirm in review).

**C-15. Who closes an event versus "review contribution".**
Master: Market workflow ends "close -> review contribution".
Code: Staff can close an event with no nonzero variance (`CloseEventUseCase`), and Staff must not see contribution.
Affects: Requirement 11.8. Status: not forced; the spec makes the review step Owner-only.

**C-16. Phase C scope in the master plan versus this spec.**
Master: C4 is "Add catalog/opening-stock/sales imports and report exports"; the catalog import is complete as a separate spec; opening-stock and sales imports are not implemented (searched: one mention of opening stock in the catalog import requirements).
This spec: covers R05 and R06 only, plus report export as optional.
Status: OPEN (OQ-9).

### Open questions

- **OQ-1 (OPEN).** Which cost basis is the headline contribution: total recognized cost (cash, labor and overhead), or cash cost only? Does Allocated_Overhead belong in either? How is event labor (work hours times labor rate) combined? Blocks 7.1, 9.1, 9.4, 9.5.
- **OQ-2 (OPEN).** Is piece-level (serialized) cost and tracking coming back? If yes, estimates may need piece scope and piece cost. Blocks 1.2 and any piece cost rule.
- **OQ-3 (OPEN).** Which rounding policy is authoritative: cents away from zero (`SaleMoneyRounding`), four places banker's (`MoneyRounding`), or a split (unit costs at four places, totals at cents)? Blocks 2.6, 5.3, 13.3 and calculator tests.
- **OQ-4 (OPEN).** How are processing fees captured: entered per sale (by Staff or Owner), a per-channel and per-payment-method fee profile applied automatically, or only as an event expense row? Does Staff see `FeeTotal`? Blocks 3.3, 6.5, 7.6, 11.7.
- **OQ-5 (OPEN).** What cost do units added by Shopify sync corrections or an opening-stock count carry: unknown, the current weighted average, or an Owner-entered cost? Blocks 4.8.
- **OQ-6 (OPEN).** Where do event expense receipts live: the existing `ExpenseReceipt` store, the `MediaAsset` store named in the master spec, or neither in Phase C? Blocks 5.7.
- **OQ-7 (OPEN).** Should existing Phase B sales with `NULL` cost be completable by an explicit audited Owner action (which edits a posted sale's snapshot), or stay unknown permanently? Master: "Owner cost adjustments ... must not rewrite posted sales." Blocks 6.8.
- **OQ-8 (OPEN).** What makes expense data "complete" for the Provisional label: an explicit Owner confirmation per event, required categories, or the event being Closed plus a waiting period? Blocks 7.4.
- **OQ-9 (OPEN).** Are report exports and the opening-stock and external-sales imports of master item C4 part of this Phase C, a later phase, or dropped? Blocks Requirement 14.
- **OQ-10 (OPEN).** Where do the new Owner screens live: a new top-level Costing section as in the master, or under Workshop, Events and Settings as the current navigation does? Blocks task 11.8 routes.
- **OQ-11 (OPEN).** Is `Event.BoothFee` and `ApplicationFee` the source for booth cost, an `EventExpense` row, or both with a rule? Blocks 5.8.
- **OQ-12 (OPEN).** Should returns record the merchandise and tax portions of a refund (new columns), should the System derive them proportionally, or should net revenue accept the inexactness? Blocks 7.2, 8.2, 8.4.
- **OQ-13 (OPEN).** Which timezone defines the "day" of an event report filter: the business timezone, `BusinessSettings.Timezone`, or the event's own `Timezone`? Blocks 10.5.
- **OQ-14 (OPEN).** Does Phase C need profitability for online and wholesale orders (Faire, Etsy, Shopify), which are not `Sale` rows? R05 is event-only, so the draft excludes them.
- **OQ-15 (OPEN).** For batches linked to an order, should actual batch cost (materials actually used) be supported at completion, or only the approved estimate? Blocks the actual-cost path of 4.1.
- **OQ-16 (OPEN).** Should the Phase C commands require `Idempotency-Key` for all creates and approvals (A7), or only for those that change stock or posted money?
