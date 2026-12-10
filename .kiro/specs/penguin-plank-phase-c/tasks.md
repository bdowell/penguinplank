# Implementation Plan: Penguin Plank - Phase C (Costing and Event Analysis)

## Overview

This plan converts the Phase C design into incremental, test-driven C# (.NET 10 / ASP.NET Core 10 / EF Core 10 / Blazor WebAssembly / SQL Server) work. It implements the remaining parts of R05 and R06, the Owner part of R09, and plan items C1 to C3 (C4 report export is optional). It is a **draft for owner review**: no task is started until the Owner approves this spec and answers or defers the open questions it names.

Sequence: shared foundations and characterization tests first (task 1), then pure costing calculators (2), estimate storage, use cases and API (3 and 4), stock cost tracking (5), a checkpoint (6), sale snapshots, returns and reversals (7), event expenses and profile (8), profitability reports and dashboard (9), authorization and historical-cost verification (10), browser UI (11), and documentation with a final checkpoint (12). No sale or report task precedes the stock cost tasks, and no UI task precedes the API it calls.

Scope limits honored throughout:

- No Phase D or later work. No import of opening stock or external sales (OQ-9). No serialized piece cost (OQ-2). No online or wholesale order profitability (OQ-14).
- Unknown cost is `NULL` and is shown as unknown, never zero. Staff never receive cost, margin, profit, expense or contribution data.
- Every new calculator is a pure type with explicit inputs. Time comes from `TimeProvider`. Code follows coding-standards sections 4 and 8: run `dotnet format --verify-no-changes`, build with warnings as errors, and tests at each checkpoint.

Testing follows coding-standards section 7: xUnit, hand-written fakes, injected `TimeProvider`, CsCheck (pinned 4.9.1, already referenced by the test projects) for the 28 correctness properties at 100 or more iterations, bUnit for components, minimal Playwright, and real SQL Server with the actual migrations for relational, transactional and concurrency evidence (never EF InMemory).

Conventions:

- Tasks marked `*` are optional (tests and verification) and may be skipped for a faster MVP. Non-`*` tasks are required.
- Property-test sub-tasks reference the design's **Property {n}** and tag tests `Feature: penguin-plank-phase-c, Property {n}: {text}`.
- Requirement references use the Phase C requirement numbers (for example 4.4 is Requirement 4, criterion 4).
- `Blocked by OQ-n` names the open question in `requirements.md` that must be answered before the task starts. A blocked task may be prepared behind a policy parameter but is not marked complete until the answer is recorded.

---

## Tasks

- [ ] 1. Establish shared Phase C foundations
  - [ ] 1.1 Add Phase C business error codes and HTTP mapping
    - Extend `ErrorCode` and `ErrorCodeHttpMapping` with EstimateNotEditable (409), EstimateAlreadyApproved (409), EstimateIncomplete (409), ExpenseVoided (409), FeeDoubleCounted (409), CurrencyNotSupported (400), CostAdjustmentReasonRequired (400). Names follow the existing enum style.
    - _Requirements: 1.6, 5.5, 7.6, 13.7_
  - [ ] 1.2 Add the centralized `MoneyRoundingPolicy` entry point
    - Blocked by OQ-3 for the default scale and mode. Implement as a small value type that carries scale and mode, with one default instance, so calculators take it as a parameter. Do not change `SaleMoneyRounding` behavior in this task.
    - _Requirements: 2.6, 13.3_
  - [ ] 1.3 Write characterization tests for current stock cost behavior
    - Real SQL Server tests that pin today's behavior of `EfStockCommandService`: movement lines write `CarriedCost = 0`, a new destination balance copies `UnitCost` from the source, and `TotalCost` stays 0. These tests protect Phase B behavior while task 5 changes it and are updated deliberately in task 5.3.
    - _Requirements: 4.3, 4.5, 15.2_
  - [ ]* 1.4 Write unit tests for `MoneyRoundingPolicy`
    - Cover both candidate policies (cents away from zero, four places banker's) with midpoint cases, negatives and large values.
    - _Requirements: 13.3, 15.1_

- [ ] 2. Implement the pure costing domain
  - [ ] 2.1 Implement `CostComponents` and `CostEstimateCalculator`
    - Explicit decimal inputs: material lines (quantity, rate), waste percent, consumables, packaging, labor minutes and rate, optional overhead. Returns components, per-line costs, total, `IsComplete` and the list of missing inputs. No intermediate rounding; the policy is applied to results only. No clock, database or configuration access.
    - _Requirements: 1.1, 2.2, 2.3, 2.5, 2.6_
  - [ ] 2.2 Implement `MaterialCostFromRecipe`
    - Map existing `LumberEstimator` requirements for one unit of a variant to material lines; unknown wood price yields an incomplete line, never zero. Reuse `LumberRecipePolicy` validity checks.
    - _Requirements: 2.1, 2.3, 2.7_
  - [ ] 2.3 Implement `MarginMarkupCalculator` and `PriceProposalCalculator`
    - `decimal?` results, `null` for zero denominator or unknown inputs. Proposal returns price, assumptions record, case total and minimum-met flag. Channel fee percent and fixed amount are inputs, never constants.
    - _Requirements: 3.1, 3.2, 3.3, 3.4, 3.6_
  - [ ] 2.4 Implement `CostEstimateStatePolicy`
    - Legal transitions Draft -> Approved -> Superseded, immutability of approved and superseded estimates, next-version rule.
    - _Requirements: 1.3, 1.4, 1.6_
  - [ ]* 2.5 Write property tests for the costing calculators
    - **Property 1: Margin and markup are null on a zero denominator and exact otherwise**
    - **Property 2: Estimate total equals the sum of components and of rounded lines**
    - **Property 3: A missing material price never contributes zero cost**
    - **Property 6: An approved or superseded estimate rejects every edit**
    - **Property 8: Price proposals meet the target and flag the case-pack minimum exactly**
    - **Validates: Requirements 2.2, 2.3, 3.1, 3.2, 3.4, 1.6**

- [ ] 3. Implement estimate storage (Migration 1)
  - [ ] 3.1 Add `AddCostEstimateDetail` migration and EF configuration
    - Columns, check constraints, FK `VariantId` -> `ProductVariants` (restrict), unique `(VariantId, Version)`, filtered unique index for one `Approved` estimate per variant, `CostEstimateLines.LineKind` and `WoodSpeciesId`. Backfill `Status` from `IsApproved`. Additive and reviewed; not applied automatically on startup.
    - _Requirements: 1.2, 1.5, 13.1, 13.4_
  - [ ] 3.2 Implement `EfCostEstimateStore` and `EfCostEstimateReader`
    - Focused persistence interfaces (`ICostEstimateStore`, `ICostEstimateReader`), no generic repository, no `IQueryable` across the boundary. Paged list with stable sort.
    - _Requirements: 1.3, 1.4, 10.2_
  - [ ]* 3.3 Write migration and schema tests against real SQL Server
    - Apply to a Phase B shaped database with a pre-existing estimate row (if any); assert constraints reject a second approved estimate and a duplicate version.
    - _Requirements: 1.5, 13.1_

- [ ] 4. Implement estimate use cases, pricing and API
  - [ ] 4.1 Implement create and update-draft use cases
    - Owner only, `Idempotency-Key`, `If-Match` for edits, `TimeProvider` for timestamps, input snapshot stored (wood prices, board feet, rates). Defaults from `BusinessSettings` read through an injected reader.
    - _Requirements: 1.1, 1.7, 1.9, 1.10, 2.4_
  - [ ] 4.2 Implement the calculate-preview and price-proposal use cases
    - No persistence. Reuse `IWoodPriceReader` and the lumber recipe reader for inputs.
    - _Requirements: 2.1, 3.2, 3.6_
  - [ ] 4.3 Implement revise and approve use cases
    - Revise copies to a new draft with version + 1. Approve runs in one transaction through `ITransactionRunner`, sets the previous approved estimate to Superseded, records approver and instant. Approving an estimate marked incomplete is refused with `EstimateIncomplete` unless the Owner supplies an explicit acceptance flag recorded on the estimate. A violated filtered unique index maps to a business conflict.
    - _Requirements: 1.3, 1.4, 1.5, 2.3_
  - [ ] 4.4 Implement estimate and pricing endpoints, contracts and mappers
    - Routes in the design API table under `/api/v1/costing`, Owner-only group, ETag on GET, OpenAPI documentation, ProblemDetails. Price apply is an audited catalog price edit and never touches sales.
    - _Requirements: 1.1, 3.5, 11.3, 11.4_
  - [ ]* 4.5 Write property and integration tests for versioning and approval
    - **Property 4: Revision increments the version and preserves earlier versions**
    - **Property 5: At most one approved estimate per variant, including concurrent approvals**
    - **Property 7: A saved estimate does not change when wood prices or rates change**
    - **Validates: Requirements 1.3, 1.5, 1.7**
  - [ ]* 4.6 Write API acceptance tests
    - Owner success, Staff 403, stale `If-Match` 412, idempotent replay and payload-conflict 409.
    - _Requirements: 1.9, 1.10, 11.3_

- [ ] 5. Implement stock cost tracking (Migration 2)
  - [ ] 5.1 Implement `CostedBalance` and `WeightedAverageCostCalculator`
    - Pure `Receive` and `Issue` with unknown-cost units tracked in quantity but not in costed quantity; proportional cost movement on transfer.
    - _Requirements: 4.4, 4.5_
  - [ ] 5.2 Add `AddStockCostTracking` migration
    - Nullable `CarriedCost` and `UnitCost`, new component columns, `CostSource`, `CostEstimateId`, `CostedQuantity`. The data step counts non-zero legacy cost values first and stops with a clear error if any exist (A2 checked at apply time), then converts zero to `NULL`. Document a manual rollback path.
    - _Requirements: 4.3, 13.5_
  - [ ] 5.3 Make `EfStockCommandService` cost-aware
    - Replace the balance upsert (raw SQL under `UPDLOCK, SERIALIZABLE`) with a cost-aware statement that keeps quantity, `CostedQuantity` and totals consistent. Update the task 1.3 characterization tests deliberately. Receipt lines accept optional unit cost components and `CostSource`; sale and transfer take cost from the balance.
    - _Requirements: 4.2, 4.4, 4.5, 4.10_
  - [ ] 5.4 Add `ICostAssignmentSource` and assign cost at batch completion
    - `CompleteBatchUseCase` looks up the approved estimate snapshot for each received variant and passes it to `ReceiveAsync`. No estimate means `Unknown`; completion still succeeds. Blocked by OQ-15 only for the actual-cost path; the estimate path is not blocked.
    - _Requirements: 4.1, 4.2_
  - [ ] 5.5 Carry cost on returns and corrections
    - Restock restores the original sale line cost; Quarantine and Scrap follow `ReturnCostPolicy`. Shopify-sync and opening corrections record `Unknown` unless the Owner supplies a cost. Choose the `CostSource` value for restored returns here. Blocked by OQ-1, OQ-5 and OQ-12 for loss treatment and correction cost.
    - _Requirements: 4.6, 4.8, 8.1, 8.2_
  - [ ] 5.6 Implement the Owner cost adjustment use case and endpoint
    - Reason required, audited, re-averages the balance, never changes a posted sale. `POST /costing/cost-adjustments`.
    - _Requirements: 4.7, 11.5_
  - [ ] 5.7 Implement costing gaps reader, use case and endpoint
    - Variants with stock of unknown cost or no approved estimate. `GET /costing/gaps`.
    - _Requirements: 4.9_
  - [ ]* 5.8 Write property and concurrency tests for stock cost
    - **Property 9: Weighted-average invariants hold for any receipt and issue sequence**
    - **Property 10: Unknown-cost units never change the known-cost average**
    - **Property 11: Transfer preserves total quantity and total cost**
    - **Property 12: Receiving with no cost never stores zero**
    - **Property 15: Concurrent receipts and sales keep cost consistent with the ledger**
    - **Property 28: The migration converts zero cost to NULL and preserves quantities and sales**
    - **Validates: Requirements 4.2, 4.3, 4.4, 4.5, 4.10, 13.5**

- [ ] 6. Checkpoint - costing and stock cost
  - Run format verification, a warnings-as-errors build, the unit suite and the integration suite. Confirm the Phase B stock, sale and reconciliation tests still pass unchanged apart from the characterization tests updated in 5.3. Ask the Owner before continuing if any question is unresolved.

- [ ] 7. Implement sale cost and fee snapshots (Migration 3)
  - [ ] 7.1 Implement `SaleCostSnapshotPolicy`
    - Pure rule for mixed known and unknown cost; header total rule (`NULL` when any line is unknown).
    - _Requirements: 6.4, 6.7_
  - [ ] 7.2 Add `AddSaleCostSnapshots` migration
    - Component columns, `CostSource`, `CostEstimateId`, sum check constraint, return-line columns (`RestoredUnitCost`, `LossCost`, and the merchandise/tax split if OQ-12 chooses it). Existing sales are not updated (A3, OQ-7).
    - _Requirements: 6.2, 6.4, 6.8, 8.4_
  - [ ] 7.3 Capture cost on sale in `RecordSaleUseCase` and `EfSaleStore`
    - Cost comes from the balance in the same locked statement as the stock decrement, in the same transaction as the sale and movement. `NULL` stays `NULL`. Later estimate or price changes never touch the sale.
    - _Requirements: 6.2, 6.3, 6.6_
  - [ ] 7.4 Capture return and reversal cost
    - Restock reverses cost at the original sale line cost; reversal reverses cost for the unreturned quantity only; loss treatment per `ReturnCostPolicy`. Blocked by OQ-1 and OQ-12.
    - _Requirements: 8.1, 8.2, 8.3_
  - [ ] 7.5 Capture processing fees on sales
    - Blocked by OQ-4. Implement the chosen mechanism (per-sale Owner entry, channel fee profile, or expense-only) and the Staff visibility decision for `FeeTotal`. If the answer is expense-only, this task reduces to documenting that `Sale.FeeTotal` stays zero.
    - _Requirements: 6.5, 11.7_
  - [ ]* 7.6 Write property and integration tests for sale snapshots
    - **Property 13: A sale cost snapshot equals the balance cost at sale time and never changes**
    - **Property 14: Mixed known and unknown cost yields an unknown line**
    - **Property 17: Restored plus reversed cost never exceeds the original recognized cost**
    - Add rollback tests: a failed cost write leaves no sale, movement or balance change.
    - **Validates: Requirements 6.2, 6.6, 6.7, 8.1, 8.3**

- [ ] 8. Implement event expenses and the financial profile (Migration 4)
  - [ ] 8.1 Implement `EventExpensePolicy` and the category reference rules
    - Validates category, amount, date and USD currency; rejects a booth fee counted twice (OQ-11) and a processing fee counted in two places (OQ-4). Blocked by OQ-11 and OQ-4 for those two rules; the others are not blocked.
    - _Requirements: 5.3, 5.8, 7.6_
  - [ ] 8.2 Add `AddEventExpensesAndProfile` migration
    - FK `EventExpenses.EventId`, new columns, `EventExpenseCategories` (seeded), `EventFinancialProfiles`. Receipts stay a scalar until OQ-6 is answered.
    - _Requirements: 5.1, 5.2, 5.9, 9.2_
  - [ ] 8.3 Implement event expense use cases, stores and endpoints
    - Create, edit (`If-Match`), void with reason, list. Owner only. Allowed after the event is Closed. Audited. `Idempotency-Key` on creates and voids.
    - _Requirements: 5.3, 5.4, 5.5, 5.6_
  - [ ] 8.4 Implement the event financial profile use case, store and endpoint
    - Work hours, labor rate override, fee basis, expenses-complete confirmation with actor and instant. Owner only. Blocked by OQ-8 for the meaning of "complete".
    - _Requirements: 7.4, 9.2, 9.3_
  - [ ] 8.5 Implement the expense category reference endpoints
    - Owner-editable, archive not delete.
    - _Requirements: 5.2_
  - [ ] 8.6 Implement event expense receipts
    - Blocked by OQ-6. Reuse the chosen receipt store; Owner-only download.
    - _Requirements: 5.7_
  - [ ]* 8.7 Write tests for event expenses
    - **Property 20: Voided expenses never affect totals**
    - Unit tests for `EventExpensePolicy`, application tests with fake stores, SQL Server tests for constraints and the new FK.
    - **Validates: Requirements 5.3, 5.5, 5.9**

- [ ] 9. Implement event profitability and the Owner dashboard
  - [ ] 9.1 Implement `NetMerchandiseRevenueCalculator` and `EventContributionCalculator`
    - Pure, explicit inputs. Contribution is the standards example formula. Blocked by OQ-12 for the refund merchandise and tax split rule; ship with the chosen rule.
    - _Requirements: 7.1, 7.2, 7.8_
  - [ ] 9.2 Implement `ProfitabilityCompletenessEvaluator` and `ContributionPerHourCalculator`
    - Incomplete when a sold line has unknown cost; Provisional per the profile and double-count rules; per hour only for hours above zero.
    - _Requirements: 7.3, 7.4, 7.6, 9.3_
  - [ ] 9.3 Implement `EventProfitabilityCalculator`
    - Aggregates inputs through the calculators above; cash contribution, contribution after labor and overhead display per OQ-1 (default is a drafting default only). No clock.
    - _Requirements: 7.5, 7.7, 7.9, 9.1, 9.4, 9.5_
  - [ ] 9.4 Implement `EfEventProfitabilityReader`
    - Set-based queries returning plain fact records (sale lines with snapshots, returns, reversals, expenses, profile); no recalculation of cost; indexes reviewed with the Phase B event/date indexes.
    - _Requirements: 7.7, 10.1, 10.3_
  - [ ] 9.5 Implement report use cases and endpoints
    - `GET /reports/events` (filters, sort, paging, no-sales label) and `GET /reports/events/{id}`; Owner only; timestamps with offsets and explicit USD; date filters in the timezone chosen by OQ-13 (use `LocalDateConverter`).
    - _Requirements: 10.1, 10.2, 10.3, 10.4, 10.5, 10.6_
  - [ ] 9.6 Add Owner dashboard panels
    - Event contribution and costing gaps in the dashboard use case; Staff response unchanged.
    - _Requirements: 10.7, 10.8_
  - [ ]* 9.7 Implement the optional CSV export
    - Blocked by OQ-9. Owner only, formula-injection neutralized, includes labels. Reuse the `ExpenseReport.ToCsv` pattern.
    - _Requirements: 14.1, 14.2, 14.3_
  - [ ]* 9.8 Write property and integration tests for profitability
    - **Property 16: Net merchandise revenue excludes tax**
    - **Property 18: Contribution equals revenue - COGS - expenses - fees**
    - **Property 19: A processing fee is counted once and a double count sets Provisional**
    - **Property 21: Incomplete and Provisional flags are exact**
    - **Property 22: Contribution per hour is null for zero hours**
    - **Property 23: Event labor never double counts snapshot labor**
    - **Property 24: A report is identical for identical data at any time**
    - **Property 27: Report line costs reconcile to Recognized_COGS**
    - **Validates: Requirements 7.1 to 7.9, 9.1 to 9.4, 10.1**

- [ ] 10. Verify authorization, audit and historical cost
  - [ ] 10.1 Register Phase C fields and contracts with the Owner-only guard
    - Add new response fields to `StaffFieldExclusionPolicy.OwnerOnlyResponseFields` where they sit on shared contracts (balance, movement, sale, dashboard); ensure Owner-only endpoint contracts are covered by the contract guard test. Apply the OQ-4 decision on `StaffVisibleFeeFields`.
    - _Requirements: 11.3, 11.4, 11.7_
  - [ ]* 10.2 Write Staff exclusion and 403 tests
    - **Property 25: Owner-only fields are registered and absent from Staff JSON**
    - **Property 26: A Staff call to a Phase C endpoint returns 403 with no financial data**
    - Extend the Phase B owner-only acceptance tests to cover every new route and the Staff close-event response.
    - **Validates: Requirements 11.3, 11.4, 11.8, 15.4**
  - [ ]* 10.3 Write audit coverage tests
    - Each Phase C mutation writes one audit entry with actor and instant and no amounts in logs.
    - _Requirements: 11.5, 11.9_
  - [ ]* 10.4 Write the master acceptance scenario 8 test
    - Sell, then revise the estimate, change the variant price and change a wood price; assert the sale line, the sale header and the event report are byte-for-byte unchanged (SQL Server integration).
    - _Requirements: 6.6, 15.3_

- [ ] 11. Build the Owner browser experience
  - [ ] 11.1 Extend typed API clients
    - `ICostingApiClient` additions, `IEventExpenseApiClient`, `IReportsApiClient`; idempotency keys and `If-Match` handled as in the existing clients.
    - _Requirements: 12.3, 12.5, 12.6_
  - [ ] 11.2 Implement draft and view-model classes
    - `EstimateDraft`, `PriceProposalView`, `ExpenseDraft`, `ProfitabilityView`, `EventComparisonRow`, with money and decimal text handling reusing `DecimalText`. All logic is testable without rendering.
    - _Requirements: 12.3, 12.6, 12.8_
  - [ ] 11.3 Build the estimate list and editor pages
    - Cost state chips, recipe-derived material, versions, approve and revise, stale-edit prompt, accessible labels, narrow-width cards.
    - _Requirements: 12.3, 12.7, 12.9_
  - [ ] 11.4 Build the pricing panel
    - Margin vs markup, assumptions, channel fee, case-pack minimum.
    - _Requirements: 12.4_
  - [ ] 11.5 Build the event expense section and financial profile
    - In `EventDetails.razor`, Owner only; receipt per OQ-6.
    - _Requirements: 12.5_
  - [ ] 11.6 Build event profitability and comparison pages
    - Completeness labels, operational-estimate label, sales by product, filters, sorting, no-sales label, optional export link.
    - _Requirements: 12.6, 10.6_
  - [ ] 11.7 Build Owner dashboard panels
    - Event contribution and costing gaps; not rendered for Staff.
    - _Requirements: 10.7_
  - [ ] 11.8 Add navigation entries and routes
    - Blocked by OQ-10. Owner-only entries in `NavigationCatalog`; page-level owner check; unauthorized users see a not-authorized state.
    - _Requirements: 12.1_
  - [ ]* 11.9 Write bUnit component tests
    - Editor, pricing panel, expense section, profitability view, comparison list, dashboard panels, stale-version prompt, error state, Staff sees nothing.
    - _Requirements: 12.3 to 12.9_
  - [ ]* 11.10 Write minimal Playwright tests
    - Owner: create and approve an estimate, sell an item, add an expense, read the event report with its labels. Staff: no costing navigation and a not-authorized result on a direct URL. Narrow viewport check on the profitability page.
    - _Requirements: 15.5_

- [ ] 12. Documentation and final checkpoint
  - [ ] 12.1 Write `docs/costing-and-profitability.md`
    - Cost model, weighted average and unknown cost rules, snapshot rules, contribution definition and labels, rounding policy, limitations (not accounting net profit; online sales and serialized cost out of scope), and operator notes for the migrations including the backup step before applying Migration 2.
    - _Requirements: 13.1, 13.5_
  - [ ] 12.2 Update OpenAPI documentation and the deployment runbook
    - Routes, permissions, error codes and examples; migration order and rollback notes in `docs/runbook-deployment-backup-restore.md`.
    - _Requirements: 13.1_
  - [ ] 12.3 Final checkpoint
    - Run format verification, warnings-as-errors build, all unit, integration and browser suites. Map each requirement to passing tests. Update the requirement statuses in `requirements.md` and record any remaining limitation.
    - _Requirements: 15.7_

## Notes

- Nothing in this plan changes Phase B behavior except where a task says so (task 5.3 changes stock cost columns and the raw SQL balance upsert; task 7.3 fills cost on new sales). Phase B stock, sales and reconciliation tests stay green at the task 6 checkpoint.
- Tasks that can start as soon as the spec is approved and need no open answer: 1.1, 1.3, 2.1, 2.2, 2.3, 2.4, 3.x, 4.x, 5.1, 5.2, 5.3, 5.4 (estimate path), 5.6, 5.7, 7.1, 7.2, 7.3, 8.2, 8.3 (without the double-count rules), 9.4.
- Tasks that wait on an Owner answer: 1.2 (OQ-3), 5.5 (OQ-1, OQ-5, OQ-12), 7.4 (OQ-1, OQ-12), 7.5 (OQ-4), 8.1 (OQ-4, OQ-11), 8.4 (OQ-8), 8.6 (OQ-6), 9.1 (OQ-12), 9.7 (OQ-9), 11.8 (OQ-10).
- Master acceptance scenario 9 (import the same external sales twice) belongs to the deferred import work (OQ-9).

## Task Dependency Graph

```json
{
  "waves": [
    { "id": 0, "tasks": ["1.1", "1.2", "1.3"] },
    { "id": 1, "tasks": ["1.4", "2.1", "2.3", "2.4", "5.1"] },
    { "id": 2, "tasks": ["2.2", "2.5", "3.1", "5.2"] },
    { "id": 3, "tasks": ["3.2", "5.3"] },
    { "id": 4, "tasks": ["3.3", "4.1", "4.2", "5.4", "5.6", "5.7"] },
    { "id": 5, "tasks": ["4.3", "5.5"] },
    { "id": 6, "tasks": ["4.4", "5.8"] },
    { "id": 7, "tasks": ["4.5", "4.6", "6"] },
    { "id": 8, "tasks": ["7.1", "7.2", "8.1", "8.2"] },
    { "id": 9, "tasks": ["7.3", "8.3", "8.4", "8.5"] },
    { "id": 10, "tasks": ["7.4", "7.5", "8.6", "9.1", "9.2"] },
    { "id": 11, "tasks": ["7.6", "8.7", "9.3", "9.4"] },
    { "id": 12, "tasks": ["9.5", "9.6", "9.7"] },
    { "id": 13, "tasks": ["9.8", "10.1"] },
    { "id": 14, "tasks": ["10.2", "10.3", "10.4", "11.1", "11.2"] },
    { "id": 15, "tasks": ["11.3", "11.4", "11.5", "11.6", "11.7", "11.8"] },
    { "id": 16, "tasks": ["11.9", "11.10", "12.1", "12.2"] },
    { "id": 17, "tasks": ["12.3"] }
  ]
}
```
