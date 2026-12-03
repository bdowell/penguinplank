# Implementation Plan: Penguin Plank — Phase B (Workshop, Stock and Market Operations)

## Overview

This plan converts the approved Phase B design into incremental, test-driven C# (.NET 10 / ASP.NET Core 10 / EF Core 10 / Blazor WebAssembly / SQL Server 2025 Express) work. It implements requirements R02, R03, R04 and the Phase B portion of R09 (plan items B1 to B6). It activates the Section 6 entities that Phase A modeled as designed-only and reuses the Phase A foundations without redefining them: `IdempotencyPipeline`/`IIdempotencyStore`, ETag and `IConcurrentUpdateExecutor`, `AuditSaveChangesInterceptor`/`IAuditSink`, `Result`/`ErrorCode`/`ProblemDetailsBuilder`, `PageRequest`/`Page<T>`, `TimeProvider`/`LocalDateConverter`, `ITransactionRunner`, `ArchivedMasterDataPolicy`, authorization policies, and the Blazor shell and typed API client.

Sequence (per master spec Phase B): shared foundations and B1 stock ledger, balances, schema migration, and atomic `IStockCommandService` first (tasks 1 to 5), then B2 production (6 to 7), B3 markets (8 to 9), B4 sales, returns, reversal, lookup, and reconciliation (10 to 11), B5 dashboard, search, and packing list (12), cross-cutting security and properties (13 to 15), browser UI (16), B6 acceptance, performance, and backup verification (17), and a final checkpoint (18). No packing, sale, or browser task precedes the B1 stock command service.

Scope limits honored throughout:
- No costing, cost assignment, cost calculation, or event expenses (Phase C). Existing cost fields are carried unchanged and never shown to Staff. Sale cost snapshots stay `NULL`, never `0`.
- Dashboard delivers only next markets, production deadlines, and stock and packing shortages. No listing backlog, wholesale follow-up, event contribution, or costing-gap panels.
- No CSV/external-sales import, report exports, concrete connectors, camera scanning, payments, offline writes, or customer features.

Testing follows coding-standards §7: xUnit, hand-written fakes, injected `TimeProvider`, CsCheck (pinned 4.9.1) for the 58 correctness properties at 100 or more iterations, bUnit for components, Playwright for browser workflows, and real SQL Server with actual migrations for relational, transactional, and concurrency evidence (never EF InMemory). Code follows coding-standards §4 naming and §8 formatting; run `dotnet format --verify-no-changes`, build with warnings as errors, and tests at each checkpoint.

Conventions:
- Tasks marked `*` are optional (tests and verification) and may be skipped for a faster MVP. Non-`*` tasks are required.
- Property-test sub-tasks reference the design's **Property {n}** and tag tests `Feature: penguin-plank-phase-b, Property {n}: {text}`.
- Requirement references use the Phase B requirement numbers (for example 2.8 is Requirement 2, criterion 8).

---

## Tasks

- [x] 1. Establish shared Phase B foundations
  - [x] 1.1 Relocate `ITransactionRunner` to `PenguinPlank.Application.Common`
    - Move the interface and its EF implementation unchanged in signature from `PenguinPlank.Application.CatalogImport`; update the existing catalog-import consumer's usings and composition registration.
    - Do not introduce module-specific transaction runner interfaces.
    - _Requirements: 1.7, 1.8, 5.12, 5.13_
  - [x] 1.2 Add Phase B business error codes and HTTP mapping
    - Extend the existing `ErrorCode` enum and `ErrorCodeHttpMapping` with InsufficientStock (409), SerializedPieceUnavailable (409), AllocationExceedsAvailability (409), IllegalStateTransition (409), WaitPeriodActive (409), DispositionIncomplete (400), BatchAlreadyCompleted (409), EventClosed (409), VarianceUnresolved (409), ReturnExceedsSoldQuantity (400), SaleAlreadyReversed (409).
    - Reuse existing Validation, ArchivedRecord, Forbidden, StaleVersion, IdempotencyConflict, and NotFound codes; keep `ProblemDetailsBuilder` unchanged.
    - _Requirements: 15.8, 15.9_
  - [x] 1.3 Add shared Phase B domain enums and value types
    - Add `MovementType` (Receipt, Transfer, Sale, Return, Damage, Donation, Correction), `LocationType` (Workshop, Event, Quarantine), `AllocationState` (Reserved, Fulfilled, Released), `EventStatus` (Planned, Applied, Accepted, InProgress, Closed, Canceled), `SaleDisposition` (None, Sold, Returned), `ReturnDisposition` (Restock, Quarantine, Scrap), `QualityDisposition` (Accepted, Rework, Scrap), `PaymentMethod` (Cash, Card), packing item kind (Product, Consumable, Equipment), and the `SignedMovementLine`/`SignedMovementTotals` records.
    - Domain only; no EF Core, ASP.NET Core, HTTP, UI, or file I/O dependencies.
    - _Requirements: 1.2, 6.10, 9.2, 10.1, 17.10_
  - [x]* 1.4 Write unit tests for the Phase B error-code mapping
    - Verify each new code maps to its documented status and renders a ProblemDetails with the stable code and a correlation identifier.
    - _Requirements: 15.8, 15.9_

- [x] 2. Implement B1 pure inventory domain policies
  - [x] 2.1 Implement the inventory policies in `PenguinPlank.Domain.Inventory`
    - `MovementQuantityPolicy.ValidateWholePositive`, `BalanceProjectionPolicy.Replay` (signed-sum ledger replay), `AvailableStockPolicy.CalculateAvailable`, and `PieceLocationPolicy.ValidateSourceMatchesCurrentLocation`.
    - Pure static functions with explicit inputs returning `Result`; no I/O.
    - _Requirements: 1.3, 1.9, 1.11, 1.12, 7.2_
  - [x]* 2.2 Write property test for movement quantity validation
    - **Property 1: Movement line quantity must be a positive whole number**
    - **Validates: Requirements 1.3**
  - [x]* 2.3 Write property test for ledger replay
    - **Property 2: Ledger replay equals the projected balance**
    - **Validates: Requirements 1.9, 12.1, 12.2, 12.12**

- [x] 3. Deliver the B1 schema migration and reference data
  - [x] 3.1 Add the inventory additive EF configuration and migration
    - `CHECK (Quantity > 0)` on `InventoryMovementLine`; `CHECK (Quantity >= 0)` on `InventoryBalance`; unique `(VariantId, LocationId)` balance; unique location code; filtered unique index on `Location.EventId` where `Type = 'Event'`.
    - `ProductPiece.CurrentLocationId` (nullable FK to Locations) and `SaleDisposition` (default `None`) with filtered unique index where `SaleDisposition = 'Sold'`; `InventoryAllocation.State` constrained to Reserved/Fulfilled/Released plus `FulfilledQuantity int NOT NULL DEFAULT 0`; positive-quantity checks on allocations.
    - Indexes: `InventoryMovementLine (PieceId)` filtered not null, `InventoryAllocation (EventId, VariantId)`.
    - Enforce FKs with no cascade delete on ledger history; additive migration only, applied as a reviewed deployment step (no auto-migrate).
    - _Requirements: 1.4, 1.5, 1.6, 1.11, 17.1, 17.2, 17.3, 17.4, 17.5, 17.6_
  - [x] 3.2 Seed Phase B reference data through the deployment step
    - Idempotently seed the Workshop Location, the default Quarantine Location, and the default board Workflow_Template (planned, glue-up, flatten/dimension, CNC/detailing, sanding, grain raising, final sanding, oiling, conditioning, quality check, ready) as editable reference data.
    - Never seed demonstration stock or sales in production; mark any development/test example data clearly and keep it out of production by default.
    - _Requirements: 1.10, 3.1, 17.7, 17.8_
  - [x]* 3.3 Write integration tests for B1 schema constraints against real SQL Server
    - Using actual migrations, attempt forbidden writes and assert the database rejects them: negative balance, zero movement quantity, duplicate balance pair, duplicate location code, second Event Location per Event, duplicate active Sold piece, update/delete of ledger rows blocked, no cascade delete.
    - _Requirements: 1.4, 1.5, 17.2, 17.3, 17.4_

- [x] 4. Implement B1 atomic stock command services
  - [x] 4.1 Define Application contracts for stock commands and reads
    - `IStockCommandService` (Receive, Transfer, Adjust, RecordDamageOrDonation, RecordSaleMovement, RecordReturn, RecordCorrection), `IInventoryReader`, request/view records, and `InventoryBalanceQuery`/`InventoryMovementQuery`; all methods take `ActorContext` and `CancellationToken` and return `Result`.
    - Contracts project gets versioned request/response DTOs for stock endpoints.
    - _Requirements: 2.1, 2.2, 2.3, 2.6, 2.12, 15.7_
  - [x] 4.2 Implement `EfStockCommandService` in Infrastructure
    - Run each command inside `ITransactionRunner`: validate pure policies, archived master data via `ArchivedMasterDataPolicy`, piece current-Location match; append movement and lines; apply conditional balance updates (`Quantity >= @qty`) so a zero-row result maps to InsufficientStock; update `ProductPiece.CurrentLocationId` in the same transaction.
    - Carry existing cost fields unchanged through Transfer movements; calculate no cost. Make ledger rows append-only (no update/delete path or guard).
    - Roll back fully on any failure so no partial effect remains.
    - _Requirements: 1.1, 1.3, 1.4, 1.5, 1.6, 1.7, 1.8, 1.11, 1.12, 1.13, 1.15, 2.1, 2.2, 2.3, 2.6, 2.10, 8.12_
  - [x] 4.3 Update `EfCatalogVariantStore.GetVariantFacts` to report real stock history
    - Replace the hardcoded `false` with an existence query on `InventoryMovementLine` so the Phase A `TrackingModeChangePolicy` restriction takes effect after the first movement.
    - _Requirements: 1.14_
  - [x] 4.4 Implement inventory use cases with idempotency, authorization, and audit
    - Receive, Transfer, Adjust (Owner only, signed quantity, non-empty reason), Damage, and Donation use cases wrapped by the existing `IdempotencyPipeline`; reject Staff adjustments with Forbidden and missing reasons with Validation before any write.
    - Record the Actor and an AuditEntry for each command through the existing audit interceptor.
    - _Requirements: 2.1, 2.3, 2.4, 2.5, 2.6, 2.7, 2.8, 2.9, 2.13, 15.3, 15.4_
  - [x] 4.5 Implement `IInventoryReader` list queries and ledger replay
    - Balances and movements filtered by variant, Location, Movement_Type, and date range with stable sort, default page 50, maximum 200, and total count; `ReplayBalanceAsync` for the reconciliation check.
    - _Requirements: 1.9, 2.12_
  - [x] 4.6 Add stock endpoints, DTO allowlists, and composition registration
    - `GET /inventory/balances`, `/inventory/movements`; `POST /inventory/receipts`, `/transfers`, `/adjustments` (Owner policy), `/damage`, `/donations`; require `Idempotency-Key` via `MutationHeaders`; expose balance Row_Version as ETag; expose no endpoint that updates or deletes a balance.
    - Register services in an `InventoryServiceCollectionExtensions` composition extension; no service locator use.
    - _Requirements: 2.7, 2.11, 2.12, 2.14, 15.1, 15.7_
  - [x]* 4.7 Write property test for decreasing stock commands
    - **Property 3: A decreasing stock command never drives a balance below zero**
    - **Validates: Requirements 1.6, 2.2, 2.6, 8.7, 8.8, 9.5**
  - [x]* 4.8 Write property test for increasing stock commands
    - **Property 4: A receiving/correcting stock command increases a balance by exactly the signed quantity**
    - **Validates: Requirements 2.1, 2.3, 10.3**
  - [x]* 4.9 Write property test for transfers
    - **Property 5: Transfer preserves total quantity across locations**
    - **Validates: Requirements 2.2, 8.2, 8.7**
  - [x]* 4.10 Write integration property test for concurrent consumption on real SQL Server
    - **Property 10: Concurrent commands consuming the same balance never oversell**
    - **Validates: Requirements 2.10, 7.6, 9.7**
  - [x]* 4.11 Write property test for serialized piece location
    - **Property 11: A serialized piece has exactly one current Location, equal to its latest movement's destination**
    - **Validates: Requirements 1.11, 1.12, 8.12**
  - [x]* 4.12 Write property test for the stock-history flag
    - **Property 13: Recording the first movement for a variant flips its stock-history flag permanently**
    - **Validates: Requirements 1.14**
  - [x]* 4.13 Write property test for cost carry-through on transfer
    - **Property 14: Cost fields are carried unchanged through a transfer, never recalculated**
    - **Validates: Requirements 1.15**
  - [x]* 4.14 Write integration tests for atomicity and the append-only ledger
    - Real SQL Server: a mid-command failure leaves no movement or balance change; idempotent retry of a receipt writes nothing new; ledger update/delete attempts are rejected; archived variant/piece commands are rejected.
    - _Requirements: 1.4, 1.7, 1.8, 1.13, 2.8_

- [x] 5. Checkpoint - B1 stock ledger verified
  - Ensure the solution builds with warnings as errors, `dotnet format --verify-no-changes` passes, migrations apply to a fresh SQL Server, and all tests pass. Ask the user if questions arise.
  - _Requirements: 1.1 to 1.15, 2.1 to 2.14, 17.1 to 17.8_

- [x] 6. Implement B2 production workflows, batches, and completion
  - [x] 6.1 Implement the production domain policies in `PenguinPlank.Domain.Production`
    - `WorkflowSnapshotPolicy` (capture, validate stage in snapshot), `SublotSplitPolicy`, `WaitUntilPolicy` (calculate and validate transition with Owner override reason), `QualityDispositionPolicy`.
    - Pure functions with explicit instants and inputs; no `DateTime.UtcNow`.
    - _Requirements: 3.4, 4.2, 4.4, 4.5, 4.7, 4.8, 4.9, 5.1, 5.2_
  - [x] 6.2 Add the production additive EF configuration and migration
    - `ProductionBatchLine.ParentBatchLineId` (self FK) and `WaitUntilUtc`; `ProductionBatch` completion token set once on first completion; index `ProductionBatchLine (CurrentStageId, ProductionBatchId)`; reuse the existing immutable `WorkflowSnapshot` column; no cascade delete of `StageHistory`.
    - _Requirements: 3.4, 4.4, 4.7, 5.11, 17.1, 17.4, 17.6_
  - [x] 6.3 Implement workflow template store, use cases, and endpoints
    - `GET/POST /production-workflows`; Owner create/edit with stages omitted, reordered, optional wait durations, and required Row_Version via `If-Match`.
    - _Requirements: 3.1, 3.2_
  - [x] 6.4 Implement batch creation use case, store, and endpoints
    - Require target date, priority, workflow, and at least one line with a non-archived variant and positive whole quantity; reject target date earlier than planned start; capture the immutable Workflow_Snapshot at start; set each line's initial stage to the snapshot's first stage; record Actor and timestamp; keep WIP out of any `InventoryBalance`.
    - _Requirements: 3.3, 3.4, 3.5, 3.6, 3.7, 3.8, 15.4_
  - [x] 6.5 Implement stage transition, split, wait, override, and correction use cases
    - Button-driven transition with `If-Match`; append `StageHistory` (prior stage, new stage, Actor, timestamp, note); reject stages outside the snapshot; split into sublots summing to the parent; set `WaitUntilUtc` on entering a waiting stage; reject early transitions with WaitPeriodActive unless the Owner supplies a non-empty override reason; Owner correction appends a correction entry preserving prior history.
    - _Requirements: 4.1, 4.2, 4.3, 4.4, 4.5, 4.6, 4.7, 4.8, 4.9, 4.10, 4.11_
  - [x] 6.6 Implement the retry-safe batch completion use case
    - Require dispositions summing to each line and sublot quantity; create one `ProductPiece` per accepted unit with one Receipt line per piece (serialized) or one Receipt line for the accepted quantity (quantity-tracked) at the Workshop via `IStockCommandService`; reference the CareProfileVersion in effect; leave piece story Draft; send Rework back to an Actor-selected snapshot stage; record Scrap quantity, Actor, timestamp, reason.
    - Wrap in `IdempotencyPipeline` and `ITransactionRunner`; reject a second completion under a different key with BatchAlreadyCompleted; roll back fully on partial failure.
    - _Requirements: 5.1, 5.2, 5.3, 5.4, 5.5, 5.6, 5.7, 5.8, 5.9, 5.10, 5.11, 5.12, 5.13, 5.14_
  - [x] 6.7 Implement production list queries, StageHistory read, endpoints, and composition
    - `GET/POST /production-batches` with status, priority, target-date range, and variant filters, stable sort, paging 50/200, and total count; `POST /production-batches/{id}/lines/{lineId}/transition`, `/split`, `/complete`; StageHistory returned chronologically; register in `ProductionServiceCollectionExtensions`.
    - _Requirements: 3.9, 4.11, 4.12, 5.9, 15.1, 15.7_
  - [x]* 6.8 Write property test for batch creation validity
    - **Property 16: Batch creation is accepted only when every line is valid**
    - **Validates: Requirements 3.3, 3.6**
  - [x]* 6.9 Write property test for immutable workflow snapshots
    - **Property 17: Starting a batch snapshots its workflow immutably**
    - **Validates: Requirements 3.4, 3.5, 3.7**
  - [x]* 6.10 Write property test that work-in-progress stays out of stock
    - **Property 18: Work-in-progress never appears in a finished-stock balance**
    - **Validates: Requirements 3.8**
  - [x]* 6.11 Write property test for append-only, snapshot-scoped transitions
    - **Property 19: A stage transition is append-only and snapshot-scoped**
    - **Validates: Requirements 4.1, 4.2, 4.10, 5.8**
  - [x]* 6.12 Write property test for sublot splitting
    - **Property 20: Splitting a batch line preserves total quantity**
    - **Validates: Requirements 4.4, 4.5, 4.6**
  - [x]* 6.13 Write property test for wait gating
    - **Property 21: Wait_Until is entry time plus expected wait, and gates transition until elapsed or overridden**
    - **Validates: Requirements 4.7, 4.8, 4.9**
  - [x]* 6.14 Write property test for StageHistory ordering
    - **Property 22: StageHistory reads back in chronological order**
    - **Validates: Requirements 4.12**
  - [x]* 6.15 Write property test for disposition sums
    - **Property 23: Batch completion requires dispositions to sum exactly to each line's quantity**
    - **Validates: Requirements 5.1, 5.2**
  - [x]* 6.16 Write property test for exactly-once accepted output
    - **Property 24: Accepted output becomes Workshop stock exactly once, Rework/Scrap never do**
    - **Validates: Requirements 5.3, 5.4, 5.6, 5.14**
  - [x]* 6.17 Write property test for rework and repeated completion
    - **Property 25: Reworked units transition within the snapshot; a repeated or cross-key completion has no further effect**
    - **Validates: Requirements 5.7, 5.11**
  - [x]* 6.18 Write integration tests for production scenarios on real SQL Server
    - Master scenario 1: mixed-output board batch with pieces received once, rework outside saleable stock, scrap recorded. Master scenario 2: split a line, advance parts independently, planned quantity unchanged. Add a completion rollback test and a stale-ETag transition test.
    - _Requirements: 18.1, 18.2, 5.12, 5.13, 4.3_

- [x] 7. Checkpoint - B2 production verified
  - Ensure the solution builds with warnings as errors, formatting passes, and all unit, property, and integration tests pass. Ask the user if questions arise.
  - _Requirements: 3.1 to 3.9, 4.1 to 4.12, 5.1 to 5.14_

- [x] 8. Implement B3 events, packing templates, allocations, and packing
  - [x] 8.1 Implement the markets domain policies in `PenguinPlank.Domain.Markets`
    - `EventDateRangePolicy`, `EventStatusTransitionPolicy`, `AllocationAvailabilityPolicy`, `PackQuantityPolicy`, `PackingShortagePolicy` (`max(0, planned - packed - eligibleAvailableStock)`).
    - _Requirements: 6.2, 6.6, 7.2, 7.3, 8.3, 8.11, 13.4_
  - [x] 8.2 Add the markets additive EF configuration and migration
    - `EventPackingItem.AllocationId` FK to `InventoryAllocations`; Event date-range check constraint; positive planned and packed quantity checks; `Event (StartDate)` index confirmed; no cascade delete of allocation or reconciliation history.
    - _Requirements: 8.2, 17.1, 17.4, 17.5, 17.6, 17.9_
  - [x] 8.3 Implement Event use cases, store, and endpoints
    - `GET/POST /events`, `PATCH /events/{id}` (requires `If-Match`), `POST /events/{id}/status`; require name, venue, timezone, start, and end; create one linked Event Location with a unique code on creation; public description defaults to Draft and is stored separately; interpret times via the Event timezone and `LocalDateConverter`; legal status transitions only; list filters by status and date range with paging 50/200 and total count; Staff projection excludes Owner-only fee fields.
    - _Requirements: 6.1, 6.2, 6.3, 6.4, 6.5, 6.6, 6.7, 6.11, 6.12_
  - [x] 8.4 Implement packing templates and event packing-plan copy
    - `GET/POST /packing-templates` with product, Consumable, and Equipment item kinds, planned quantities, and instructions; copy template items into `EventPackingItem` lines with no continuing dependency on later template edits; `GET /events/{id}/packing-items`.
    - _Requirements: 6.8, 6.9, 6.10_
  - [x] 8.5 Implement allocation use cases, store, and endpoints
    - `GET/POST /events/{id}/allocations`, `POST /allocations/{id}/release`; compare against Available_Stock minus active allocations across Events; at most one active allocation per piece and none for sold pieces; serialize concurrent allocations at the statement level; require `Idempotency-Key` on create and `If-Match` on edit/release; never write ledger entries or change balances; list planned, allocated, packed, and shortage per variant.
    - _Requirements: 7.1, 7.2, 7.3, 7.4, 7.5, 7.6, 7.7, 7.8, 7.9, 7.10_
  - [x] 8.6 Implement pack, check, return-stock, and cancel use cases and endpoints
    - `POST /packing-items/{id}/pack` as a Workshop to Event transfer via `IStockCommandService` that draws down the allocation exactly once and records packed quantity; `POST /packing-items/{id}/check` records checklist state only (Equipment and Consumables never touch stock); `POST /events/{id}/return-stock` supports partial Event to Workshop transfers; `POST /events/{id}/cancel` releases unfulfilled allocations, leaves Event Location balance unchanged, and lists quantities still to return before the final canceled state; require `Idempotency-Key` on pack, return-stock, and allocation commands.
    - _Requirements: 8.1, 8.2, 8.3, 8.4, 8.5, 8.6, 8.7, 8.8, 8.9, 8.10, 8.11, 8.12_
  - [x]* 8.7 Write property test for Event date-range validation
    - **Property 26: Event date-range validation is exact**
    - **Validates: Requirements 6.2**
  - [x]* 8.8 Write property test for the linked Event Location
    - **Property 27: Creating an Event creates exactly one linked Event Location**
    - **Validates: Requirements 6.4**
  - [x]* 8.9 Write property test for timezone and DST round trip
    - **Property 28: Event local times round-trip through their stored timezone, including across DST boundaries**
    - **Validates: Requirements 6.5**
  - [x]* 8.10 Write property test for legal Event_Status transitions
    - **Property 29: Only legal Event_Status transitions are accepted**
    - **Validates: Requirements 6.6**
  - [x]* 8.11 Write property test for packing template copy
    - **Property 30: Packing template items and their copy into an event's packing plan round-trip and resist later template edits**
    - **Validates: Requirements 6.8, 6.9, 6.10**
  - [x]* 8.12 Write property test for allocation limits
    - **Property 32: Allocations never move stock and never oversell Available_Stock**
    - **Validates: Requirements 7.1, 7.3, 7.4, 7.5**
  - [x]* 8.13 Write property test for allocation release
    - **Property 33: Releasing an allocation is the exact inverse of reserving it**
    - **Validates: Requirements 7.8**
  - [x]* 8.14 Write property test that checklist toggles never move stock
    - **Property 34: Checking a packing checklist item never moves stock**
    - **Validates: Requirements 8.1, 8.5, 8.6**
  - [x]* 8.15 Write property test for packing transfers
    - **Property 35: Packing transfers stock and draws down the allocation exactly once**
    - **Validates: Requirements 8.2, 8.3**
  - [x]* 8.16 Write property test for Event cancellation
    - **Property 36: Canceling an Event releases only its unfulfilled allocations and never alters Event-Location stock**
    - **Validates: Requirements 8.9, 8.10**
  - [x]* 8.17 Write integration tests for market scenarios on real SQL Server
    - Master scenario 3: allocate to two Events and reject the conflicting allocation, including two concurrent allocation commands. Add a pack-with-retry test and a stale-ETag Event edit returning 412 (master scenario 13 for a Phase B aggregate).
    - _Requirements: 18.3, 18.9, 7.6, 8.4_

- [x] 9. Checkpoint - B3 markets verified
  - Ensure the solution builds with warnings as errors, formatting passes, and all unit, property, and integration tests pass. Ask the user if questions arise.
  - _Requirements: 6.1 to 6.12, 7.1 to 7.10, 8.1 to 8.12_

- [x] 10. Implement B4 sales, returns, reversals, and item lookup
  - [x] 10.1 Implement the sales domain policies in `PenguinPlank.Domain.Sales`
    - `SaleLineValidationPolicy`, `SaleMoneyRounding` (single centralized cents rounding), `ReturnQuantityPolicy`, `SaleReversalPolicy`, plus a `SaleDispositionPolicy` for the one-active-Sold rule.
    - _Requirements: 9.6, 9.10, 9.11, 10.2, 10.10, 10.11_
  - [x] 10.2 Add the sales additive EF configuration and migration
    - `Sale.PaymentMethod` constrained to Cash/Card (nullable, no card details stored); `SaleReturnLine` disposition constrained to Restock/Quarantine/Scrap; linked reversal reference on `Sale`; `CostSnapshot` left nullable; indexes `SaleLine (VariantId)` and `Sale (EventId)`; no cascade delete.
    - _Requirements: 9.2, 9.13, 10.1, 10.8, 17.1, 17.4_
  - [x] 10.3 Implement the record-sale use case, store, and endpoints
    - `POST /sales`, `GET /sales/{id}`; require sale date, channel, and at least one valid line; consume stock from the Event Location when an Event is named, else the stated Location; one transaction for Sale, SaleLine, and Sale movement via `IStockCommandService.RecordSaleMovementAsync`; reject the entire sale on any insufficient line; one active Sold disposition per serialized piece; reject archived records and closed Events; require `Idempotency-Key`; round money to cents; leave cost snapshot `NULL`; record Actor, timestamp, and AuditEntry; Staff view excludes cost, margin, and profit.
    - _Requirements: 9.1, 9.2, 9.3, 9.4, 9.5, 9.6, 9.7, 9.8, 9.9, 9.10, 9.11, 9.12, 9.13, 9.14, 9.15, 12.10_
  - [x] 10.4 Implement the record-return use case, store, and endpoint
    - `POST /sales/{id}/returns`; require original SaleLine, positive whole quantity, refund, and disposition; reject cumulative returns above sold quantity; Restock increases Workshop or Event Location balance as selected; Quarantine increases the Quarantine Location and stays ineligible for Available_Stock; Scrap records quantity and reason without raising saleable balances; a Restocked serialized piece ends its Sold disposition; require `Idempotency-Key`; single transaction with AuditEntry.
    - _Requirements: 10.1, 10.2, 10.3, 10.4, 10.5, 10.6, 10.7, 10.13_
  - [x] 10.5 Implement the Owner-only sale reversal use case, store, and endpoint
    - `POST /sales/{id}/reversal`; create a linked reversal and compensating movements for only the unreturned quantity per line; leave original Sale, SaleLine, and ledger rows unchanged; reject Staff with Forbidden and a second full reversal with SaleAlreadyReversed; require `Idempotency-Key`; single transaction with AuditEntry.
    - _Requirements: 10.8, 10.9, 10.10, 10.11, 10.12, 10.13_
  - [x] 10.6 Implement the item lookup use case, store, and endpoint
    - `GET /inventory/lookup?code=`; trim whitespace, ignore case, treat a trailing CR/LF as a complete query; match SKU, barcode, or piece code exactly; return on-hand by Location, archived flag when applicable, and a not-found indication with no side effects; never create a Sale or Stock_Command.
    - _Requirements: 11.1, 11.2, 11.3, 11.4, 11.6, 11.7_
  - [x]* 10.7 Write property test for payment-method restriction
    - **Property 37: Payment method is restricted to the enum; card details never persist**
    - **Validates: Requirements 9.2**
  - [x]* 10.8 Write property test for all-or-nothing multi-line sales
    - **Property 38: A multi-line sale is all-or-nothing on insufficient stock**
    - **Validates: Requirements 9.5**
  - [x]* 10.9 Write property test for one active Sold disposition
    - **Property 39: A serialized piece has at most one active Sold disposition across all sale attempts**
    - **Validates: Requirements 9.6**
  - [x]* 10.10 Write property test for sale line validation
    - **Property 40: Sale line validation rejects negative or inconsistent money fields**
    - **Validates: Requirements 9.10**
  - [x]* 10.11 Write property test for cents rounding
    - **Property 41: Sale amounts round to the nearest cent**
    - **Validates: Requirements 9.11**
  - [x]* 10.12 Write property test for unknown cost
    - **Property 42: Unknown cost is stored as absent, never as zero**
    - **Validates: Requirements 9.13**
  - [x]* 10.13 Write property test for return quantity limits
    - **Property 43: A return is accepted only within the remaining sold quantity**
    - **Validates: Requirements 10.2**
  - [x]* 10.14 Write property test for return dispositions
    - **Property 44: Restock, Quarantine, and Scrap return dispositions affect exactly the balances their disposition allows**
    - **Validates: Requirements 10.4, 10.5**
  - [x]* 10.15 Write property test for resale after restock
    - **Property 45: A Restock-returned serialized piece can be sold again**
    - **Validates: Requirements 10.6**
  - [x]* 10.16 Write integration property test for reversal with partial returns
    - **Property 46: A sale reversal preserves the original records and compensates only the unreturned quantity**
    - **Validates: Requirements 10.8, 10.10, 10.11**
  - [x]* 10.17 Write property test for lookup normalization and read-only behavior
    - **Property 47: Lookup is read-only and normalizes its input**
    - **Validates: Requirements 11.1, 11.2, 11.3, 11.4, 11.6, 11.7**
  - [x]* 10.18 Write integration tests for sales scenarios on real SQL Server
    - Master scenario 4: transfer stock to an Event and sell the last unit from two clients concurrently with exactly one success. Master scenario 5: retry a sale and a batch completion with the same key yielding one economic result. Master scenario 6: reverse a sale and process partial returns with Restock and Quarantine, balances reconciling to the ledger.
    - _Requirements: 18.4, 18.5, 18.6, 9.7, 9.8_

- [x] 11. Implement B4 event reconciliation and closure
  - [x] 11.1 Implement `EventReconciliationPolicy` in Domain
    - `CalculateExpectedEndingQuantity`, `CalculateVariance`, and `ValidateCloseAllowed` over per-variant (variance, has-resolution) data; reuse `BalanceProjectionPolicy` signed-sum shape.
    - _Requirements: 12.1, 12.2, 12.3, 12.4_
  - [x] 11.2 Add the `EventReconciliationLine` table and migration
    - Per-variant opening, movement totals, expected, counted, variance, resolution reason and approver, Row_Version; FK to `EventReconciliation`; no cascade delete.
    - _Requirements: 12.7, 17.1, 17.4_
  - [x] 11.3 Implement reconciliation use cases, store, and endpoints
    - `GET /events/{id}/reconciliation`, `POST /events/{id}/reconciliation/count`, `/resolve-variance` (Owner only; records a Correction movement equal to the variance via `IStockCommandService.RecordCorrectionAsync`), `POST /events/{id}/close` (idempotent; rejects unresolved nonzero variance with VarianceUnresolved; Staff forbidden when variance is nonzero); on close persist the reconciliation per variant, set status Closed, leave remaining Event Location stock unchanged and list it for return or disposition, never create stock; reject later sales with EventClosed; Staff view excludes cost and profit; apply rate limiting to reconciliation.
    - _Requirements: 12.1, 12.2, 12.3, 12.4, 12.5, 12.6, 12.7, 12.8, 12.9, 12.10, 12.11, 12.14, 15.10_
  - [x]* 11.4 Write property test for variance resolution
    - **Property 48: An approved variance resolution's correction exactly cancels the variance**
    - **Validates: Requirements 12.5**
  - [x]* 11.5 Write property test for the close gate
    - **Property 49: An Event cannot close while any variant has an unresolved nonzero variance**
    - **Validates: Requirements 12.3, 12.4**
  - [x]* 11.6 Write property test for the closed reconciliation record
    - **Property 50: A closed Event's reconciliation record matches the values that gated its closure, and never invents or discards stock**
    - **Validates: Requirements 12.7, 12.8, 12.9**
  - [x]* 11.7 Write property test for closed-Event sales
    - **Property 51: A closed Event rejects new sales against its Location**
    - **Validates: Requirements 12.10**
  - [x]* 11.8 Write integration property test for end-to-end reconciliation
    - **Property 52: An end-to-end pack/sell/donate/count/return/close sequence reconciles to the ledger**
    - **Validates: Requirements 12.13**
  - [x]* 11.9 Write integration test for the Event close scenario on real SQL Server
    - Master scenario 7: pack, sell, donate, count, return, and close an Event, requiring a documented resolution for a discrepancy.
    - _Requirements: 18.7, 12.13_

- [x] 12. Implement B5 dashboard, search, and packing list
  - [x] 12.1 Implement the dashboard domain policies
    - Upcoming-event selection, batch overdue and due-before-next-event flags, and missing-equipment/unpacked-consumable selection as pure functions taking an injected "now" and the Event timezone; reuse `PackingShortagePolicy`.
    - _Requirements: 13.1, 13.2, 13.4, 13.5, 13.11_
  - [x] 12.2 Implement `IDashboardReader`, `BuildDashboardUseCase`, and `GET /dashboard`
    - Panels only: next Events by start time, production deadlines with overdue and due-before-next-event marks, blocked stages with remaining quantities and next actions, stock and packing shortages, missing Equipment and unpacked Consumables; each overdue or shortage item links to its resolving record; no listing, wholesale, contribution, or costing panels; use `TimeProvider`; apply rate limiting; Staff responses exclude Owner-only fields.
    - _Requirements: 13.1, 13.2, 13.3, 13.4, 13.5, 13.9, 13.10, 13.11, 15.10_
  - [x] 12.3 Implement `GET /search?q=` with server-side paging
    - Search SKU, piece code, product name, and Event name with server-side filter, sort, paging 50/200, and total count; Staff results exclude Owner-only Event fields.
    - _Requirements: 13.6, 13.7, 13.8_
  - [x] 12.4 Implement the Packing_List read model and `GET /events/{id}/packing-list`
    - Group products, Consumables, and Equipment by kind with planned, allocated, packed, and checklist state; flag shortages, missing Equipment, and unfinished products; Staff response excludes cost and fee fields.
    - _Requirements: 14.1, 14.2, 14.7_
  - [x]* 12.5 Write property test for upcoming events
    - **Property 53: The Dashboard's upcoming-events list is exactly the future events, sorted by start time**
    - **Validates: Requirements 13.1**
  - [x]* 12.6 Write property test for batch flags
    - **Property 54: The Dashboard's batch overdue and due-before-next-event flags are exact**
    - **Validates: Requirements 13.2**
  - [x]* 12.7 Write property test for the shortage formula
    - **Property 55: The packing/stock shortage formula is exact**
    - **Validates: Requirements 7.10, 8.11, 13.4**
  - [x]* 12.8 Write property test for missing equipment and unpacked consumables
    - **Property 56: Missing Equipment and unpacked Consumables are exactly the unchecked items**
    - **Validates: Requirements 13.5**
  - [x]* 12.9 Write property test for search recall
    - **Property 57: A search term drawn from a record's own SKU, piece code, name, or Event name finds that record**
    - **Validates: Requirements 13.6**
  - [x]* 12.10 Write property test for Packing_List grouping
    - **Property 58: A Packing_List groups every item under its correct kind with its fields intact**
    - **Validates: Requirements 14.1**

- [x] 13. Enforce Phase B authorization, field projection, CSRF, and audit coverage
  - [x] 13.1 Implement `StaffFieldExclusionPolicy` and per-response DTO allowlists
    - Shared projector parameterized by entity kind for Event, Sale, EventReconciliation, and Packing_List; Staff views exclude fees, cost, margin, profit, and financial fields server-side; no persistence entity or navigation graph is serialized from any Phase B endpoint.
    - _Requirements: 6.12, 9.14, 12.14, 14.7, 15.2, 15.7_
  - [x] 13.2 Apply authorization, CSRF, rate limiting, and audit to every Phase B route
    - Require authentication on all Phase B endpoints; apply Owner policies (adjustments, reversal, variance resolution, wait overrides, stage correction, workflow edit); require CSRF on browser mutations; apply rate limiting to reconciliation and dashboard; confirm audit entries record Actor, action, entities, timestamp, and permitted summary without card details, contact details, or secrets.
    - _Requirements: 15.1, 15.3, 15.4, 15.5, 15.6, 15.10_
  - [x]* 13.3 Write property test for Staff field exclusion
    - **Property 31: Staff-facing views exclude every Owner-only field**
    - **Validates: Requirements 6.12, 9.14, 12.14, 14.7, 15.2**
  - [x]* 13.4 Write integration tests for authentication and Staff exclusion across Phase B routes
    - Parameterized route enumeration asserts 401 for every Phase B route without a session; Staff cannot obtain unit cost, margin, profit, or fees from any Phase B endpoint (master scenarios 10 and 11).
    - _Requirements: 18.8, 15.1, 15.2_
  - [x]* 13.5 Write tests for audit content and CSRF
    - Audit entries exist for each Phase B mutation type and never contain card details, contact details, or secrets; browser mutations without a CSRF token are rejected.
    - _Requirements: 15.3, 15.4, 15.5, 15.6_

- [x] 14. Verify cross-command correctness properties
  - [x]* 14.1 Write property test for Owner-only commands
    - **Property 6: Staff cannot perform an Owner-only stock or sale command**
    - **Validates: Requirements 2.4, 10.9, 12.6**
  - [x]* 14.2 Write property test for blank reasons
    - **Property 7: A blank reason is never accepted where a reason is required**
    - **Validates: Requirements 2.5, 4.9, 5.8**
  - [x]* 14.3 Write property test for idempotent retries across all Phase B commands
    - **Property 8: Retrying a Phase B command with the same key and payload has no additional effect**
    - **Validates: Requirements 2.8, 5.10, 7.9, 8.4, 9.8, 10.7, 10.12, 12.11**
  - [x]* 14.4 Write property test for key reuse with a changed payload
    - **Property 9: Reusing a key with a changed payload is a conflict, not a replay**
    - **Validates: Requirements 2.9, 9.9**
  - [x]* 14.5 Write property test for archived master data
    - **Property 12: Archived master data rejects every new Phase B transaction**
    - **Validates: Requirements 1.13, 9.15**
  - [x]* 14.6 Write property test for list filters and counts
    - **Property 15: A list query's results all satisfy its filter**
    - **Validates: Requirements 2.12, 3.9, 6.11**

- [x] 15. Checkpoint - Phase B API complete
  - Ensure the solution builds with warnings as errors, formatting passes, migrations apply to a fresh SQL Server, and all unit, property, and integration tests pass. Ask the user if questions arise.
  - _Requirements: 1 to 15, 17_

- [x] 16. Implement the Phase B browser experience
  - [x] 16.1 Extend the typed API client and navigation shell
    - Add typed client methods and Contracts DTOs for Phase B endpoints; add Workshop, Products & Stock, and Markets navigation entries beside the Phase A Dashboard and Settings; show Owner-only controls only in Owner sessions while relying on server authorization.
    - _Requirements: 16.1, 16.9_
  - [x] 16.2 Build the dashboard and workshop board views
    - Dashboard panels for Phase B data only; workshop board showing batches by stage, overdue work, work due before upcoming Events, blocked stages, remaining quantities, and next actions with button-driven advance, split, and completion controls; links from overdue and shortage items to their resolving records.
    - _Requirements: 13.1, 13.2, 13.3, 13.4, 13.5, 13.9, 16.2, 4.11_
  - [x] 16.3 Build stock views and entry forms
    - Balances and movements with filters and paging; receipt and transfer entry; Owner-only adjustment entry; cards or detail sheets in place of wide tables at narrow widths with keyboard access and accessible labels.
    - _Requirements: 16.3, 16.7_
  - [x] 16.4 Build Event details, allocation, and packing views
    - Event create/edit with Row_Version handling, allocations with shortage display, packing checklist and pack action, and return-stock and cancel flows listing quantities still to return.
    - _Requirements: 16.4, 7.10, 8.11, 8.10_
  - [x] 16.5 Build the phone packing view and printable Packing_List
    - Large-target cards with accessible labels; checklist items shown checked only after API confirmation; print-optimized layout via the browser print function; show an unsaved or error state when the API is unreachable and never queue the mutation.
    - _Requirements: 14.2, 14.3, 14.4, 14.5, 14.6_
  - [x] 16.6 Build sale entry and item lookup views
    - Sale entry showing success only after the API confirms; lookup view with a manual text field for SKU, barcode, or piece code that accepts keyboard-emulating scanner input ending in CR/LF and identifies items without selling.
    - _Requirements: 16.6, 11.2, 11.4, 11.5_
  - [x] 16.7 Build ending count, return, discrepancy resolution, and close views
    - Ending count entry with variance display, Owner-only variance resolution with reason, return of remaining stock, close action, and listing of remaining Event Location quantities.
    - _Requirements: 16.4, 12.2, 12.3, 12.9_
  - [x] 16.8 Implement client idempotency-key reuse and stale-edit handling
    - Generate one Idempotency_Key per pending command and reuse it for user-initiated retries; on a 412 response show a refresh prompt without overwriting current state.
    - _Requirements: 16.5, 16.8_
  - [x]* 16.9 Write bUnit component tests
    - Cover workshop board, stock entry, allocation, packing checklist confirmation, unreachable-API unsaved state, sale success-after-confirmation, 412 refresh prompt, Owner-only control visibility, and narrow-width card layout.
    - _Requirements: 14.5, 14.6, 16.2, 16.5, 16.6, 16.7, 16.9_
  - [x]* 16.10 Write Playwright tests for the mobile packing and sale flow
    - Complete packing and a sale in a narrow mobile viewport using only accessible controls (master scenario 15).
    - _Requirements: 18.10_

- [x] 17. Verify Phase B acceptance, performance, and recovery
  - [x]* 17.1 Write the ledger replay verification test
    - After the scenario suites, replay the ledger for every variant and Location and assert it equals the `InventoryBalance` projection.
    - _Requirements: 18.11, 1.9_
  - [x]* 17.2 Extend the Phase A latency harness for Phase B operations
    - Seed realistic stock, sales, and batch data on real SQL Server; measure stock, sale, and dashboard read and mutation latency with 10 concurrent users against p95 reads under 500 ms and mutations under 1 s on the declared Reference_Environment; reuse the existing `LatencyStatisticsTests` harness.
    - _Requirements: 18.13, 18.14_
  - [x]* 17.3 Extend the backup and restore smoke check for the Phase B schema
    - Restore database and media to a fresh environment, run a read and write smoke check, and include a stock ledger reconciliation.
    - _Requirements: 18.15_
  - [x]* 17.4 Write a record of deferred master scenarios
    - Add a test-suite note enumerating master scenarios 8 and 9 (Phase C), 12 (Phase A, verified), 14 (Phase A baseline, re-run for the Phase B schema by task 17.3), and 16 through 21 (Phases E through G) as out of Phase B scope.
    - _Requirements: 18.12_

- [x] 18. Final checkpoint - Phase B acceptance
  - Ensure the full solution builds with warnings as errors, `dotnet format --verify-no-changes` passes, all unit, property, integration, component, and browser tests pass, migrations apply cleanly to a fresh SQL Server, and master scenarios 1 to 7, 10, 11, 13, and 15 are covered. Ask the user if questions arise.
  - _Requirements: 1 to 18_

## Notes

- Tasks marked with `*` are optional (tests and verification) and can be skipped for a faster MVP; all non-`*` tasks are required implementation.
- Each task references the Phase B requirement clauses it satisfies for traceability.
- All 58 correctness properties are mapped to dedicated property-test sub-tasks, each a single CsCheck test at 100 or more iterations: Properties 1 to 2 (2.2, 2.3), 3 to 5 and 10 to 11 and 13 to 14 (4.7 to 4.13), 16 to 25 (6.8 to 6.17), 26 to 30 and 32 to 36 (8.7 to 8.16), 37 to 47 (10.7 to 10.17), 48 to 52 (11.4 to 11.8), 53 to 58 (12.5 to 12.10), 31 (13.3), and 6 to 9, 12, 15 (14.1 to 14.6).
- Properties 10, 46, and 52 run in `IntegrationTests` against real SQL Server because they depend on real transactions and concurrency; all other properties run in `UnitTests` against pure policies or fake-backed use cases.
- Integration tests use real SQL Server with actual migrations; EF InMemory is never used to prove relational correctness.
- Phase B reuses the Phase A idempotency, ETag, audit, authorization, ProblemDetails, paging, time, and media foundations; no task redefines them.
- Costing, cost assignment, event expenses, listing tasks, wholesale, CSV/external-sales import, report exports, connectors, and publishing remain out of scope; sale cost snapshots stay `NULL` and Staff never receive cost fields.
- Master scenarios deferred beyond Phase B: 8 and 9 (Phase C), 12 (Phase A, already verified), 14 (Phase A baseline, re-run for the Phase B schema), and 16 to 21 (Phases E to G).
- Master scenario coverage: 1 (6.18), 2 (6.18), 3 (8.17), 4 (10.18), 5 (10.18), 6 (10.18), 7 (11.9), 10 and 11 (13.4), 13 (8.17), 15 (16.10).

## Task Dependency Graph

```json
{
  "waves": [
    { "id": 0, "tasks": ["1.1", "1.2", "1.3"] },
    { "id": 1, "tasks": ["1.4", "2.1"] },
    { "id": 2, "tasks": ["2.2", "2.3", "3.1"] },
    { "id": 3, "tasks": ["3.2", "4.1"] },
    { "id": 4, "tasks": ["3.3", "4.2"] },
    { "id": 5, "tasks": ["4.3", "4.4", "4.5"] },
    { "id": 6, "tasks": ["4.6"] },
    { "id": 7, "tasks": ["4.7", "4.8", "4.9", "4.10", "4.11", "4.12", "4.13", "4.14"] },
    { "id": 8, "tasks": ["5"] },
    { "id": 9, "tasks": ["6.1", "6.2"] },
    { "id": 10, "tasks": ["6.3"] },
    { "id": 11, "tasks": ["6.4"] },
    { "id": 12, "tasks": ["6.5"] },
    { "id": 13, "tasks": ["6.6"] },
    { "id": 14, "tasks": ["6.7"] },
    { "id": 15, "tasks": ["6.8", "6.9", "6.10", "6.11", "6.12", "6.13", "6.14", "6.15", "6.16", "6.17", "6.18"] },
    { "id": 16, "tasks": ["7"] },
    { "id": 17, "tasks": ["8.1", "8.2"] },
    { "id": 18, "tasks": ["8.3"] },
    { "id": 19, "tasks": ["8.4"] },
    { "id": 20, "tasks": ["8.5"] },
    { "id": 21, "tasks": ["8.6"] },
    { "id": 22, "tasks": ["8.7", "8.8", "8.9", "8.10", "8.11", "8.12", "8.13", "8.14", "8.15", "8.16", "8.17"] },
    { "id": 23, "tasks": ["9"] },
    { "id": 24, "tasks": ["10.1", "10.2"] },
    { "id": 25, "tasks": ["10.3"] },
    { "id": 26, "tasks": ["10.4"] },
    { "id": 27, "tasks": ["10.5"] },
    { "id": 28, "tasks": ["10.6"] },
    { "id": 29, "tasks": ["10.7", "10.8", "10.9", "10.10", "10.11", "10.12", "10.13", "10.14", "10.15", "10.16", "10.17", "10.18"] },
    { "id": 30, "tasks": ["11.1", "11.2"] },
    { "id": 31, "tasks": ["11.3"] },
    { "id": 32, "tasks": ["11.4", "11.5", "11.6", "11.7", "11.8", "11.9"] },
    { "id": 33, "tasks": ["12.1"] },
    { "id": 34, "tasks": ["12.2"] },
    { "id": 35, "tasks": ["12.3", "12.4"] },
    { "id": 36, "tasks": ["12.5", "12.6", "12.7", "12.8", "12.9", "12.10"] },
    { "id": 37, "tasks": ["13.1"] },
    { "id": 38, "tasks": ["13.2"] },
    { "id": 39, "tasks": ["13.3", "13.4", "13.5", "14.1", "14.2", "14.3", "14.4", "14.5", "14.6"] },
    { "id": 40, "tasks": ["15"] },
    { "id": 41, "tasks": ["16.1", "17.1", "17.2", "17.3", "17.4"] },
    { "id": 42, "tasks": ["16.2", "16.3", "16.4"] },
    { "id": 43, "tasks": ["16.5", "16.6"] },
    { "id": 44, "tasks": ["16.7"] },
    { "id": 45, "tasks": ["16.8"] },
    { "id": 46, "tasks": ["16.9", "16.10"] },
    { "id": 47, "tasks": ["18"] }
  ]
}
```
