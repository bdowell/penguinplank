# Design Document

## Overview

This document is the Phase B design for the Penguin Plank private business application: the **workshop, stock, and market operations** release. It realizes the approved Phase B requirements (`requirements.md`) and conforms to the authoritative business specification (`Steering/Penguin-Plank-Kiro-Spec.md`, Sections 4 R02–R04/R09 and Section 12 B1–B6) and the project coding standards (`.kiro/steering/coding-standards.md`).

Phase B **activates** entities that Phase A modeled as designed-only (`Location`, `InventoryMovement`, `InventoryMovementLine`, `InventoryBalance`, `InventoryAllocation`, `ProductionWorkflow`, `WorkflowStage`, `ProductionBatch`, `ProductionBatchLine`, `StageHistory`, `Event`, `PackingTemplate`, `PackingTemplateItem`, `EventPackingItem`, `EventEquipment`, `Sale`, `SaleLine`, `SaleReturn`, `SaleReturnLine`, `EventReconciliation`). Phase A already created their tables and EF configurations; Phase B adds use cases, endpoints, Blazor views, and any additive schema a Phase B behavior needs (new columns, constraints, and reference tables), but does **not** re-create what Phase A already modeled.

Two design principles carry over unchanged from Phase A and are not repeated as new decisions below:

1. **Modular monolith, strict dependency rule.** Domain has no external dependencies; Application defines narrow boundary interfaces; Infrastructure implements them with EF Core; Api is the composition root; Web consumes a typed client. See Phase A design "Architecture" and "Layered dependency diagram" — unchanged.
2. **Phase A cross-cutting mechanisms are reused, not redefined.** The `IdempotencyPipeline` + `IIdempotencyStore`, the ETag/`IConcurrentUpdateExecutor` optimistic-concurrency mechanism, the `AuditSaveChangesInterceptor` + `IAuditSink`, `Result`/`Result<T>` + `ErrorCode` + `ErrorCodeHttpMapping` + `ProblemDetailsBuilder`, `PageRequest`/`Page<T>` paging, `TimeProvider`/`LocalDateConverter`, `IFileStore`, the Owner/Staff `AuthorizationPolicyNames`, and the Blazor shell/typed API client are **used as-is**. Phase B wires new use cases and entities into these existing mechanisms; it does not add a second idempotency, concurrency, or audit implementation.

### Phase B objectives (R02, R03, R04, R09 subset; plan items B1–B6)

- **B1** — Activate the stock ledger and balances; build atomic, idempotent, concurrency-safe stock command services (receipt, transfer, adjustment, damage, donation) before any packing or sales UI exists.
- **B2** — Activate workflow templates and production batches: creation, stage progression with sublots and drying/curing waits, quality disposition, and retry-safe completion that creates finished stock exactly once.
- **B3** — Activate events, packing templates, allocations, packing (explicit transfer), and event-stock return/cancellation.
- **B4** — Activate sales, returns, sale reversal, item lookup/scanning, and event reconciliation/closure.
- **B5** — Deliver the Phase B operational dashboard panels, search, and printable/phone packing lists.
- **B6** — Pass the Phase B-scoped concurrency, reconciliation, authorization, and mobile-browser acceptance scenarios from the master specification (Section 11, scenarios 1–7, 10, 11, 13, 15; plus the ledger-replay and performance/backup checks).

### What is implemented vs. carried through from Phase A

| Area | Phase B status |
|---|---|
| Stock ledger, balances, locations, stock commands | **Implemented** (B1) |
| Workflow templates, production batches, sublots, StageHistory, completion | **Implemented** (B2) |
| Events, packing templates, allocations, packing/transfer, cancellation | **Implemented** (B3) |
| Sales, returns, reversal, lookup/scanning, event reconciliation | **Implemented** (B4) |
| Dashboard (Phase B panels), search, printable/phone packing lists | **Implemented** (B5) |
| Costing, cost assignment, event expenses, profitability (R05, R06) | **Not implemented** (Phase C) — cost fields on movements/sales carried unchanged, never calculated, never shown to Staff |
| Listing tasks, channel readiness (R07) | **Not implemented** (Phase D) |
| Wholesale accounts/contacts/follow-ups (R08) | **Not implemented** (Phase D) |
| CSV/external-sales import of Phase B data, report exports | **Not implemented** (Phase C) |
| Concrete platform connectors, outgoing publishing | **Not implemented** (Phases E–G) |
| Catalog, identity/administration, media, integration foundation | **Carried through from Phase A, unchanged** |

### Non-goals (Phase B)

- No cost calculation anywhere (material/labor/overhead), no margin, no profit, no event contribution. Cost fields already on `InventoryMovementLine`, `InventoryBalance`, `Sale`, and `SaleLine` are carried through Transfer/Sale/Return movements unchanged and are never computed or displayed to Staff.
- No CSV/external-sales import activation (the import pipeline built in `catalog-csv-import` is catalog-only; Phase B does not extend it to stock or sales).
- No camera barcode scanning, no customer-facing UI, no payment processing, no offline write queue.
- No listing backlog, wholesale follow-up, event-contribution, or costing-gap dashboard panels.

---

## Architecture

Phase B keeps the Phase A modular-monolith architecture and module boundary diagram unchanged. Three previously designed-only modules — **Production**, **Inventory**, **Markets** — move from "schema + placeholder" to **implemented**; **Sales** (new module folder, grouped under the existing `Sales` namespace Phase A already created for `EventExpense`/`EventReconciliation`/`Sale*`) is also implemented. **Costing**, **Marketing**, and **Wholesale** remain designed-only placeholders.

```mermaid
graph LR
    subgraph Implemented["Implemented through Phase B"]
        Catalog["Catalog (Phase A)"]
        Integrations["Integrations (Phase A)"]
        IdentityAdmin["Identity / Administration (Phase A)"]
        Inventory["Inventory (Phase B)"]
        Production["Production (Phase B)"]
        Markets["Markets (Phase B)"]
        Sales["Sales (Phase B)"]
    end
    subgraph DesignedOnly["Still designed-only"]
        Costing["Costing"]
        Marketing["Marketing"]
        Wholesale["Wholesale"]
    end

    Production -->|consumes stock command services| Inventory
    Markets -->|allocates/packs via| Inventory
    Sales -->|consumes stock, returns| Inventory
    Sales -->|references| Markets
    Production -->|references variants| Catalog
    Sales -->|references variants/pieces| Catalog
    Markets -->|references variants/pieces| Catalog
```

Modules communicate across boundaries only through explicit application services (coding-standards §2). For example, `CompleteProductionBatchUseCase` calls the **stock command service** interface (not an EF `DbSet`) to create Receipt movements; `PackEventItemUseCase` calls the same stock command service to transfer Workshop → Event stock; `RecordSaleUseCase` calls it again to record a Sale movement. This is the single seam through which every Phase B write that touches `InventoryBalance` must flow — see "Stock command service" below.

### Phase B package diagram (new Application use cases)

```mermaid
graph TD
    subgraph Application
        InvUC["Inventory.UseCases\n(Receive, Transfer, Adjust, Damage, Donate)"]
        ProdUC["Production.UseCases\n(CreateBatch, Transition, Split, Complete)"]
        MktUC["Markets.UseCases\n(CreateEvent, Allocate, Pack, ReturnStock, Cancel)"]
        SalesUC["Sales.UseCases\n(RecordSale, RecordReturn, ReverseSale, Reconcile, Close)"]
        LookupUC["Inventory.UseCases.LookupItemUseCase"]
        DashUC["Dashboard.UseCases.BuildDashboardUseCase"]
    end
    ProdUC -->|IStockCommandService| InvUC
    MktUC -->|IStockCommandService, IAllocationStore| InvUC
    SalesUC -->|IStockCommandService| InvUC
    DashUC --> ProdUC
    DashUC --> MktUC
    DashUC --> InvUC
```

---

## Technology Stack

Unchanged from Phase A: .NET 10 / ASP.NET Core 10 / EF Core 10, Blazor WebAssembly, SQL Server 2025 Express, ASP.NET Core Identity, `TimeProvider`, xUnit + hand-written fakes, bUnit, Playwright, **CsCheck** for property-based tests (already pinned in `UnitTests.csproj`/`IntegrationTests.csproj` at version 4.9.1 — Phase B reuses the pin, no new library is introduced).

**Express constraints that shape Phase B specifically:**

- **No SQL Server Agent** → event reconciliation and dashboard aggregation run on request (not as a scheduled job); no new background worker is introduced for Phase B.
- **Buffer pool / core limits** → the stock ledger and balance tables are the hottest Phase B tables; indexing (see Data Models) targets `(VariantId, LocationId)` balance lookups and `(MovementDate)` / `(ProductionBatchLineId)` range scans to avoid wide scans as ledger volume grows toward the 250,000-line planning envelope (master spec §9).

---

## Data Models

Phase B activates the Section 6 entities Phase A already modeled (see Phase A design "Entity catalog") and adds the columns/constraints below that the approved requirements need but Phase A's designed-only schema did not yet enforce. All additions are delivered as **additive EF Core migrations** (requirement 17.1) — no column is removed or renamed, and no Phase A-created table is dropped.

### Column and type conventions (reused from Phase A, applied to Phase B entities)

- **Primary keys:** `uniqueidentifier`. **Concurrency:** mutable aggregates (`InventoryBalance`, `InventoryAllocation`, `Location`, `ProductionWorkflow`, `ProductionBatch`, `ProductionBatchLine`, `Event`, `PackingTemplate`, `EventPackingItem`, `EventEquipment`, `Sale`, `SaleLine`, `SaleReturn`, `EventReconciliation`) carry the inherited `VersionedEntity.RowVersion` (`rowversion`) exposed as an HTTP ETag.
- **Money:** `decimal(19,4)` internally (`DecimalPrecision.MoneyPrecision`/`MoneyScale`, already defined in Phase A); Sale-boundary amounts round to cents via a new `SaleMoneyRounding` policy (see Components and Interfaces) before being returned to a client or persisted on `Sale`/`SaleLine` totals.
- **Stock quantities:** whole units (`int`), never fractional, across `InventoryMovementLine.Quantity`, `InventoryBalance.Quantity`, `InventoryAllocation.AllocatedQuantity`, `ProductionBatchLine.PlannedQuantity`/`CompletedQuantity`, `EventPackingItem.PlannedQuantity`/`ActualQuantity`, `SaleLine.Quantity`, `SaleReturnLine.Quantity`.
- **Timestamps:** `datetimeoffset`, UTC for instants; `Event.StartDate`/`EndDate`/setup/load-out stay `datetimeoffset` but are *interpreted* using `Event.Timezone` (an IANA id, e.g. `America/Los_Angeles`) via the existing `LocalDateConverter`.
- **No cascade delete** on any ledger, sale, production, or reconciliation history table (reused Phase A rule, now enforced for the newly-active FKs below).

### Schema additions beyond the Phase A designed-only model

Phase A's EF configurations for these entities already exist (see `src/PenguinPlank.Infrastructure/{Inventory,Production,Markets,Sales}/*Configuration.cs`); the table below lists only what Phase B **adds** on top of them.

| Entity | Addition | Reason |
|---|---|---|
| `InventoryMovementLine` | `CHECK (Quantity > 0)` (currently `int`, unconstrained) | Requirement 1.3 — reject zero/negative/fractional quantities at the database, not only in the use case. |
| `InventoryBalance` | `CHECK (Quantity >= 0)` | Requirement 1.6 — a balance must never go negative even under a bug that bypasses the use case. |
| `InventoryAllocation` | `State` becomes a required, constrained `string` (`Reserved`/`Fulfilled`/`Released`) with a check constraint; add `FulfilledQuantity int NOT NULL DEFAULT 0` | Track partially-fulfilled allocations across multiple pack commands (requirement 8.2). |
| `ProductPiece` (Catalog, Phase A) | Add `CurrentLocationId uniqueidentifier NULL` FK to `Locations`, and `SaleDisposition` (`None`/`Sold`/`Returned`) `string NOT NULL DEFAULT 'None'` with a filtered unique index `WHERE SaleDisposition = 'Sold'` | Requirements 1.11 ("exactly one current Location per piece") and 9.6/17.3 ("unique active Sold disposition per piece"). This is the one additive change to a Phase A table; it is additive-only (nullable new FK, defaulted new column) and does not alter any Phase A-read column. |
| `Location` | Add unique filtered index on `EventId` where `Type = 'Event'` | One Event Location per Event (requirement 6.4). |
| `ProductionBatchLine` | Add `ParentBatchLineId uniqueidentifier NULL` FK to self, `WaitUntilUtc datetimeoffset NULL` | Sublot parent link and drying/curing wait (requirements 4.4, 4.7). |
| `ProductionBatch` | Add `IdempotencyCompletionToken uniqueidentifier NULL` (set once, on first successful completion) | Requirement 5.11 — reject a second completion attempt under a *different* idempotency key once the batch is already completed (the generic idempotency store alone only catches a *repeated* key). |
| `EventPackingItem` | Add `AllocationId uniqueidentifier NULL` FK to `InventoryAllocations` | Links a packing line to the allocation it draws down (requirement 8.2 "without deducting a second time"). |
| `Sale` / `SaleLine` | `CostSnapshot` stays nullable `decimal?` (already nullable in Phase A); add `PaymentMethod` constrained `string NULL` (`Cash`/`Card`) | Requirements 9.2, 9.13 — restrict to the enum, and leave cost `NULL` (never `0`) when unknown. |
| `SaleReturnLine` | `RestockDisposition` becomes a required constrained `string` (`Restock`/`Quarantine`/`Scrap`) | Requirement 10.1. |
| New table `EventReconciliationLine` | `EventReconciliationId`, `VariantId`, `OpeningQuantity`, `MovementTotals` (receipts/transfers-in/restocked-returns/sales/transfers-out/donations/damage/corrections as signed `int` columns or one JSON breakdown column), `ExpectedEndingQuantity`, `CountedQuantity`, `Variance`, `VarianceResolutionReason`, `VarianceResolvedBy`, `RowVersion` | Phase A's `EventReconciliation` is header-only (one row per Event with aggregate totals); requirement 12.1/12.7 need a **per-variant** breakdown. This is a new child table, not a change to the Phase A header row — additive. |
| New table `IdempotencyRecord` | *(none — reused from Phase A as-is)* | Phase B stock/production/market/sale commands reuse the existing `IIdempotencyStore`; no new idempotency table. |

No other Phase A column is altered or removed. `ProductionBatch.WorkflowSnapshot` (already `nvarchar(4000)` JSON-serialized Phase A column) is reused unchanged as the immutable snapshot target.

### Entity relationship diagram (Phase B activated core)

```mermaid
erDiagram
    Location ||--o{ InventoryBalance : holds
    ProductVariant ||--o{ InventoryBalance : tracked-at
    InventoryMovement ||--o{ InventoryMovementLine : lines
    Location ||--o{ InventoryMovement : source-or-destination
    ProductPiece ||--o| InventoryMovementLine : moves
    ProductVariant ||--o{ InventoryAllocation : reserved-as
    Event ||--o{ InventoryAllocation : allocates
    Event ||--|| Location : has-one-event-location

    ProductionWorkflow ||--o{ WorkflowStage : defines
    ProductionBatch }o--|| ProductionWorkflow : started-from
    ProductionBatch ||--o{ ProductionBatchLine : has
    ProductionBatchLine ||--o{ ProductionBatchLine : splits-into-sublots
    ProductionBatchLine ||--o{ StageHistory : transitions

    Event ||--o{ EventPackingItem : packing-plan
    PackingTemplate ||--o{ PackingTemplateItem : defines
    EventPackingItem }o--o| InventoryAllocation : draws-down

    Sale ||--o{ SaleLine : lines
    Sale }o--o| Event : at-event
    SaleLine ||--o{ SaleReturnLine : returned-by
    SaleReturn ||--o{ SaleReturnLine : lines
    Sale ||--o| Sale : reversed-by

    Event ||--|| EventReconciliation : closes-with
    EventReconciliation ||--o{ EventReconciliationLine : per-variant
```

### Invariants and constraints (enforced in Domain + DB)

1. **Nonnegative balances, positive movement-line quantities** — database `CHECK` constraints back the pure validation in `MovementQuantityPolicy`/`BalanceProjectionPolicy` (never trust the use case alone; see coding-standards §6 "never overwrite stale state silently" applied here as "never trust application-only validation for a money/stock invariant").
2. **One current Location per serialized piece** — `ProductPiece.CurrentLocationId` is updated in the same transaction as every movement line naming that piece; it is never read from navigation, only from this scalar column (coding-standards §2, no leaking `IQueryable`/navigation).
3. **Exactly one active Sold disposition per piece** — filtered unique index, backed by `SaleDispositionPolicy`.
4. **Allocations never move stock** — `InventoryAllocation` writes never touch `InventoryBalance` or `InventoryMovement`; only `IStockCommandService` methods do.
5. **No cascade delete** of `InventoryMovement`, `InventoryMovementLine`, `StageHistory`, `Sale`, `SaleLine`, `SaleReturn`, `SaleReturnLine`, `EventReconciliation`, `EventReconciliationLine`.
6. **Archived master data rejects new transactions** — every Phase B command that references a `ProductVariant`/`ProductPiece` calls the existing `ArchivedMasterDataPolicy.CanTransact` before writing (reused, not reimplemented).
7. **Stock history gating** — the first `InventoryMovementLine` ever written for a variant flips `VariantFacts.HasStockHistory` to `true` for future `TrackingModeChangePolicy` checks (requirement 1.14); Phase B's `EfCatalogVariantStore.GetVariantFacts` (Phase A, currently hardcoded to `false`) is updated to query `InventoryMovementLine` existence.

### Index strategy (Phase B additions to Phase A's index strategy)

- `InventoryBalance (VariantId, LocationId)` — already unique from Phase A; reused as the hot lookup path.
- `InventoryMovementLine (VariantId, InventoryMovementId)` and `InventoryMovement (MovementDate)` — already present from Phase A; Phase B adds `InventoryMovementLine (PieceId)` filtered where `PieceId IS NOT NULL` for the piece-location invariant check.
- `ProductionBatchLine (CurrentStageId, ProductionBatchId)` for the workshop board's "batches by stage" query; `ProductionBatch (TargetDate)` already present from Phase A.
- `Event (StartDate)` already present; add `InventoryAllocation (EventId, VariantId)`.
- `SaleLine (VariantId)`, `Sale (EventId)` for reconciliation and lookup.

---

## Components and Interfaces

Phase B follows the same shape as Phase A's Components design: **pure domain functions** for every business decision, **narrow boundary interfaces** for every side effect, **use cases** that sequence the two under a `TimeProvider`/`ActorContext`/`CancellationToken`.

### Pure domain functions (no dependencies) — new in Phase B

```csharp
// PenguinPlank.Domain.Inventory
public static class MovementQuantityPolicy
{
    // Rejects zero, negative, or (when quantity arrives as a decimal payload) fractional quantities.
    public static Result ValidateWholePositive(int quantity);
}

public static class BalanceProjectionPolicy
{
    // The pure ledger-replay function: signed sum of line quantities by movement type == balance.
    // Also backs reconciliation's Expected_Ending_Quantity formula (same signed-sum shape).
    public static int Replay(IEnumerable<SignedMovementLine> lines);
}

public static class AvailableStockPolicy
{
    // Available_Stock = Workshop balance - quarantine-ineligible quantity - sum(active allocations).
    public static int CalculateAvailable(int workshopBalance, int activeAllocatedQuantity);
}

public static class PieceLocationPolicy
{
    public static Result ValidateSourceMatchesCurrentLocation(Guid? pieceCurrentLocationId, Guid movementSourceLocationId);
}

// PenguinPlank.Domain.Production
public static class WorkflowSnapshotPolicy
{
    public static WorkflowSnapshot Capture(ProductionWorkflow workflow, IReadOnlyList<WorkflowStage> orderedStages);
    public static Result ValidateStageInSnapshot(WorkflowSnapshot snapshot, Guid requestedStageId);
}

public static class SublotSplitPolicy
{
    public static Result ValidateQuantitiesSumToParent(int parentQuantity, IReadOnlyCollection<int> sublotQuantities);
}

public static class WaitUntilPolicy
{
    public static DateTimeOffset Calculate(DateTimeOffset stageEnteredAtUtc, int expectedWaitHours);
    public static Result ValidateTransitionAllowed(DateTimeOffset nowUtc, DateTimeOffset? waitUntilUtc, bool ownerOverride, string? overrideReason);
}

public static class QualityDispositionPolicy
{
    // accepted + rework + scrap must equal the line quantity; each must be >= 0.
    public static Result ValidateDispositionSumsToQuantity(int lineQuantity, int accepted, int rework, int scrap);
}

// PenguinPlank.Domain.Markets
public static class EventDateRangePolicy
{
    public static Result Validate(DateTimeOffset start, DateTimeOffset end, DateTimeOffset? setup, DateTimeOffset? loadOut);
}

public static class EventStatusTransitionPolicy
{
    public static Result ValidateTransition(EventStatus current, EventStatus requested);
}

public static class AllocationAvailabilityPolicy
{
    public static Result ValidateWithinAvailableStock(int requestedQuantity, int availableStock, int alreadyAllocatedByOthers);
}

public static class PackQuantityPolicy
{
    public static Result ValidatePackable(int requestedQuantity, int remainingAllocation, int availableWorkshopStock, int remainingPlanned);
}

public static class PackingShortagePolicy
{
    // shortage = max(0, planned - packed - eligibleAvailableStock) when positive, else 0.
    public static int CalculateShortage(int planned, int packed, int eligibleAvailableStock);
}

// PenguinPlank.Domain.Sales
public static class SaleLineValidationPolicy
{
    public static Result Validate(decimal unitPrice, decimal lineDiscount, decimal tax, int quantity);
}

public static class SaleMoneyRounding
{
    public const int CentsDecimalPlaces = 2;
    public static decimal RoundToCents(decimal amount);
}

public static class ReturnQuantityPolicy
{
    public static Result ValidateWithinSoldQuantity(int requestedReturnQuantity, int alreadyReturnedQuantity, int originalSoldQuantity);
}

public static class SaleReversalPolicy
{
    // Reverses only (sold - returned) per line; rejects a second reversal of an already-fully-reversed sale.
    public static Result<IReadOnlyList<int>> CalculateReversibleQuantities(IReadOnlyList<SaleLineSnapshot> lines, bool alreadyFullyReversed);
}

// PenguinPlank.Domain.Sales (reconciliation)
public static class EventReconciliationPolicy
{
    public static int CalculateExpectedEndingQuantity(int opening, SignedMovementTotals totals);
    public static int CalculateVariance(int counted, int expectedEndingQuantity);
    public static Result ValidateCloseAllowed(IReadOnlyDictionary<Guid, (int Variance, bool HasResolution)> perVariant);
}
```

These are tested directly with ordinary values (coding-standards §1) — no `DbContext`, no `HttpContext`, no application startup.

### Application boundary interfaces (defined in Application, implemented in Infrastructure)

The **stock command service** is the single seam every Phase B module uses to touch `InventoryBalance`/`InventoryMovement`; it is the Phase B analogue of Phase A's `ICatalogWriter`.

```csharp
// PenguinPlank.Application.Inventory
public interface IStockCommandService
{
    Task<Result<Guid>> ReceiveAsync(ReceiveStockRequest request, ActorContext actor, CancellationToken ct);
    Task<Result<Guid>> TransferAsync(TransferStockRequest request, ActorContext actor, CancellationToken ct);
    Task<Result<Guid>> AdjustAsync(AdjustStockRequest request, ActorContext actor, CancellationToken ct); // Owner-only, enforced by the use case
    Task<Result<Guid>> RecordDamageOrDonationAsync(DamageOrDonationRequest request, ActorContext actor, CancellationToken ct);
    Task<Result<Guid>> RecordSaleMovementAsync(SaleMovementRequest request, ActorContext actor, CancellationToken ct);
    Task<Result<Guid>> RecordReturnAsync(ReturnMovementRequest request, ActorContext actor, CancellationToken ct);
    Task<Result<Guid>> RecordCorrectionAsync(CorrectionRequest request, ActorContext actor, CancellationToken ct); // reconciliation variance resolution
}

public interface IInventoryReader
{
    Task<Page<InventoryBalanceView>> ListBalancesAsync(InventoryBalanceQuery query, CancellationToken ct);
    Task<Page<InventoryMovementView>> ListMovementsAsync(InventoryMovementQuery query, CancellationToken ct);
    Task<int> ReplayBalanceAsync(Guid variantId, Guid locationId, CancellationToken ct); // reconciliation check, requirement 1.9
}

public interface ILookupStore // requirement 11: SKU/barcode/piece-code lookup, read-only
{
    Task<LookupResult?> FindAsync(string normalizedCode, CancellationToken ct);
}

// PenguinPlank.Application.Production
public interface IProductionBatchStore
{
    Task<Result<Guid>> CreateBatchAsync(NewBatchRecord batch, CancellationToken ct);
    Task<Result> TransitionStageAsync(StageTransitionRequest request, byte[] expectedRowVersion, CancellationToken ct);
    Task<Result<IReadOnlyList<Guid>>> SplitLineAsync(SplitLineRequest request, byte[] expectedRowVersion, CancellationToken ct);
    Task<Result> CompleteBatchAsync(BatchCompletionRequest request, CancellationToken ct); // orchestrates IStockCommandService.ReceiveAsync internally
}

// PenguinPlank.Application.Markets
public interface IEventStore
{
    Task<Result<Guid>> CreateEventAsync(NewEventRecord request, CancellationToken ct);
    Task<Result> TransitionStatusAsync(Guid eventId, EventStatus requested, byte[] expectedRowVersion, CancellationToken ct);
}

public interface IAllocationStore
{
    Task<Result<Guid>> AllocateAsync(NewAllocationRecord request, CancellationToken ct);
    Task<Result> ReleaseAsync(Guid allocationId, byte[] expectedRowVersion, CancellationToken ct);
}

public interface IPackingStore
{
    Task<Result> PackAsync(PackRequest request, CancellationToken ct); // orchestrates IStockCommandService.TransferAsync + allocation drawdown
    Task<Result> ReturnStockAsync(EventReturnStockRequest request, CancellationToken ct);
}

// PenguinPlank.Application.Sales
public interface ISaleStore
{
    Task<Result<Guid>> RecordSaleAsync(NewSaleRecord request, CancellationToken ct); // orchestrates IStockCommandService.RecordSaleMovementAsync
    Task<Result<Guid>> RecordReturnAsync(NewReturnRecord request, CancellationToken ct);
    Task<Result<Guid>> ReverseSaleAsync(Guid saleId, string? reason, CancellationToken ct);
}

public interface IEventReconciliationStore
{
    Task<EventReconciliationPreview> PreviewAsync(Guid eventId, CancellationToken ct);
    Task<Result> RecordCountAsync(Guid eventId, Guid variantId, int countedQuantity, CancellationToken ct);
    Task<Result> ApproveVarianceResolutionAsync(Guid eventId, Guid variantId, string reason, CancellationToken ct);
    Task<Result> CloseEventAsync(Guid eventId, CancellationToken ct);
}

// PenguinPlank.Application.Dashboard
public interface IDashboardReader
{
    Task<DashboardView> BuildAsync(DateTimeOffset nowUtc, CancellationToken ct);
}
```

Every I/O-capable method propagates `CancellationToken` and returns a typed `Result`/`Result<T>`; every mutating method is called from an endpoint through the existing `IdempotencyPipeline` and (for edits) `IConcurrentUpdateExecutor`, exactly as Phase A's `ICatalogWriter` methods are. Time comes from `TimeProvider`; the actor is `ActorContext`, resolved at the API boundary — domain and application code never touch `HttpContext`.

### Stock command service sequencing (B1)

```mermaid
sequenceDiagram
    participant UC as Any Phase B use case (Production/Markets/Sales)
    participant Pipe as IdempotencyPipeline
    participant Stock as IStockCommandService (EfStockCommandService)
    participant Tx as ITransactionRunner
    participant DB as SQL Server

    UC->>Pipe: ExecuteAsync(key, payloadHash, command)
    Pipe->>Stock: ReceiveAsync / TransferAsync / ... (on New outcome only)
    Stock->>Tx: RunAsync(work)
    Tx->>DB: BEGIN TRANSACTION
    Tx->>DB: validate quantity/archived/piece-location policies (pure, pre-I/O)
    Tx->>DB: INSERT InventoryMovement + InventoryMovementLine(s)
    Tx->>DB: UPDATE InventoryBalance (conditional on nonnegative result)
    alt all steps succeed
        Tx->>DB: COMMIT
        Tx-->>Stock: Result.Success(movementId)
    else any step fails (insufficient stock, archived, piece mismatch)
        Tx->>DB: ROLLBACK
        Tx-->>Stock: Result.Failure(errorCode)
    end
    Stock-->>Pipe: CommandExecution(result, resultRef)
    Pipe-->>UC: IdempotencyPipelineResult (Executed / Replayed / Conflict)
```

`EfStockCommandService` is the single Infrastructure implementation of `IStockCommandService`. It reuses the existing `ITransactionRunner` (currently in `PenguinPlank.Application.CatalogImport`; Phase B moves/generalizes the interface to `PenguinPlank.Application.Common` since it is no longer import-specific — see Testing Strategy for the migration note) so every stock-affecting write commits or rolls back atomically, matching requirements 1.7/1.8/5.12/5.13/9.3/10.13. Concurrent consumption of the same balance (requirement 2.10) is serialized by issuing the balance update as `UPDATE InventoryBalances SET Quantity = Quantity - @qty WHERE VariantId=@v AND LocationId=@l AND Quantity >= @qty`-shaped conditional update inside the execution-strategy-wrapped transaction; a zero-row result is translated to `ErrorCode.InsufficientStock`, never a negative balance.

### Idempotency and concurrency reuse (B1, B2, B3, B4)

Every Phase B mutating command (receipt, transfer, adjustment, damage, donation, batch completion, allocation creation, pack, return-stock, sale, return, reversal, event close) is wrapped by the **existing** `IdempotencyPipeline` exactly as Phase A's `CatalogEndpoints.RunIdempotentCreateAsync`/`RunIdempotentUpdateAsync` wrap catalog commands (see `src/PenguinPlank.Api/Endpoints/CatalogEndpoints.cs`). No new idempotency mechanism is introduced; Phase B endpoints call the same `IIdempotencyStore`-backed pipeline with a Phase B-specific `Operation` name (e.g. `"RecordSale"`, `"CompleteProductionBatch"`).

Every Phase B edit that targets a mutable aggregate (`ProductionWorkflow` reorder, `ProductionBatchLine` stage transition/split, `Event` edit/status transition, `InventoryAllocation` edit/release, `EventPackingItem` check) requires `If-Match` and is persisted through the **existing** `IConcurrentUpdateExecutor`, producing the same `412 StaleVersion` ProblemDetails shape Phase A already returns for catalog edits. The one Phase B-specific addition is `ProductionBatch.IdempotencyCompletionToken` (Data Models) because "batch already completed" (requirement 5.11) is a *state-machine* conflict distinguishable from a mere idempotency-key replay — a second completion attempt under a **different** key must still be rejected, which the generic idempotency store alone does not catch.

### Authorization reuse (B1–B6)

All Phase B endpoints require `AuthorizationPolicyNames.StaffOrOwner` at the route-group level (reused from Phase A), with **Owner-only** sub-policies applied to: stock adjustments (2.4), sale reversal (10.9), variance resolution/close with nonzero variance (12.6), and Workflow_Template edits. Field-level exclusion (unit cost, margin, profit, event fees, financial reports) is enforced the same way Phase A enforces it for catalog — an explicit per-response DTO/view-model built by a **projector** function that never includes the excluded field, never by hiding a browser control. Phase B adds one shared pure policy used by every Phase B response projector:

```csharp
// PenguinPlank.Domain.Common (alongside the existing PublicProjectionPolicy)
public static class StaffFieldExclusionPolicy
{
    // Returns true when a field name is Owner-only (unit cost, margin, profit, event fee, financial report fields).
    public static bool IsOwnerOnlyField(string fieldName);
}
```

`CatalogVariantResponseProjector`/`OwnerCatalogVariantResponseView` (Phase A) already establish this Owner/Staff dual-view-model pattern; Phase B reuses the same shape for `SaleResponse`/`OwnerSaleResponse`, `EventResponse`/`OwnerEventResponse`, `EventReconciliationResponse`/`OwnerEventReconciliationResponse`, and `PackingListResponse` (which has no Owner-only variant because it never carries fee/cost fields at all).

---

## API Design

All Phase B endpoints are added under the existing `/api/v1` prefix, following the exact conventions established in Phase A's API Design (paging, ProblemDetails, Idempotency-Key, ETag/If-Match) — restated here only where Phase B adds a new element.

### Phase B endpoints

| Area | Endpoints |
|---|---|
| Stock | `GET /inventory/balances`, `/inventory/movements`; `POST /inventory/receipts`, `/inventory/transfers`, `/inventory/adjustments` (Owner), `/inventory/damage`, `/inventory/donations`; `GET /inventory/lookup?code=` |
| Production | `GET/POST /production-workflows`; `GET/POST /production-batches`; `POST /production-batches/{id}/lines/{lineId}/transition`, `/split`, `/complete` |
| Events | `GET/POST /events`; `PATCH /events/{id}`; `POST /events/{id}/status`; `GET/POST /events/{id}/allocations`; `POST /allocations/{id}/release`; `GET/POST /packing-templates`; `GET /events/{id}/packing-items`; `POST /packing-items/{id}/pack`, `/check`; `POST /events/{id}/return-stock`; `POST /events/{id}/cancel` |
| Sales | `POST /sales`; `GET /sales/{id}`; `POST /sales/{id}/returns`; `POST /sales/{id}/reversal` |
| Reconciliation | `GET /events/{id}/reconciliation`; `POST /events/{id}/reconciliation/count`, `/resolve-variance`; `POST /events/{id}/close` |
| Dashboard/search | `GET /dashboard`; `GET /search?q=` |
| Packing lists | `GET /events/{id}/packing-list` |

New business error codes (requirement 15.9) are added to the existing `ErrorCode` enum and `ErrorCodeHttpMapping` switch (Phase A files, extended, not replaced):

| `ErrorCode` | HTTP | Originating requirement |
|---|---|---|
| `InsufficientStock` | 409 | 1.6, 2.2, 8.3, 8.8, 9.5 |
| `SerializedPieceUnavailable` | 409 | 1.12, 9.6, 7.5 |
| `AllocationExceedsAvailability` | 409 | 7.3, 7.4 |
| `IllegalStateTransition` | 409 | 6.6, 4.2 |
| `WaitPeriodActive` | 409 | 4.8 |
| `DispositionIncomplete` | 400 | 5.2 |
| `BatchAlreadyCompleted` | 409 | 5.11 |
| `EventClosed` | 409 | 12.10 |
| `VarianceUnresolved` | 409 | 12.4 |
| `ReturnExceedsSoldQuantity` | 400 | 10.2 |
| `SaleAlreadyReversed` | 409 | 10.10 |

All other failures reuse Phase A's existing codes (`Validation`, `ArchivedRecord`, `Forbidden`, `StaleVersion`, `IdempotencyConflict`, `NotFound`).

### Conventions reused unchanged

- GET lists: filters, stable sort, default 50 / max 200 page size, total count — same `PageRequest`/`Page<T>` as Phase A.
- `Idempotency-Key` required on every command above marked mutating; `If-Match` required on every edit of a listed mutable aggregate; both validated by the same `MutationHeaders` helper Phase A built.
- Timestamps returned with offsets; EF navigation graphs never serialized — only the Phase B response DTOs listed below.

---

## Correctness Properties

*A property is a characteristic or behavior that should hold true across all valid executions of a system — essentially, a formal statement about what the system should do. Properties serve as the bridge between human-readable specifications and machine-verifiable correctness guarantees.*

The prework analysis above classified each acceptance criterion as testable-as-property, testable-as-example/edge-case, or not independently testable (because it reuses a Phase A property, is a UI/infrastructure concern, or is subsumed by a broader property stated once). The properties below reflect that analysis **after** removing redundancy: several per-entity "Staff cannot see cost/fee fields" criteria (6.12, 9.14, 12.14, 14.7, 15.2) are expressed once as a shared projector property parameterized over entity kind; several "decreasing movement reduces source balance, never below zero" criteria (1.6, 2.2, 2.6, 8.7/8.8) are expressed once as a shared balance-decrement property; the ledger-replay formula (1.9) and the reconciliation formula (12.1/12.2/12.12) are the same signed-sum shape and are expressed once, reused by the end-to-end reconciliation property (12.13).

### Property 1: Movement line quantity must be a positive whole number

*For any* integer or non-integer-encoded quantity value, a stock command is accepted by `MovementQuantityPolicy.ValidateWholePositive` if and only if the quantity is a whole number strictly greater than zero.

**Validates: Requirements 1.3**

### Property 2: Ledger replay equals the projected balance

*For any* sequence of valid `InventoryMovementLine` entries for one variant and Location, the signed sum of their quantities (additive for Receipt/Transfer-in/Return-restock/Correction-positive, subtractive for Transfer-out/Sale/Donation/Damage/Correction-negative) computed by `BalanceProjectionPolicy.Replay` equals the `InventoryBalance.Quantity` projected by applying the same sequence of commands.

**Validates: Requirements 1.9, 12.1, 12.2, 12.12**

### Property 3: A decreasing stock command never drives a balance below zero

*For any* starting `InventoryBalance.Quantity` and any requested decrease quantity (transfer-out, sale, damage, donation, return-stock-from-event), the command succeeds and decreases the balance by exactly the requested quantity when the requested quantity is less than or equal to the starting balance, and is rejected with `InsufficientStock` leaving every balance and ledger record unchanged when the requested quantity exceeds the starting balance.

**Validates: Requirements 1.6, 2.2, 2.6, 8.7, 8.8, 9.5**

### Property 4: A receiving/correcting stock command increases a balance by exactly the signed quantity

*For any* starting balance and any valid receipt quantity, Owner adjustment (signed quantity with non-empty reason), or restock-return quantity, the resulting balance equals the starting balance plus the signed quantity, and a movement line recording that exact quantity is appended to the ledger.

**Validates: Requirements 2.1, 2.3, 10.3**

### Property 5: Transfer preserves total quantity across locations

*For any* starting source and destination balances and any transfer quantity not exceeding the source balance, after the transfer the source balance decreases by the quantity, the destination balance increases by the same quantity, and the sum of the two balances is unchanged.

**Validates: Requirements 2.2, 8.2, 8.7**

### Property 6: Staff cannot perform an Owner-only stock or sale command

*For any* adjustment, sale-reversal, or variance-resolution/close-with-nonzero-variance request submitted by an actor with the Staff role, the command is rejected with `Forbidden` and every balance, sale, and reconciliation record is left unchanged, regardless of the other request fields.

**Validates: Requirements 2.4, 10.9, 12.6**

### Property 7: A blank reason is never accepted where a reason is required

*For any* adjustment, Wait_Until override, or scrap/correction request whose reason field is null, empty, or composed entirely of whitespace, the command is rejected and no balance, stage, or history record is changed.

**Validates: Requirements 2.5, 4.9, 5.8**

### Property 8: Retrying a Phase B command with the same key and payload has no additional effect

*For any* Phase B mutating command (receipt, transfer, adjustment, damage, donation, batch completion, allocation creation, pack, return-stock, sale, return, reversal, event close) and any number of retries using the same `Idempotency-Key` and an identical payload, the observable state (ledger entries, balances, created pieces, allocations, sale/return/reconciliation records) after N retries is identical to the state after exactly one execution.

**Validates: Requirements 2.8, 5.10, 7.9, 8.4, 9.8, 10.7, 10.12, 12.11**

### Property 9: Reusing a key with a changed payload is a conflict, not a replay

*For any* two distinct payloads submitted under the same `Idempotency-Key`, the first succeeds (or fails on its own merits) and the second is rejected with `IdempotencyConflict`, leaving the state exactly as the first payload left it.

**Validates: Requirements 2.9, 9.9**

### Property 10: Concurrent commands consuming the same balance never oversell

*For any* starting balance or availability quantity and any two commands (stock consumption, allocation, or sale of the same variant/piece) submitted concurrently whose combined requested quantity exceeds what is available, the system accepts commands up to the available quantity and rejects the remainder with `InsufficientStock`/`AllocationExceedsAvailability`, such that the resulting balance is never negative and the sum of successful consumptions never exceeds the starting quantity.

**Validates: Requirements 2.10, 7.6, 9.7**

### Property 11: A serialized piece has exactly one current Location, equal to its latest movement's destination

*For any* sequence of valid movements naming one serialized `ProductPiece`, the piece's `CurrentLocationId` after the sequence equals the destination Location of the last movement in the sequence, and a movement is rejected with `SerializedPieceUnavailable` whenever its declared source Location does not match the piece's current Location at submission time.

**Validates: Requirements 1.11, 1.12, 8.12**

### Property 12: Archived master data rejects every new Phase B transaction

*For any* archived `ProductVariant` or `ProductPiece` and any Phase B command referencing it (stock command, batch creation, allocation, pack, sale), the command is rejected with `ArchivedRecord` and no balance, batch, allocation, or sale record is created.

**Validates: Requirements 1.13, 9.15**

### Property 13: Recording the first movement for a variant flips its stock-history flag permanently

*For any* `ProductVariant` with zero recorded movements, `HasStockHistory` is false; after any valid movement is recorded for that variant, `HasStockHistory` is true for every subsequent check, regardless of later movements.

**Validates: Requirements 1.14**

### Property 14: Cost fields are carried unchanged through a transfer, never recalculated

*For any* starting carried cost on a source movement line and any transfer of that line's variant/piece, the resulting destination movement line's carried cost equals the source line's carried cost exactly.

**Validates: Requirements 1.15**

### Property 15: A list query's results all satisfy its filter

*For any* generated set of inventory balances, movements, production batches, or events and any combination of supported filter values (variant, Location, Movement_Type, date range, status, priority, target-date range), every item in the returned page satisfies every supplied filter, and the reported total count equals the number of matching records across all pages.

**Validates: Requirements 2.12, 3.9, 6.11**

### Property 16: Batch creation is accepted only when every line is valid

*For any* generated `ProductionBatch` creation request, creation succeeds if and only if every `BatchLine` references a non-archived `ProductVariant` with a positive whole planned quantity and the target date is not earlier than the planned start date; otherwise it is rejected and no batch, line, or `StageHistory` record is created.

**Validates: Requirements 3.3, 3.6**

### Property 17: Starting a batch snapshots its workflow immutably

*For any* `ProductionWorkflow` and any edits applied to it after a `ProductionBatch` has started from it, the batch's stored `Workflow_Snapshot` remains structurally identical to the snapshot captured at start time, and every `BatchLine`'s initial stage equals the first stage of that snapshot.

**Validates: Requirements 3.4, 3.5, 3.7**

### Property 18: Work-in-progress never appears in a finished-stock balance

*For any* open (not yet completed) `ProductionBatch` with any planned or in-progress quantity, no `InventoryBalance` reflects that quantity; a balance changes only when accepted output is received at completion.

**Validates: Requirements 3.8**

### Property 19: A stage transition is append-only and snapshot-scoped

*For any* valid stage transition, a `StageHistory` entry recording the prior stage, new stage, actor, and timestamp is appended and every prior entry is preserved unchanged; a transition naming a stage absent from the batch's `Workflow_Snapshot` is rejected and the line's current stage and history are unchanged.

**Validates: Requirements 4.1, 4.2, 4.10, 5.8**

### Property 20: Splitting a batch line preserves total quantity

*For any* `BatchLine` and any set of candidate sublot quantities, the split succeeds and creates sublots linked to the parent, each retaining the parent's current stage, if and only if the sublot quantities are each a positive whole number and sum exactly to the parent line's quantity; the parent `BatchLine.PlannedQuantity` is unchanged by the split and by every later independent progression of its sublots.

**Validates: Requirements 4.4, 4.5, 4.6**

### Property 21: Wait_Until is entry time plus expected wait, and gates transition until elapsed or overridden

*For any* stage entry time and expected wait duration, `Wait_Until` equals the entry time plus the duration exactly; a transition requested before `Wait_Until` is rejected with `WaitPeriodActive` unless an Owner supplies a non-empty override reason, in which case the transition proceeds and the reason and actor are recorded in `StageHistory`.

**Validates: Requirements 4.7, 4.8, 4.9**

### Property 22: StageHistory reads back in chronological order

*For any* set of `StageHistory` entries inserted in an arbitrary order, retrieving them for their `BatchLine`/Sublot returns them sorted ascending by timestamp.

**Validates: Requirements 4.12**

### Property 23: Batch completion requires dispositions to sum exactly to each line's quantity

*For any* `BatchLine` and any (accepted, rework, scrap) triple, completion of that line succeeds if and only if each value is a nonnegative whole number and their sum equals the line's quantity; otherwise the completion is rejected and the batch, stock, and pieces are unchanged.

**Validates: Requirements 5.1, 5.2**

### Property 24: Accepted output becomes Workshop stock exactly once, Rework/Scrap never do

*For any* batch completion, the number of `ProductPiece` records created (for a serialized variant) or the quantity of the single Receipt movement line recorded (for a quantity-tracked variant) equals the accepted quantity exactly — never more, never counting rework or scrap — and the resulting `InventoryBalance` increase at the Workshop Location equals the accepted quantity exactly.

**Validates: Requirements 5.3, 5.4, 5.6, 5.14**

### Property 25: Reworked units transition within the snapshot; a repeated or cross-key completion has no further effect

*For any* batch completion that disposes some quantity as Rework, a `StageHistory` transition to an Owner-chosen stage within the batch's `Workflow_Snapshot` is recorded for that quantity; for any batch already completed, a later completion attempt — whether retried under the same key (Property 8) or attempted under a different key — creates no additional piece, movement, or balance change and, when the key differs, is rejected with `BatchAlreadyCompleted`.

**Validates: Requirements 5.7, 5.11**

### Property 26: Event date-range validation is exact

*For any* generated (start, end, setup, load-out) combination, creating or editing an `Event` succeeds if and only if end is not earlier than start, setup (when supplied) is not later than start, and load-out (when supplied) is not earlier than end.

**Validates: Requirements 6.2**

### Property 27: Creating an Event creates exactly one linked Event Location

*For any* created `Event`, exactly one `Location` with type Event and a reference to that Event exists immediately afterward.

**Validates: Requirements 6.4**

### Property 28: Event local times round-trip through their stored timezone, including across DST boundaries

*For any* `Event` timezone and any local wall-clock instant for its start, end, setup, or load-out time — including instants on either side of a daylight-saving transition in that timezone — converting the local time to its stored UTC `datetimeoffset` and back to local time yields the original wall-clock time.

**Validates: Requirements 6.5**

### Property 29: Only legal Event_Status transitions are accepted

*For any* current `Event_Status` and any requested `Event_Status`, the transition is accepted if and only if the pair is in the defined legal-transition set; an illegal transition is rejected and the stored status is unchanged.

**Validates: Requirements 6.6**

### Property 30: Packing template items and their copy into an event's packing plan round-trip and resist later template edits

*For any* set of `PackingTemplateItem` entries spanning products, consumables, and equipment, creating the template and reading it back preserves each item's kind, planned quantity, and instructions; copying the template into an `Event`'s packing plan produces `EventPackingItem` lines with the same kind/quantity, and any edit made to the template after the copy leaves those already-created lines unchanged.

**Validates: Requirements 6.8, 6.9, 6.10**

### Property 31: Staff-facing views exclude every Owner-only field

*For any* `Event`, `Sale`, `EventReconciliation`, or `Packing_List` record carrying randomized values in its Owner-only fields (fees, cost, margin, profit, financial-report figures), the Staff-facing projected view contains none of those fields or values, while the Owner-facing view contains them unchanged.

**Validates: Requirements 6.12, 9.14, 12.14, 14.7, 15.2**

### Property 32: Allocations never move stock and never oversell Available_Stock

*For any* sequence of allocation requests for one variant (or for the same serialized piece), each request is accepted with state Reserved, and never creates a ledger entry or changes a balance, if and only if the running total of active allocations after accepting it does not exceed `Available_Stock` (for a piece: at most one active allocation, and never against a piece that is already sold); otherwise it is rejected with `AllocationExceedsAvailability` or `SerializedPieceUnavailable` and all allocations are unchanged.

**Validates: Requirements 7.1, 7.3, 7.4, 7.5**

### Property 33: Releasing an allocation is the exact inverse of reserving it

*For any* Reserved allocation that is released, its state becomes Released and `Available_Stock` for that variant increases by exactly the released quantity, with no change to any `InventoryBalance`.

**Validates: Requirements 7.8**

### Property 34: Checking a packing checklist item never moves stock

*For any* `EventPackingItem` of any kind (product, consumable, equipment) and any sequence of check/uncheck toggles, every `InventoryBalance` is identical before and after the sequence.

**Validates: Requirements 8.1, 8.5, 8.6**

### Property 35: Packing transfers stock and draws down the allocation exactly once

*For any* valid pack request, the Workshop balance decreases and the Event-Location balance increases by exactly the packed quantity, the item's packed quantity increases by that quantity, and the matching allocation's remaining quantity decreases by that quantity exactly once (never twice for one pack command); a pack request exceeding the packable quantity (bounded by remaining allocation, available Workshop stock, and remaining planned quantity) is rejected and every balance, allocation, and packed quantity is unchanged.

**Validates: Requirements 8.2, 8.3**

### Property 36: Canceling an Event releases only its unfulfilled allocations and never alters Event-Location stock

*For any* `Event` with a mix of fulfilled and unfulfilled allocations, canceling it sets every unfulfilled allocation to Released while leaving every fulfilled allocation and the Event Location's `InventoryBalance` unchanged; a cancel-finalize request is rejected while the Event Location balance is nonzero, and the quantities reported as still needing return equal exactly the current nonzero balances.

**Validates: Requirements 8.9, 8.10**

### Property 37: Payment method is restricted to the enum; card details never persist

*For any* submitted payment-method value, including a value resembling a card number or token, the persisted and returned `Sale.PaymentMethod` is either `Cash`, `Card`, or absent — never an arbitrary string, and never a value derived from the attempted card detail.

**Validates: Requirements 9.2**

### Property 38: A multi-line sale is all-or-nothing on insufficient stock

*For any* sale with two or more lines where at least one line's quantity exceeds the on-hand quantity at the sale Location, the entire sale is rejected and every balance, ledger entry, and sale record is left exactly as it was before the attempt — including lines that would individually have succeeded.

**Validates: Requirements 9.5**

### Property 39: A serialized piece has at most one active Sold disposition across all sale attempts

*For any* sequence of sale attempts naming the same serialized `ProductPiece`, at most one succeeds and results in `Sale_Disposition = Sold`; every other attempt — before or after that success — is rejected with `SerializedPieceUnavailable`.

**Validates: Requirements 9.6**

### Property 40: Sale line validation rejects negative or inconsistent money fields

*For any* generated (unit price, line discount, tax) triple, a sale line is accepted if and only if each value is nonnegative and the discount does not exceed the unit price.

**Validates: Requirements 9.10**

### Property 41: Sale amounts round to the nearest cent

*For any* generated decimal amount, `SaleMoneyRounding.RoundToCents` produces a value with at most two decimal places that differs from the input by less than half a cent, and rounding an already-rounded value is idempotent.

**Validates: Requirements 9.11**

### Property 42: Unknown cost is stored as absent, never as zero

*For any* recorded `Sale` or `SaleLine` in Phase B, `CostSnapshot` is `null`, and it is never serialized or displayed as the numeric value `0`.

**Validates: Requirements 9.13**

### Property 43: A return is accepted only within the remaining sold quantity

*For any* sequence of return requests against one `SaleLine`, a request is accepted if and only if the running total of returned quantity after accepting it does not exceed the line's original sold quantity; otherwise it is rejected and every return record is unchanged.

**Validates: Requirements 10.2**

### Property 44: Restock, Quarantine, and Scrap return dispositions affect exactly the balances their disposition allows

*For any* Restock return, the chosen Location's balance increases by the returned quantity; for any Quarantine return, only the Quarantine Location's balance increases, and that quantity is excluded from `Available_Stock`; for any Scrap return, no saleable balance anywhere increases.

**Validates: Requirements 10.4, 10.5**

### Property 45: A Restock-returned serialized piece can be sold again

*For any* serialized `ProductPiece` that is sold and then returned with disposition Restock, its `Sale_Disposition` becomes `None` and a subsequent new sale of that same piece succeeds.

**Validates: Requirements 10.6**

### Property 46: A sale reversal preserves the original records and compensates only the unreturned quantity

*For any* `Sale` reversed by an Owner, the original `Sale`, `SaleLine`, and ledger entries are unchanged, the compensating movements restore exactly `(sold − returned)` units per line to the pre-sale Location, and a sale that has already been fully reversed is rejected on a further reversal attempt with `SaleAlreadyReversed` and no additional compensating movement is created.

**Validates: Requirements 10.8, 10.10, 10.11**

### Property 47: Lookup is read-only and normalizes its input

*For any* existing SKU, barcode, or piece code and any combination of surrounding whitespace, case variation, and a trailing carriage-return/line-feed terminator, a lookup query for that decorated string returns the same match (including its current on-hand quantities by Location and its archived flag when applicable) as the canonical code, and no record in the system is created or modified by the lookup; a query matching no item returns a not-found result with the same no-side-effect guarantee.

**Validates: Requirements 11.1, 11.2, 11.3, 11.4, 11.6, 11.7**

### Property 48: An approved variance resolution's correction exactly cancels the variance

*For any* approved `Variance_Resolution`, the recorded `Correction` movement's signed quantity equals the variance exactly, so that applying it makes the location's post-correction ledger-replay balance equal the counted quantity.

**Validates: Requirements 12.5**

### Property 49: An Event cannot close while any variant has an unresolved nonzero variance

*For any* generated map of per-variant (variance, has-resolution) pairs for an Event, a close request succeeds if and only if every variant with a nonzero variance has an approved resolution; otherwise the close is rejected and the Event's status is unchanged.

**Validates: Requirements 12.3, 12.4**

### Property 50: A closed Event's reconciliation record matches the values that gated its closure, and never invents or discards stock

*For any* `Event` that closes successfully, the persisted `EventReconciliation`/`EventReconciliationLine` opening, movement-total, expected, counted, variance, and resolution fields equal the values computed during the close gate for every variant; closing never changes any `InventoryBalance` except the explicit variance-resolution corrections, and any remaining nonzero Event-Location balance after closing equals the quantities listed as still needing return or disposition.

**Validates: Requirements 12.7, 12.8, 12.9**

### Property 51: A closed Event rejects new sales against its Location

*For any* `Event` whose status is Closed, a sale attempt against that Event's Location is rejected with `EventClosed` regardless of quantity or price, and no balance changes.

**Validates: Requirements 12.10**

### Property 52: An end-to-end pack/sell/donate/count/return/close sequence reconciles to the ledger

*For any* randomized sequence composed of pack, sale, donation, ending count, return, and close operations against one Event, the resulting `EventReconciliation` per-variant quantities equal the ledger-replay balance (Property 2) for that variant and Event Location at the time of closing.

**Validates: Requirements 12.13**

### Property 53: The Dashboard's upcoming-events list is exactly the future events, sorted by start time

*For any* set of events with randomized start times relative to an injected "now," the Dashboard's upcoming-events list contains exactly the events whose start time is at or after "now," sorted ascending by start time.

**Validates: Requirements 13.1**

### Property 54: The Dashboard's batch overdue and due-before-next-event flags are exact

*For any* set of `ProductionBatch` target dates relative to an injected "now" and the next upcoming Event's start time, a batch is flagged overdue if and only if its target date is earlier than "now," and flagged due-before-next-event if and only if its target date is earlier than the next event's start time.

**Validates: Requirements 13.2**

### Property 55: The packing/stock shortage formula is exact

*For any* (planned quantity, packed quantity, eligible Available_Stock) triple, the calculated shortage equals `max(0, planned − packed − eligibleAvailableStock)`.

**Validates: Requirements 7.10, 8.11, 13.4**

### Property 56: Missing Equipment and unpacked Consumables are exactly the unchecked items

*For any* upcoming Event with randomized Equipment/Consumable checklist states, the Dashboard's and Packing_List's "missing"/"unpacked" lists equal exactly the items whose checked/packed state is false.

**Validates: Requirements 13.5**

### Property 57: A search term drawn from a record's own SKU, piece code, name, or Event name finds that record

*For any* generated catalog of variants, pieces, and events and any search term equal to one of their own SKU, piece code, product name, or Event name values, the search results for that term include the originating record.

**Validates: Requirements 13.6**

### Property 58: A Packing_List groups every item under its correct kind with its fields intact

*For any* Event packing plan with randomized items across products, consumables, and equipment, the retrieved Packing_List contains every item exactly once, grouped under its correct item kind, with its planned, allocated, packed, and checklist fields unchanged from the stored record.

**Validates: Requirements 14.1**

---

## Error Handling

Error handling follows coding-standards §6 and reuses Phase A's HTTP/ProblemDetails conventions unchanged (see Phase A design "Error Handling"). Phase B adds only the error codes listed in API Design above; no new error-handling *mechanism* is introduced.

- **Expected business failures** (insufficient stock, archived record, wait period active, disposition incomplete, batch already completed, event closed, variance unresolved, return exceeds sold quantity, sale already reversed, idempotency conflict, stale version, forbidden) are modeled as `Result`/`Result<T>` carrying the listed `ErrorCode` values and translated to ProblemDetails with a stable code and correlation ID at the API boundary — the same `ProblemDetailsBuilder`/`ErrorCodeHttpMapping` Phase A built, extended with the new switch cases.
- **Unexpected failures throw.** A broken invariant (for example, a `CompleteBatchAsync` call finding a batch already completed under its own idempotency reference but with mismatched line counts) is a programming-logic failure, not a business outcome, and throws `InvalidOperationException` per the pattern in `IdempotencyPipeline.ExecuteAsync`'s default-switch-case.
- **Atomicity.** Every Phase B write that spans more than one table (stock command + balance update; batch completion + piece creation + receipt; pack + transfer + allocation drawdown; sale + movement; return/reversal + compensating movement; event close + reconciliation) runs inside one `ITransactionRunner`-managed transaction (Phase A's `EfTransactionRunner`, generalized — see Testing Strategy). A failure after a partial write rolls back the whole transaction; the idempotency record is only completed after a successful commit, so a crash mid-write leaves no idempotency result to replay and no partial ledger/balance change.
- **Concurrency.** Optimistic-concurrency conflicts on edits (workflow edit, stage transition, event edit, allocation edit/release) surface as `412` via the existing `IConcurrentUpdateExecutor`. True write-write races on a *shared counter* (balance consumption, allocation availability, serialized-piece sale) are additionally serialized at the SQL statement level (conditional `UPDATE ... WHERE Quantity >= @requested`) so the loser gets a deterministic `InsufficientStock`/`AllocationExceedsAvailability`/`SerializedPieceUnavailable` business failure rather than a retry-the-whole-request concurrency exception.
- **No swallowed exceptions; no success after a failed write.** Every stock-command and sale-command use case either returns a `Result.Failure` before any write, or lets a mid-transaction exception propagate to the `ITransactionRunner`'s rollback-and-rethrow path.

---

## Testing Strategy

Mapped to coding-standards §7. xUnit is the default; CsCheck (already pinned at 4.9.1) runs each Correctness Property above at a minimum of 100 iterations; tests verify observable behavior and invariants, never private call order.

### Test layers

- **Unit (domain):** every pure policy above (`MovementQuantityPolicy`, `BalanceProjectionPolicy`, `AvailableStockPolicy`, `PieceLocationPolicy`, `WorkflowSnapshotPolicy`, `SublotSplitPolicy`, `WaitUntilPolicy`, `QualityDispositionPolicy`, `EventDateRangePolicy`, `EventStatusTransitionPolicy`, `AllocationAvailabilityPolicy`, `PackQuantityPolicy`, `PackingShortagePolicy`, `SaleLineValidationPolicy`, `SaleMoneyRounding`, `ReturnQuantityPolicy`, `SaleReversalPolicy`, `EventReconciliationPolicy`, `StaffFieldExclusionPolicy`) is tested directly with ordinary values — no `DbContext`, no `HttpContext`, no application startup.
- **Unit (application):** each use case (`CompleteProductionBatchUseCase`, `PackEventItemUseCase`, `RecordSaleUseCase`, `CloseEventUseCase`, etc.) is tested with hand-written fakes for `IStockCommandService`, `IInventoryReader`, `IAllocationStore`, and an injected `FakeTimeProvider` (`Microsoft.Extensions.TimeProvider.Testing`, already referenced in `UnitTests.csproj`). Covers success, rejection, boundary, cancellation, and failure cases per coding-standards §7.
- **Property tests (CsCheck, ≥100 iterations, in `UnitTests` where the subject is a pure function or a fake-backed use case; in `IntegrationTests` where the property requires a real transaction or real concurrency):** Properties 1–9, 11–45, 47–51, 53–58 run against pure policies or fake-backed use cases in `UnitTests`. Properties 10 (concurrent oversell) and 52 (end-to-end reconciliation sequence) run in `IntegrationTests` against real SQL Server because they depend on actual transactional serialization and a realistic multi-command sequence; Property 46's reversal/partial-return interaction is likewise integration-tested because it spans the sale, return, and reversal transactions together.
- **Integration (real SQL Server, actual migrations):** every database-level constraint added in Data Models (nonnegative balance, positive line quantity, unique active Sold disposition, unique Event Location per Event, FK presence, no cascade delete) gets 1–3 example-based tests that attempt the forbidden write and assert the database itself rejects it — never EF InMemory (coding-standards §6, §7). The master-specification acceptance scenarios map directly to integration/acceptance tests:

  | Master scenario | Exercises |
  |---|---|
  | 1 (mixed-output batch) | Property 23, 24, 25 end-to-end against SQL Server |
  | 2 (split line, independent progress) | Property 20 |
  | 3 (allocate to two events, reject conflict) | Property 32 |
  | 4 (concurrent last-unit sale) | Property 10, 39 |
  | 5 (retry sale/completion) | Property 8 |
  | 6 (reverse + partial return) | Property 43, 44, 46 |
  | 7 (pack/sell/donate/count/return/close) | Property 52 |
  | 10/11 (Staff/unauthenticated exclusion) | Property 31; a parameterized route-enumeration test asserts 401 for every Phase B route without a session |
  | 13 (stale edit refresh prompt) | Phase A's existing stale-edit integration test, re-run against a Phase B aggregate (e.g. `Event`) |
  | 15 (mobile packing/sale flow) | Playwright, see Browser layer below |

- **Component (bUnit):** Blazor views for the workshop board, stock entry, event allocation/packing/sale-entry/count/return/close screens, and the phone packing checklist — including the "show checked only after API confirms" and "unsaved/error state when API is unreachable" behaviors (requirements 14.5, 14.6, 16.5, 16.6), which are example-based component tests, not properties, per the prework analysis.
- **Browser (Playwright):** a small set of Phase B workflows — complete a packing-to-sale flow in a narrow mobile viewport using only keyboard/accessible controls (master scenario 15) and one stale-edit refresh-prompt flow reused from Phase A.
- **Performance:** Phase B read/mutation latency (stock, sale, dashboard) is measured on real SQL Server with seeded data and 10 concurrent users against the existing p95 targets (<500 ms read, <1 s mutation) on the Phase A-declared Reference_Environment — reusing Phase A's `LatencyStatisticsTests` harness, not a new one.

### Implementation note: generalizing `ITransactionRunner`

Phase A's `ITransactionRunner` currently lives in `PenguinPlank.Application.CatalogImport` because it was introduced for the import pipeline. Phase B's stock command service, batch completion, packing, and sale/return/reversal use cases need the identical "run work in one transaction, commit on success, roll back and return/rethrow on failure" contract. Rather than duplicating it, Phase B **moves** the interface (unchanged signature) to `PenguinPlank.Application.Common` and updates the one existing `CatalogImport` consumer's `using` — a mechanical relocation, not a new abstraction, keeping with coding-standards §2's "do not add interfaces to every class" by reusing the existing narrow interface instead of inventing `IInventoryTransactionRunner`, `IProductionTransactionRunner`, etc.
