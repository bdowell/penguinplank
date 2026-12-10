# Design Document

## Overview

This design implements the Phase C requirements (`requirements.md` in this folder): versioned costing, cost assignment to stock, sale cost snapshots, event expenses, event contribution reports, and the Owner-only UI and API around them. It is a draft for owner review. Decisions that depend on an open question (OQ-n in `requirements.md`) are written as a named policy value or a clearly marked default, so a different answer changes one policy and not the structure.

### Phase C objectives (R05, R06, Owner part of R09; plan items C1 to C3, optional C4 export)

- Cost estimates with versions and approval, built from the existing lumber recipes and wood prices plus manual lines (R06).
- Cost carried on stock as weighted-average cost with an explicit unknown state, and a cost snapshot on every sale line (R06, R05).
- Event expenses, a financial profile per event, and a pure contribution calculation with Incomplete and Provisional labels (R05).
- Owner-only API, UI, dashboard panels and (optionally) CSV export, with historical-cost and Staff-exclusion tests (C3).

### What is implemented versus what Phase C adds

| Area | Already present (reuse) | Phase C adds |
|---|---|---|
| Lumber costing | `Domain/Costing/LumberEstimator`, `LumberPlanCalculator`, `LumberRecipe*`, `LumberRecipePolicy`; `Application/Costing/LumberRecipeService`, `LumberPlanService`, `LumberOrderEstimator`, `WoodTypeService`; `IWoodPriceReader` / `EfWoodPriceReader`; `WoodSpecies.PricePerBoardFoot` | Per-unit material cost from a recipe, with price snapshot |
| Estimate tables | `CostEstimate`, `CostEstimateLine` entities, configurations, tables (designed-only) | Columns, foreign keys, indexes, use cases, API, UI |
| Settings | `BusinessSettings.DefaultLaborRate`, `DefaultOverheadRate`, `DefaultRecipeWastePercent`, `Currency`, `Timezone` | Read by estimate defaults |
| Stock ledger | `InventoryMovement`, `InventoryMovementLine.CarriedCost`, `InventoryBalance.UnitCost/TotalCost`, `EfStockCommandService`, `IStockCommandService` | Nullable carried cost, cost components, weighted average, cost-aware receive, sale, return, transfer |
| Production | `CompleteBatchUseCase`, `IBatchCompletionStore`, `EfBatchCompletionStore` | Cost assignment at receipt |
| Sales | `Sale`, `SaleLine`, `SaleTotalsCalculator`, `SaleMoneyRounding`, `RecordSaleUseCase`, `EfSaleStore`, return and reversal use cases and stores | Cost and fee snapshots, return and reversal cost |
| Events | `Event`, `EventStatus`, `CloseEventUseCase`, reconciliation view and endpoints | `EventFinancialProfile`, event expenses, report |
| Expenses | `BusinessExpense`, `ExpenseService`, `ReceiptService`, `ExpenseReport` (separate tax-review ledger) | Not changed; pattern reuse only |
| Authorization | `OwnerOnly` policy, `StaffFieldExclusionPolicy`, `OwnerOnly<T>`, contract guard tests | New fields registered, new Owner-only groups |
| Web | `Pages/Costing/*`, `ICostingApiClient`, `NavigationCatalog`, `MarketCommandSession` patterns, event pages | New pages and components |

### Non-goals

Serialized piece cost (OQ-2), online and wholesale order profitability (OQ-14), import of opening stock or external sales (OQ-9), accounting ledger, tax valuation, and any change to Phase B stock invariants.

## Architecture

Browser -> HTTPS JSON API -> Application use cases -> Domain pure functions and Infrastructure stores -> EF Core -> SQL Server. The browser never touches the database. The existing module layout is kept. No new project is added.

### New and changed types by layer

**Domain (`PenguinPlank.Domain`)**, pure, no I/O:

| Type | Folder | Purpose |
|---|---|---|
| `CostComponents` (record) | `Costing` | `Cash`, `ImputedLabor`, `AllocatedOverhead`, `Total`. All `decimal`. |
| `CostEstimateCalculator` | `Costing` | Explicit inputs to `Result<CostEstimateResult>`: material lines, waste percent, consumables, packaging, labor minutes and rate, overhead. Returns components, per-line costs, total, `IsComplete`, and the list of missing inputs. |
| `MaterialCostFromRecipe` | `Costing` | Pure mapping from `LumberRequirement` values (existing `LumberEstimator`) divided by quantity to material lines. |
| `MarginMarkupCalculator` | `Costing` | `Margin(price, cost)` and `Markup(price, cost)` returning `decimal?` (`null` when the denominator is zero or either input is unknown). |
| `PriceProposalCalculator` | `Costing` | Inputs: cost, target margin or markup, channel fee percent and fixed amount, case pack, rounding policy. Output: price, assumptions record, case total, minimum-met flag. |
| `WeightedAverageCostCalculator` | `Costing` | Inputs: current `CostedBalance` (quantity, costed quantity, `CostComponents` totals) and a movement (quantity, optional unit `CostComponents`). Output: next `CostedBalance`. Units with unknown cost increase quantity but not costed quantity. |
| `SaleCostSnapshotPolicy` | `Costing` | Given a balance and a sold quantity, returns the unit `CostComponents` or `Unknown`, per the mixed-cost rule (requirement 6.7). |
| `ReturnCostPolicy` | `Sales` | Given original sale line cost and disposition, returns the cost to restore and the cost to recognize as loss, per the loss treatment chosen in OQ-1 and OQ-12. |
| `EventContributionCalculator` | `Sales` | The standards example: `Calculate(netMerchandiseRevenue, recognizedCostOfGoodsSold, eventExpenses, processingFees)`. |
| `NetMerchandiseRevenueCalculator` | `Sales` | Sale lines, return lines and reversal rows to revenue excluding tax, less discounts, refunds and reversals. |
| `EventProfitabilityCalculator` | `Sales` | Aggregates `EventProfitabilityInputs` (sales facts, expense facts, profile) into `EventProfitabilityResult` using the calculators above. |
| `ProfitabilityCompletenessEvaluator` | `Sales` | Returns `Incomplete` and `Provisional` flags and their reasons. |
| `ContributionPerHourCalculator` | `Sales` | `decimal?`, `null` when hours are zero or unknown. |
| `MoneyRoundingPolicy` | `Common` | Chosen under OQ-3. All new code calls one entry point. Existing `SaleMoneyRounding` and `MoneyRounding` are consolidated only if OQ-3 requires; otherwise they stay and the new one delegates. |
| `EventExpensePolicy` | `Sales` | Validates category, amount, date, currency; rejects double-counted fees and booth fees (OQ-4, OQ-11). |
| `CostEstimateStatePolicy` | `Costing` | Legal transitions Draft -> Approved -> Superseded; immutability rules; version number rule. |

All of these take explicit inputs and read no clock, database or configuration. Time-dependent behavior (approval instant, expense date defaults) is passed in by the use case from `TimeProvider`.

**Application (`PenguinPlank.Application`)**, orchestration and boundaries:

| Type | Folder | Purpose |
|---|---|---|
| `CreateCostEstimateUseCase`, `ReviseCostEstimateUseCase`, `UpdateCostEstimateDraftUseCase`, `ApproveCostEstimateUseCase`, `CalculateCostEstimateUseCase` | `Costing` | Owner commands and the no-persistence calculation preview |
| `ICostEstimateStore`, `ICostEstimateReader` | `Costing` | Persistence boundaries |
| `IEstimateInputReader` | `Costing` | Reads recipes (reuse `LumberRecipeService` data) and wood prices (reuse `IWoodPriceReader`) as plain values |
| `ProposePriceUseCase`, `ApplyPriceUseCase` | `Costing` | Price proposal (pure call) and audited apply |
| `AdjustStockCostUseCase` | `Costing` | Owner cost adjustment on a balance |
| `GetCostingGapsUseCase`, `ICostingGapReader` | `Costing` | Variants with unknown cost or no approved estimate |
| `ICostAssignmentSource` | `Costing` | Gives the receipt flow the approved estimate snapshot for a variant (or none) |
| `RecordEventExpenseUseCase`, `UpdateEventExpenseUseCase`, `VoidEventExpenseUseCase`, `ListEventExpensesUseCase`, `IEventExpenseStore` | `Sales` (matches `EventExpense` in `Domain.Sales`) | Event expense commands |
| `UpdateEventFinancialProfileUseCase`, `IEventFinancialProfileStore` | `Sales` | Work hours, fee basis, expenses-complete confirmation |
| `GetEventProfitabilityUseCase`, `ListEventProfitabilityUseCase`, `IEventProfitabilityReader` | `Reports` (new folder) | Report assembly. The reader returns plain facts; the calculators decide. |
| `ExportEventProfitabilityUseCase` | `Reports` | Optional CSV (OQ-9) |
| Changes to `ReceiveStockRequest`, `StockLineRequest`, `SaleMovementRequest`, `ReturnMovementRequest`, `TransferStockRequest` | `Inventory` | Optional `CostComponents? UnitCost` and `CostSource` on receipt and return lines; sale and transfer take cost from the balance |
| Change to `CompleteBatchUseCase` | `Production` | Looks up the approved snapshot through `ICostAssignmentSource` and passes it to `ReceiveAsync` |
| Change to `RecordSaleUseCase` / `NewSaleRecord` | `Sales` | Receives per-line cost snapshots from the movement result |

Every command takes `ActorContext` and `CancellationToken`, uses `ITransactionRunner` where more than one write is involved, and uses `IdempotencyPipeline` per A7. Time comes from an injected `TimeProvider`. No use case reads `HttpContext`.

**Infrastructure (`PenguinPlank.Infrastructure`)**: `EfCostEstimateStore/Reader`, `EfEventExpenseStore`, `EfEventFinancialProfileStore`, `EfEventProfitabilityReader` (set-based queries returning DTO facts; no `IQueryable` leaks), `EfCostingGapReader`, new entity configurations, and changes to `EfStockCommandService`, `EfSaleStore`, `EfSaleReturnStore`, `EfSaleReversalStore`, `EfBatchCompletionStore`.

**Api**: new endpoint classes `CostEstimateEndpoints`, `PricingEndpoints`, `CostAdjustmentEndpoints`, `EventExpenseEndpoints`, `EventProfitabilityEndpoints`, and contract mappers that fill Owner-only fields through `StaffFieldExclusionPolicy`/`OwnerOnly<T>`. Registered in a `CostingServiceCollectionExtensions` and `ReportsServiceCollectionExtensions` composition (matching `MarketsServiceCollectionExtensions`).

**Contracts**: `Contracts/Costing/CostEstimateContracts.cs`, `PricingContracts.cs`, `Contracts/Sales/EventExpenseContracts.cs`, `EventFinancialProfileContracts.cs`, `Contracts/Reports/EventProfitabilityContracts.cs`. No persistence types.

**Web**: `ICostingApiClient` extended, new `IReportsApiClient`, `IEventExpenseApiClient`, view-model and draft types under `Web/Costing`, `Web/Markets`, `Web/Reports`, and Razor pages listed under "Browser design".

## Data Models

Conventions are those of Phase A and B: `uniqueidentifier` ids, `VersionedEntity` rowversion on mutable aggregates, `decimal(19,4)` money, `decimal(19,6)` rates, `decimal(12,4)` hours and dimensions, `datetimeoffset` timestamps, model-wide `DeleteBehavior.Restrict`, no deletion of ledger, sale, costing or production history. All changes are additive migrations run in the order below. Each migration is tested against real SQL Server with data in the old shape (Phase B shape) to prove it applies.

### Migration 1: `AddCostEstimateDetail` (requirements 1, 2, 13.4)

`CostEstimates` (existing columns kept: `Version`, `VariantId`, `PieceId`, `LaborCost`, `WasteCost`, `OverheadCost`, `TotalCost`, `IsApproved`):

| Column | Type | Notes |
|---|---|---|
| `Status` | `nvarchar(16)` not null | `Draft`, `Approved`, `Superseded`. Check constraint. Backfill: `IsApproved = 1` -> `Approved`, else `Draft`. `IsApproved` stays as a computed mirror or is retained and kept consistent. |
| `MaterialCost`, `ConsumablesCost`, `PackagingCost` | `decimal(19,4)` not null default 0 | Cash components. Together with Waste they form Cash. |
| `LaborMinutes` | `decimal(12,4)` not null default 0 | |
| `LaborRate` | `decimal(19,6)` not null default 0 | USD per hour; default from `BusinessSettings.DefaultLaborRate` at creation, then stored. |
| `OverheadRate` | `decimal(19,6)` null | Stored when overhead is rate-based. |
| `WastePercent` | `decimal(19,6)` not null default 0 | |
| `IsComplete` | `bit` not null | False when any material price is unknown. |
| `ApprovedByUserId`, `ApprovedAtUtc` | `uniqueidentifier` null, `datetimeoffset` null | |
| `SupersedesEstimateId` | `uniqueidentifier` null, FK to `CostEstimates` | Version chain. |
| `Notes` | `nvarchar(1000)` null | |
| `InputSnapshotJson` | `nvarchar(max)` not null | The wood prices, board feet, rates used. Serialization is versioned. |

Constraints and indexes: FK `VariantId` -> `ProductVariants` (restrict). Unique `(VariantId, Version)`. Filtered unique index on `(VariantId)` where `Status = 'Approved'` (requirement 1.5). Check `Version >= 1`. `PieceId` stays nullable and unused (OQ-2).

`CostEstimateLines`: add `LineKind nvarchar(16)` (`Material`, `Consumable`, `Packaging`, `Labor`, `Overhead`; check constraint), `WoodSpeciesId uniqueidentifier null` (FK, restrict) for recipe-derived lines, `Unit nvarchar(32) null`, `SortOrder int`. Existing `Quantity` (fractional), `Rate`, `LineCost` kept. Lines of an approved estimate are never edited (enforced by `CostEstimateStatePolicy`; no database trigger).

### Migration 2: `AddStockCostTracking` (requirements 4, 13.5)

- `InventoryMovementLines.CarriedCost`: change to nullable and **add** `CashUnitCost`, `LaborUnitCost`, `OverheadUnitCost` (`decimal(19,4)` null) and `CostSource nvarchar(24)` null (`ApprovedEstimate`, `ActualCost`, `OwnerAdjustment`, `CarriedFromTransfer`, `RestoredFromSale`, `Unknown`) and `CostEstimateId` null (FK, restrict). Data step: every existing row with `CarriedCost = 0` gets `CarriedCost = NULL` and `CostSource = 'Unknown'`. The migration first counts non-zero rows and throws if any exist (A2 is verified at apply time, not assumed), as `ConvertToQuantityTracking` did.
- `InventoryBalances`: `UnitCost` becomes nullable; add `CostedQuantity int not null default 0`, `CashTotalCost`, `LaborTotalCost`, `OverheadTotalCost` (`decimal(19,4)` not null default 0). `TotalCost` stays and equals the sum of the three. Check `CostedQuantity BETWEEN 0 AND Quantity`. Data step: all `UnitCost` -> `NULL`, `TotalCost` stays 0, `CostedQuantity` 0.
- `UnitCost` is derived (`TotalCost / CostedQuantity`) and stored for read speed; it is `NULL` when `CostedQuantity = 0`.
- The raw SQL in `EfStockCommandService` (balance upsert at ~495-515) is replaced by a cost-aware upsert that keeps quantity, `CostedQuantity` and the three totals consistent under `UPDLOCK, SERIALIZABLE` as it does today for quantity.
- The weighted average is per `(VariantId, LocationId)`. Transfers move proportional cost: unit cost of the source balance times quantity, and move costed and uncosted units proportionally (rule recorded in `WeightedAverageCostCalculator`).

### Migration 3: `AddSaleCostSnapshots` (requirements 6, 8)

- `SaleLines`: add `CashUnitCost`, `LaborUnitCost`, `OverheadUnitCost` (`decimal(19,4)` null), `CostSource nvarchar(24)` null, `CostEstimateId` null (FK). `SaleLines.CostSnapshot` stays and holds the unit total (`NULL` when unknown). A check constraint requires `CostSnapshot IS NULL` or equals the sum of the three components (null-safe). `SaleLines.VariantId` gets a FK to `ProductVariants` if not present (verify in the migration scaffold; not verified in code).
- `Sales.CostSnapshot` stays and holds the header total (sum of unit cost times quantity, `NULL` if any line is unknown). `Sales.FeeTotal` is unchanged in shape; its source depends on OQ-4.
- `SaleReturnLines`: add `MerchandiseRefund` and `TaxRefund` (`decimal(19,4)` null) if OQ-12 chooses recorded split, `RestoredUnitCost` (`decimal(19,4)` null), `LossCost` (`decimal(19,4)` null). Existing rows keep `NULL`.
- Existing sales rows are not updated (A3, OQ-7).

### Migration 4: `AddEventExpensesAndProfile` (requirements 5, 9)

`EventExpenses` (existing: `EventId`, `Category`, `Amount`, `ReceiptMediaId`, `WorkHours`): add FK `EventId` -> `Events` (restrict), `ExpenseDate date not null`, `CategoryId` FK to new `EventExpenseCategories` (see below) or keep `Category` text normalized to the category name (decision below), `Description nvarchar(500) null`, `Currency char(3) not null default 'USD'` with check `= 'USD'`, `IsVoided bit not null default 0`, `VoidReason nvarchar(500) null`, `VoidedAtUtc`, `VoidedByUserId`. Check `Amount >= 0`. Index `(EventId, IsVoided)`. Existing `WorkHours` per row is kept but not used for the event total (the profile holds event hours).

`EventExpenseCategories`: `Id`, `Name nvarchar(64)` unique, `IsActive`, `SortOrder`, `Kind nvarchar(24)` (`Standard`, `ProcessingFee`, `BoothFee`) used by the double-count rules. Seeded: Booth fee, Mileage or transport, Parking, Lodging, Processing fee, Other. Owner-editable; a category used by an expense is archived, not deleted.

`EventFinancialProfiles` (one row per event, unique `EventId`, FK restrict, `VersionedEntity`): `WorkHours decimal(12,4) null`, `LaborRateOverride decimal(19,6) null`, `ProcessingFeeBasis nvarchar(16) not null default 'Unset'` (`Unset`, `SaleFees`, `ExpenseRows`; OQ-4), `ExpensesConfirmedComplete bit not null default 0`, `ExpensesConfirmedAtUtc`, `ExpensesConfirmedByUserId`. The profile is a separate Owner-only table so `EventResponse` and `Event` reads for Staff are unchanged and no Staff projection can leak work hours or confirmation state.

Receipts: kept as `ReceiptMediaId` scalar until OQ-6 is answered; if the existing `ExpenseReceipt` store is chosen, a nullable `EventExpenseId` FK is added to a receipt link table (not designed further here).

### Migration 5 (optional, OQ-4): `AddChannelFeeProfiles`

`ChannelFeeProfiles`: `Id`, `Channel`, `PaymentMethod null`, `PercentRate decimal(19,6)`, `FixedAmount decimal(19,4)`, `IsActive`, effective dates. Used by `PriceProposalCalculator` and, if OQ-4 chooses automatic fees, by the sale use case.

### Entity relationships (Phase C additions)

```
ProductVariant 1--* CostEstimate 1--* CostEstimateLine
CostEstimate 0..1--1 CostEstimate (SupersedesEstimateId)
WoodSpecies 0..1--* CostEstimateLine
Event 1--* EventExpense *--1 EventExpenseCategory
Event 1--0..1 EventFinancialProfile
InventoryBalance (variant, location) -- cost totals, CostedQuantity
InventoryMovementLine *--0..1 CostEstimate
SaleLine *--0..1 CostEstimate
SaleReturnLine -- RestoredUnitCost, LossCost
```

### Rounding and currency policy

- USD only. Reject any other currency in Phase C requests (requirement 13.7).
- Stored values are `decimal(19,4)`. Rounding happens at the boundary where a value is finalized: estimate component totals when saved, unit cost when assigned to a receipt, line cost snapshot when a sale posts, expense amount when entered, report totals when assembled.
- One entry point, `MoneyRoundingPolicy`, with scale and mode set by OQ-3. Until OQ-3 is answered the calculators take the policy as a parameter and tests use both candidate policies.
- No rounding inside a calculation; only on the result (matches `LumberEstimator`'s "without intermediate rounding" contract).
- Unit cost times quantity rounds once per sale line. Header totals are sums of rounded line values (the pattern `SaleTotalsCalculator` uses), so reports always add up.

### Snapshot rules

1. A receipt assigns the unit cost components, `CostSource` and `CostEstimateId` to the movement line at the moment of receipt. They are never edited.
2. A sale line copies the unit cost components of the balance at the moment the sale posts, inside the sale transaction, with the movement. It never reads an estimate afterwards.
3. A Restock return copies the original sale line's unit cost to the movement line (`CostSource = RestoredFromSale`) and into `SaleReturnLines.RestoredUnitCost`. Quarantine and Scrap set `LossCost` per the loss treatment decision.
4. A reversal restores cost for the unreturned quantity only, and records the cost reversal on the reversal sale row's lines.
5. Owner cost adjustments write a new movement-style record with `CostSource = OwnerAdjustment` and a reason, and re-average the balance. They never touch a sale.

## Components and Interfaces

### Key signatures (illustrative; final names follow coding standards section 4)

```csharp
public static class EventContributionCalculator
{
    public static decimal Calculate(
        decimal netMerchandiseRevenue,
        decimal recognizedCostOfGoodsSold,
        decimal eventExpenses,
        decimal processingFees);
}

public sealed record EventProfitabilityResult(
    int UnitsSold,
    decimal NetMerchandiseRevenue,
    decimal RecognizedCostOfGoodsSold,        // known lines only when Incomplete
    int UnknownCostLineCount,
    decimal EventExpenses,
    decimal ProcessingFees,
    decimal Contribution,
    decimal? CashContribution,
    decimal? ContributionAfterLabor,
    decimal? ContributionPerHour,
    bool IsIncomplete,
    bool IsProvisional,
    IReadOnlyList<string> Reasons);

public static class EventProfitabilityCalculator
{
    public static EventProfitabilityResult Calculate(
        EventProfitabilityInputs inputs,
        MoneyRoundingPolicy rounding);
}

public static class WeightedAverageCostCalculator
{
    public static Result<CostedBalance> Receive(CostedBalance current, int quantity, CostComponents? unitCost);
    public static Result<CostedBalance> Issue(CostedBalance current, int quantity);
}

public static class MarginMarkupCalculator
{
    public static decimal? Margin(decimal? price, decimal? cost);
    public static decimal? Markup(decimal? price, decimal? cost);
}
```

`EventProfitabilityInputs` carries per-line facts (variant, quantity, unit price, line discount, line tax, optional unit cost components, reversal flag), return facts (quantity, merchandise refund, disposition, restored cost, loss cost), expense facts (category kind, amount, voided flag), sale fee total, profile (work hours, labor rate, fee basis, confirmation), and the event status. It contains no entities. When `IsIncomplete` is true, `Contribution` is still computed from known cost and shown with the label; the UI never shows it unlabelled.

### Event contribution rules (the calculator's contract)

1. `Net merchandise revenue = sum over sale lines (round(unit price x quantity) - line discount)`, excluding tax, minus merchandise refunds on returns, minus merchandise portion of reversals. Reversal rows enter as negative.
2. `Recognized COGS = sum of line unit cost x quantity` over sold lines with known cost, minus restored cost on Restock returns, minus cost reversed by reversals. Lines with unknown cost add to `UnknownCostLineCount` and set `IsIncomplete`.
3. `Processing fees` come from the basis in the profile: `SaleFees` sums `Sale.FeeTotal`; `ExpenseRows` sums expense rows of kind `ProcessingFee`; `Unset` with both present sets Provisional plus a double-count reason; `Unset` with one source present uses that source and sets Provisional. Never both.
4. `Event expenses` sum non-voided rows excluding kind `ProcessingFee` (counted once under fees).
5. `Contribution = EventContributionCalculator.Calculate(...)`.
6. `CashContribution` and `ContributionAfterLabor` follow OQ-1. Default for drafting only: cash contribution excludes `ImputedLabor` and `AllocatedOverhead` from COGS; contribution after labor subtracts `ImputedLabor` (from snapshots) and, when a work-hours figure and labor rate exist, event labor (hours x labor rate); overhead is shown separately.
7. `ContributionPerHour = Contribution / WorkHours` only when `WorkHours > 0`.
8. `IsProvisional` when `ExpensesConfirmedComplete` is false (default for OQ-8), when the event is not Closed, or when the double-count rule fires.

### Stock cost sequencing

- **Receive (batch completion):** `CompleteBatchUseCase` -> `ICostAssignmentSource.GetAsync(variantId)` returns the approved estimate snapshot as `CostComponents` plus `CostEstimateId`, or `null` -> `IStockCommandService.ReceiveAsync` with per-line `UnitCost` -> `EfStockCommandService` writes the movement line with components and updates the balance with `WeightedAverageCostCalculator` semantics under the existing lock. All inside the existing completion transaction. A missing estimate records `Unknown` and the completion succeeds (no new failure mode for the workshop).
- **Sale:** `RecordSaleMovementAsync` returns, per line, the unit `CostComponents` taken from the source balance in the same locked statement that decrements it. `EfSaleStore` stores them on `SaleLine` and computes the header total. A `NULL` result stays `NULL`.
- **Transfer:** the destination balance receives `quantity` units at the source's unit cost, merged by `WeightedAverageCostCalculator`. Unknown units transfer as unknown.
- **Return (Restock):** units re-enter the balance at the original sale line cost; Quarantine units go to the Quarantine location at the original cost, outside the saleable balance; Scrap writes `LossCost` and no stock.
- **Correction/Shopify sync:** increases carry Unknown unless the Owner supplies a cost (OQ-5).

### Idempotency and concurrency reuse

- Estimate create, revise, approve, price apply, cost adjustment, expense create and void, profile update: `Idempotency-Key` required (A7, OQ-16) using `IdempotencyPipeline` with a stable payload hash.
- Edits use `If-Match` and the `IConcurrentUpdateExecutor` pattern. Approving an estimate re-reads the variant's current approved row inside the transaction and relies on the filtered unique index as the final guard; a violation maps to a business conflict, not a 500.
- Stock cost updates stay inside the existing `UPDLOCK, SERIALIZABLE` balance statement so two concurrent receipts or sales cannot interleave quantity and cost.

### Authorization reuse

All new endpoint groups use `RequireAuthorization(AuthorizationPolicyNames.OwnerOnly)`. New response fields are named so `StaffFieldExclusionPolicy.IsOwnerOnlyFieldName` flags them, and `StaffFieldExclusionPropertyTests` is extended to walk the new Contracts namespaces. The report and expense contracts exist only on Owner-only endpoints, so no Staff contract carries a cost word. `SaleResponse.FeeTotal` visibility follows OQ-4.

## API Design

New endpoints under `/api/v1`. All are Owner-only unless noted. Errors use ProblemDetails with stable business error codes. Mutating commands take `Idempotency-Key`; edits take `If-Match`; GET responses carry `ETag`. Paging uses the existing convention (default 50, max 200, total count).

| Area | Method and route | Purpose |
|---|---|---|
| Estimates | `GET /costing/estimates?variantId=&status=&page=` | List with filters |
| | `GET /costing/estimates/{id}` | One estimate with lines and input snapshot |
| | `GET /costing/variants/{variantId}/estimates` | Version history |
| | `POST /costing/estimates` | Create draft (201 + Location) |
| | `PUT /costing/estimates/{id}` | Edit draft (If-Match) |
| | `POST /costing/estimates/{id}/revise` | New draft version from an approved or superseded one |
| | `POST /costing/estimates/{id}/approve` | Approve, supersede prior |
| | `POST /costing/estimates/calculate` | Pure preview; no persistence |
| Pricing | `POST /costing/pricing/proposal` | Pure proposal and margin/markup |
| | `POST /costing/pricing/apply` | Audited variant price edit |
| Cost control | `POST /costing/cost-adjustments` | Owner cost adjustment on a balance |
| | `GET /costing/gaps` | Variants with unknown cost or no approved estimate |
| Fee profiles (optional, OQ-4) | `GET/POST/PUT /costing/channel-fees` | Reference list |
| Expense categories | `GET/POST/PUT /events/expense-categories` | Reference list |
| Event expenses | `GET /events/{id}/expenses` | List non-voided and voided |
| | `POST /events/{id}/expenses` | Create |
| | `PUT /events/{id}/expenses/{expenseId}` | Edit (If-Match) |
| | `POST /events/{id}/expenses/{expenseId}/void` | Void with reason |
| Financial profile | `GET /events/{id}/financial-profile`, `PUT` (If-Match) | Work hours, fee basis, confirmation |
| Reports | `GET /reports/events?from=&to=&status=&sort=&page=` | Comparison list |
| | `GET /reports/events/{id}` | One event, with sales by product, expenses by category |
| | `GET /reports/events/export` (optional, OQ-9) | CSV, Owner only |
| Dashboard | `GET /dashboard` (existing) | Owner response adds `EventContribution` and `CostingGaps` panels; Staff response is unchanged |

Changes to existing endpoints:

- `POST /sales`: unchanged request unless OQ-4 chooses per-sale fee entry (then an optional `ProcessingFee` field, Owner-only to set). Response `SaleResponse.CostSnapshot` and `SaleLineResponse.CostSnapshot` now carry values for Owner (still `null` for Staff).
- `POST /sales/{id}/returns`: request gains the merchandise and tax split fields if OQ-12 chooses recorded split.
- `GET /inventory/balances` and `/movements`: Owner responses gain the cost component fields; Staff responses stay `null`/omitted.
- OpenAPI documents verbs, DTOs, permissions, errors and examples for every route above.

Error codes added to `ErrorCode` and `ErrorCodeHttpMapping` (names are proposals): `EstimateNotEditable` (409), `EstimateAlreadyApproved` (409), `EstimateIncomplete` (409, approve with unknown material price unless the Owner marks it explicitly accepted; see task 4.3), `ExpenseVoided` (409), `FeeDoubleCounted` (409), `CurrencyNotSupported` (400), `CostAdjustmentReasonRequired` (400).

## Browser design

All pages are Owner-only (page-level `Session.IsOwner` check plus API enforcement). Staff do not see navigation entries. Route and nav placement depend on OQ-10; the table uses current-navigation placement.

| Page / component | Route (proposed) | Notes |
|---|---|---|
| Cost estimates list | `/workshop/costing` | Variants with cost state chips, search, filter. Reuses `VariantPicker.razor`. |
| Estimate editor | `/workshop/costing/{variantId}` | Lines, recipe-derived material, waste, labor, packaging, overhead; margin and markup; version history; approve and revise; stale-edit prompt |
| Pricing panel | in the editor | Margin vs markup, proposals with assumptions and case-pack check |
| Costing gaps | `/workshop/costing/gaps` | Stock with unknown cost, variants without an approved estimate |
| Event expenses section | in `EventDetails.razor` | Add, edit, void, receipt, category list |
| Event financial profile | in the event expenses section | Work hours, fee basis, "expenses complete" confirmation |
| Event profitability | `/events/{id}/profitability` | Result, completeness labels, "Operational estimate, not accounting net profit" label, sales by product, expenses |
| Event comparison | `/reports/events` | Sortable list, filters, no-sales label, optional CSV |
| Dashboard panels | `/` | Owner-only event contribution and costing gaps |

Rules: narrow widths use cards with `data-label` rows (the existing pattern in `StockBalancesView.razor`); keyboard and accessible labels; a command never shows success before the API confirms; connection loss shows an unsaved state with retry; no mutation is queued offline. State and parsing live in testable classes (for example `EstimateDraft`, `ExpenseDraft`, `ProfitabilityView`) so component tests stay thin, matching `SaleDraft` and `ReconciliationView`.

## Correctness Properties

Each property is a CsCheck test of 100 or more iterations tagged `Feature: penguin-plank-phase-c, Property {n}: {text}`, over pure types unless noted.

1. Margin and markup are `null` when the denominator is zero or an input is unknown, and otherwise equal (price - cost) / price and (price - cost) / cost exactly.
2. `CostEstimateCalculator` total equals the sum of component totals, which equal the sum of rounded line costs, for any valid input.
3. A missing material price makes the estimate incomplete and never contributes zero cost to the total.
4. Estimate versions: a revision of any estimate yields version = previous + 1 and leaves every earlier version's values unchanged. (integration)
5. At most one approved estimate per variant after any sequence of approvals, including concurrent ones. (integration, real SQL Server)
6. An approved or superseded estimate rejects every edit.
7. A saved estimate does not change when wood prices or default rates change afterward. (integration)
8. Price proposal: the proposed price, after channel fee and rounding, meets the target margin or markup within one rounding unit, and a case pack minimum flag is true exactly when the case total is below the minimum.
9. Weighted average: for any sequence of receipts and issues, `TotalCost` equals the sum of receipt cost minus issued cost, `CostedQuantity <= Quantity`, and unit cost equals `TotalCost / CostedQuantity` when `CostedQuantity > 0`, else `null`.
10. Units with unknown cost never change the weighted average of the known-cost units.
11. Transfer preserves total quantity and total cost across locations.
12. Receiving with no cost never stores a zero cost (the stored value is `NULL`).
13. A sale line's cost snapshot equals the balance unit cost at the instant of the sale, and a later receipt, adjustment or estimate revision never changes it. (integration)
14. A sale at a balance with any unknown-cost units drawn has `NULL` line cost under the mixed-cost rule.
15. Concurrent sales and receipts on one balance leave quantity, `CostedQuantity` and cost totals consistent with the ledger. (integration)
16. Net merchandise revenue excludes tax for any sale, discount, refund and reversal combination, and adding a tax amount to a sale does not change it.
17. Restock return cost restoration plus the cost reversed by reversal never exceeds the original recognized cost for any sale line.
18. Event contribution equals revenue - COGS - expenses - fees for any inputs (the standards example), and is order-independent over lines.
19. A processing fee is counted exactly once for any combination of sale fees and expense rows, and a double-count sets Provisional.
20. Voided expenses never affect totals.
21. `IsIncomplete` is true exactly when at least one sold line has unknown cost; `IsProvisional` is true exactly under the rules in "Event contribution rules".
22. Contribution per hour is `null` for zero or missing hours and equals contribution / hours otherwise.
23. Event labor is not double counted: setting event work hours does not change `ImputedLabor` taken from snapshots.
24. A report is identical for identical stored data when generated at different times (the calculator takes no clock).
25. Every Phase C response contract field whose name matches an Owner-only word is registered as Owner-only, and Staff-serialized JSON of balance, movement, sale, event and dashboard responses contains none. (extends the existing guard test)
26. A Staff call to any Phase C endpoint returns 403 with no financial data in the body. (integration)
27. Sum of report line cost snapshots less reversed cost equals the report's Recognized_COGS for any event. (integration)
28. A migration applied to a Phase B shaped database converts every zero carried cost to `NULL` and leaves quantity, ledger replay and sale rows unchanged. (integration)

## Error Handling

- Business failures use the existing typed `Result` and `ErrorCode`, mapped to ProblemDetails with correlation id. Unexpected failures are exceptions and map to 500 without SQL text or stack traces.
- Optimistic concurrency conflicts return 412. A violated filtered unique index (second approved estimate) maps to a 409 business conflict. A failed stock cost write rolls back the whole completion or sale transaction, so stock and cost never diverge.
- Report assembly failure returns an error, never a partial total. A missing cost is data (`Incomplete`), not an error.
- Logs carry ids and error codes, never amounts, costs or margins.

## Testing Strategy

Per coding standards section 7: xUnit, hand-written fakes for simple boundaries, injected `TimeProvider` (a fake clock for approval and expense dates), CsCheck 4.9.1 for the properties above, bUnit for Razor components, Playwright for a small set of browser workflows, real SQL Server with the actual migrations for relational, transactional and concurrency evidence (never EF InMemory).

### Test layers

| Layer | Scope |
|---|---|
| Unit (pure) | All calculators and policies in the table above, with explicit inputs and both candidate rounding policies until OQ-3 closes |
| Unit (application) | Use cases with fake stores: estimate state transitions, idempotent replay, Owner-only enforcement, stale versions, unknown-cost handling |
| Contract guard | Extend `StaffFieldExclusionPolicyTests` and `StaffFieldExclusionPropertyTests` to the new contracts; mapper tests like `InventoryContractMapperTests` |
| Integration (SQL Server) | Migrations on Phase B shaped data; cost upsert under concurrency; sale snapshot atomicity; return and reversal cost; approval uniqueness; report reconciliation; Owner-only API acceptance (extends `PhaseBOwnerOnlyAcceptanceTests` pattern) |
| Component (bUnit) | Estimate editor, pricing panel, expense section, profitability view, comparison list, dashboard panels; Staff shows none |
| Browser (Playwright, minimal) | Owner: create and approve estimate, sell, add expense, read event report. Staff: no costing navigation and a 403 on a direct URL |

Verification gates for each task: `dotnet format --verify-no-changes`, warnings-as-errors build, the unit and integration suites, and the relevant browser test.

### Master acceptance scenarios covered

- Scenario 8 (revise cost and price after a sale; history unchanged): Properties 7, 13, 24 and an integration scenario test (task 10.4).
- Scenario 10 (Staff cannot obtain costs or profits): Properties 25 and 26.
- Scenarios 6 and 7 (returns, reversals, close) are extended with cost reconciliation: Properties 17 and 27.
- Scenario 9 (duplicate external sales import) is not covered (OQ-9).

## Risks and notes

- The balance cost upsert is the most delicate change: it touches raw SQL under lock that Phase B tests rely on. Task 1.3 pins the current behavior with characterization tests before task 5.3 changes it.
- Converting `CarriedCost` and `UnitCost` to nullable touches Phase B read models (`InventoryBalanceView`, `InventoryMovementLineView`). They are already nullable for Staff, so contract shapes do not change.
- Several decisions are blocked on open questions. Tasks name the blocking question; tasks with no blocker can start first (calculators, estimates).
