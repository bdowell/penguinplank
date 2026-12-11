# Catalog CSV import: task reconciliation

Baseline: `origin/main` cf73ebe, branch `docs/catalog-import-task-reconcile`. Scope: `tasks.md`, `requirements.md`, `design.md`, `docs/catalog-csv-import.md` against `src/` and `tests/`. No behavior was changed. Only `tasks.md` and this file were edited.

## Verification actually run

| Command | Result |
|---|---|
| `dotnet test tests/UnitTests/UnitTests.csproj` (Debug, in-repo artifacts path) | 3124 passed, 0 failed, 0 skipped |
| `dotnet test tests/IntegrationTests/IntegrationTests.csproj` filtered to `ImportDecisionsApiTests`, `CatalogImportSchemaTests`, `EfImportPreviewStoreTests`, `EfTransactionRunnerTests`, `CatalogCsrfAcceptanceTests`, `MediaCsrfTests`, `VariantNameApiAcceptanceTests` (real SQL Server) | 74 passed, 0 failed |
| `dotnet format PenguinPlank.sln --verify-no-changes` | exit 0 |
| `dotnet build PenguinPlank.sln --configuration Release -warnaserror` | 0 warnings, 0 errors |

Not run: the full IntegrationTests project, BrowserTests (Playwright), and performance tests. Checkpoints that require the full integration run (3, 11, 13) stay unchecked for that reason.

## 1. Stale checklist entries now checked

Before: 76 checked, 32 unchecked. After: 82 checked, 26 unchecked. Six entries changed.

| Task | Why it was stale | Evidence |
|---|---|---|
| 7 (planner, plan model, apply-side pure policies) | Every required child (7.1 to 7.6) was already `[x]`. Only optional children 7.7 to 7.17 are open. The same convention already applies to tasks 12 and 14. | `src/PenguinPlank.Domain/Catalog/Import/ImportPlanner.cs`, `ImportSelection.cs`, `ImportApplyPreconditions.cs`, `ImportPlanVerifier.cs`, `ImportPreviewLifetime.cs`, `ImportReportBuilder.cs`. Tests: `ImportPlannerTests` (16 tests, e.g. `Plan_SameInputsTwice_ProducesEqualPlans`), `ImportApplyPolicyTests` (12), `ImportReportBuilderTests`, `InMemoryImportCatalogTests` (9), `ImportPlanAccountingPropertyTests` (Property 11, 300 iterations). All in the 3124-test unit run. |
| 9 (Application boundaries, error codes, use cases) | Required children 9.1 to 9.6 are `[x]`. Only 9.7 and 9.8 (optional) are open. | `src/PenguinPlank.Application/CatalogImport/*UseCase.cs`. Tests: `CreateImportPreviewUseCaseTests` (21), `ImportPreviewReviewUseCaseTests` (8), `ApplyImportPreviewUseCaseTests` (3), `CatalogImportOptionsTests`, `ImportFileNameSanitizerTests`. |
| 10 (Infrastructure stores and transaction support) | Required children 10.1, 10.3, 10.4 are `[x]`. Only 10.2 (optional) is open. | `src/PenguinPlank.Infrastructure/Catalog/Import/Ef*.cs`, `Persistence/EfTransactionRunner.cs`. Tests (real SQL Server, passed in the 74): `EfImportPreviewStoreTests` (5, including claim, mark-applied and purge), `EfTransactionRunnerTests.RunAsync_FailedResult_RollsBackAndFailureAuditSurvivesAsync`, `CatalogImportSchemaTests` (5). |
| 16 (integration, component, browser tests) | Its one required child, 16.1, is `[x]`. Every other child is optional. | `tests/UnitTests/Web/CatalogCreateComponentTests.cs`, `CatalogCreateDraftTests`, `CatalogCreateSessionTests` (all passed). |
| 8 (optional checkpoint: Domain import logic verified) | Prerequisites (tasks 1 to 7) are now complete. | Format, Release `-warnaserror` build and the full UnitTests project all passed (table above). |
| 15 (optional checkpoint: Blazor client builds, unit tests pass) | Prerequisites (tasks 1 to 14) are complete. | Same three commands. |

Spot-checks of already-checked tasks that held up: 2.2 and 2.4 (`CatalogCsrfAcceptanceTests`, `MediaCsrfTests`), 4.7 (`VariantNameApiAcceptanceTests`, `VariantNamePolicyTests`), 9.6 purge store behavior (`EfImportPreviewStoreTests.PurgeExpiredAsync_...`), 12.2/12.4 (`ImportDecisionsApiTests` exercises upload and decisions through the real pipeline), 14.10 (`PhaseBNavigationTests`), 17.1 (doc exists and is linked from `docs/runbook-deployment-backup-restore.md`). Checked tasks that have thin direct tests, but code is present: 12.5 (`ImportPreviewRetentionHostedService` has no test), 9.6 (`PurgeExpiredImportPreviewsUseCase` has no unit test; only the store is tested), 14.11 and 14.12 (no bUnit test; only a browser smoke test). These were left checked because the tasks require implementation, and the test tasks for them are separate optional tasks.

## 2. Actual missing behavior or missing required work

No unchecked required task remains. The items below are required by the requirements or by the checked tasks' own descriptions, but are not met by the current code, docs or spec.

**2.1 Resolved: owner chose Option A (quantity-only).**
Commit `d82e011` ("Track inventory by quantity per variant, matching Shopify") made every imported variant quantity-tracked, and the per-Type tracking confirmation is permanently gone. The owner chose to formalize that. Every imported variant is always Quantity; the import never asks and never changes an existing variant's tracking mode. Amended, with requirement numbers kept stable (removed text reads "Removed (quantity-only, d82e011)"):
- `requirements.md`: the mapping table row for tracking mode and the Type row (category only); the glossary entry for the tracking table deleted; 4.11, 7.5, 8.14, 8.15, 18.4 and 19.9 reworded; 7.3, 7.4, 8.13 and 17.15 marked removed. 7.9 and 8.2 do not mention tracking and were not changed.
- `design.md`: overview, the suggestion helper, the decisions record, the type row and table in the plan, the plan note, the variant create step, the preview endpoint row, the contracts list, the type table component row, Property 16 (kept only the selection, count and empty-selection part) and the stale-plan property.
- `tasks.md`: tasks 6.2, 7.1, 7.3, 9.5 and 14.11 stay checked with the note "(type-tracking part removed, quantity-only)". Text in 7.1 to 7.3, optional 7.10 (Property 16, still optional), 9.5, the contracts task, optional 16.2 and 16.9 and the docs task was edited. No task was unchecked and every optional marker is kept.
- `docs/catalog-csv-import.md` (review step, section 6.8, the Type row, the "hard to undo" caveat, stock text) and `docs/shopify-sync.md` (step 2).
- Not changed: the unused type-table code and its tests. Removing it is an optional follow-up. Requirements 15 and 16 are undecided (see "Open owner decisions").


**2.2 Requirement 19 verification is not met by existing tests** (the owner marked the matching tasks optional, so the checklist is silent, but the requirement text says "SHALL"):
- 19.3: no integration test runs the apply use case against real SQL Server. Missing: atomic rollback on a failing row, apply replay with the same key, concurrent applies, concurrent same-SKU creation, mapping uniqueness, audit in the same transaction, internal-data unchanged. Apply is only tested with fakes (`ApplyImportPreviewUseCaseTests`, 3 tests) and the in-memory model (`InMemoryImportCatalogTests`). `EfImportRunStore`, `EfExternalReferenceStore` and the apply path of `EfImportCatalogFactsReader` have no direct tests. This is the highest-risk gap: the transactional claim, rollback and unique-index mapping are verified only in pieces (`EfImportPreviewStoreTests`, `EfTransactionRunnerTests`).
- 19.2: only the CSV round-trip property exists. No property test for idempotent planning (only the example `Plan_SameInputsTwice_ProducesEqualPlans`) or for the internal-data invariant.
- 19.4: `ImportDecisionsApiTests` has 2 tests. There is no 401/403, missing `Idempotency-Key`, CSRF, 413 or `If-Match` test on the import routes.
- 19.5: no bUnit tests for the Import page (the three Create forms are covered).
- 19.6: `ImportReviewSmokeTests` stops at "Review and apply" being enabled. It never applies, never opens the product list, and there is no create-product/variant/piece browser flow.
- 19.8: the cost sentinel is checked only against stored preview content (`EfImportPreviewStoreTests`, line 203). Not checked against messages, report, audit entries or logs.
- 19.10 / task 3, 11, 13: the full IntegrationTests and BrowserTests runs were not repeated in this track.

**2.3 Performance bounds not recorded.** Requirements 8.7 and 8.16 refer to measured bounds. `docs/performance/catalog-import-performance.md` does not exist (task 16.8, optional). Whether the apply meets 1,000 creates in the bound is unknown.

## 3. Optional tasks still open (asterisk preserved)

None of these has a test in the repository; none was checked.

- Checkpoints: 3, 11, 13 (need the full integration run).
- Domain property tests: 7.7 (Property 12), 7.8 (13), 7.9 (15), 7.10 (16), 7.11 (17), 7.12 (18), 7.13 (19), 7.14 (21), 7.15 (22), 7.16 (23), 7.17 (6). Checkpoint 8 is checked, but these children remain open.
- Application and Infrastructure: 9.7 (Property 24 apply replay), 9.8 (use-case unit tests; 3 of the listed cases exist: success, stale, rollback with failure audit), 10.2 (Property 28 content round trip; `ImportPreviewBlobFormatTests` has example tests only), 11 checkpoint.
- API: 12.7 (import endpoint API tests; partial via `ImportDecisionsApiTests`).
- Client: 16.2 (Import page bUnit).
- Integration, performance, browser: 16.3 (partial: `CatalogImportSchemaTests`, but no migration-on-existing-data test), 16.4, 16.5, 16.6, 16.7 (partial: purge and the sentinel on stored content), 16.8, 16.9 (partial: `ImportReviewSmokeTests`).

## Verdict

All required tasks are checked. The import cannot yet be declared complete against its requirements, because:

1. Requirement 19 (19.2 to 19.6, 19.8) is not met. The most important part is real-SQL-Server verification of the apply path (19.3, covering 8.4, 8.6, 8.11, 9.2, 9.4, 9.6, 9.7, 12.3). Either write those tests or record an explicit waiver of the optional tasks.

Everything else the checklist lists as required is implemented and passes the tests that exist.

The per-Type tracking confirmation is no longer an open item (section 2.1, resolved).

## Open owner decisions

These are not decided and were deliberately left unedited:

- **Requirement 15 (variant create form):** 15.2 (a tracking mode field), 15.4 (a "missing tracking mode" validation) and 15.8 (the statement that tracking mode cannot change after stock history exists). With quantity-only, the form could drop the field or keep it.
- **Requirement 16 (piece create form):** 16.1 and 16.2 (the "Add piece" action and the serialized-variant selector). The piece screens exist in code without routes. The matching lines in `design.md` (the `VariantCreate.razor` and `PieceCreate.razor` rows, the entry points paragraph, the draft validation property and the create-form test and walkthrough text) and in `tasks.md` (the draft, variant form, piece form, entry point, form test and browser flow tasks) are also unchanged. The owner must choose to mark them "Deferred: pieces hidden" or delete them.
- **Planner idempotency (Requirement 6.13 and the Requirement 19.2 property test):** Requirement 6.13 says that applying a plan and then planning the same file again produces no Create or Update row. A Create row that adds a new variant to an existing product leaves that product's own differences (description, category, name) for the next plan, which then shows an Update. One more apply settles the catalog. The owner must choose whether to relax that rule or change the planner to fold the product differences into the Create. See PR #44 and `.agents/tasks/catalog-import-sql/requirements-table.md`. That table calls the rule "8.13"; in `requirements.md` 8.13 was the per-Type apply precondition removed here, and the planning rule is in Requirement 6.
