# Design Document

## Overview

This design adds shop-floor usability to the Penguin Plank browser client without changing its look: Bootswatch Flatly, the dark sidebar, Bootstrap utility classes and scoped CSS. It covers the Workshop production queue (progress bars, wood badges, bulk advance, a Board view), the Workflows list (stage stepper, total stages), the Dashboard (actionable next actions, balanced grid) and the app shell (sidebar and user area).

Key decisions:

1. **Logic lives in pure, testable types.** Every rule that can be decided from ordinary values (progress segments, wood badges, board columns, the bulk plan, selection, stepper pills, the view parameter, the advance patch) is a static function or small immutable type in `PenguinPlank.Web.Operations`. Components only render their results. This follows the coding standards: business decisions are separated from execution, and no test needs the full application.
2. **One shared advance service.** The existing advance logic is embedded in `ProductionLineActions.razor`. It moves into an injected `LineAdvanceService`, used by the table row action, the Board card, the bulk runner and the Dashboard. All four follow the same stage and wait rules, because the server stays authoritative.
3. **Bulk advance is a client-side loop, with no new server endpoint** (assumption A3). The runner advances one line at a time, each with its own idempotency key and version token. A bulk endpoint would need new transaction and partial-failure semantics on the server, which the spec does not need.
4. **Wood comes from the variant's recorded composition.** The Owner chose this over parsing variant names. Species names come from a new Staff-readable lookup that returns id, name and archived flag only. The route `GET /api/v1/wood-species` is already reserved in `CatalogEndpoints.cs` and returns a placeholder 404, so the design fills that route instead of adding a new one.
5. **Board columns group by stage name** (assumption A1), because no stage category exists.
6. **Shell: user area moves into the sidebar footer** at 641 px and wider (assumption A2). One `UserArea` component is rendered in both places and shown or hidden by CSS, so no JavaScript viewport detection is needed.
7. **No new dependencies.** The clock icon is an inline SVG, matching the existing inline-SVG icons in `NavMenu.razor.css`.

## Architecture

```mermaid
flowchart TD
    subgraph Web["PenguinPlank.Web (Blazor WASM)"]
        WB[WorkshopBoard.razor]
        QT[QueueTable / existing rows]
        QB[QueueBoard.razor + LineCard.razor]
        BAB[BulkActionBar.razor]
        SPI[StageProgressIndicator.razor]
        WBG[WoodBadges.razor]
        SAB[StageAdvanceButton.razor]
        HM[Home.razor Next actions]
        WL[WorkflowList.razor + StageStepper.razor]
        ML[MainLayout.razor + UserArea.razor]

        subgraph Pure["Operations (pure, unit tested)"]
            SP[StageProgressBuilder]
            WBB[WoodBadgeBuilder / WoodTint]
            BCB[BoardColumnBuilder]
            BAP[BulkAdvancePlanner]
            QS[QueueSelection]
            QV[QueueViewLinks]
            SSB[StageStepperBuilder]
            VP[BoardViewPatcher]
        end

        LAS[LineAdvanceService]
        BAR[BulkAdvanceRunner]
    end

    subgraph Api["PenguinPlank.Api"]
        TL[Production line transition endpoint - existing]
        WS[GET /api/v1/wood-species - new]
    end

    WB --> QT & QB & BAB
    QT & QB --> SPI & WBG & SAB
    HM --> SAB
    SAB --> LAS
    BAB --> BAR --> LAS
    LAS --> TL
    WB --> WS
    SPI --> SP
    WBG --> WBB
    QB --> BCB
    BAB --> BAP
    WB --> QS & QV
    WL --> SSB
    HM --> VP
```

Bulk advance sequence:

```mermaid
sequenceDiagram
    participant U as User
    participant P as WorkshopBoard
    participant R as BulkAdvanceRunner
    participant S as LineAdvanceService
    participant A as Production API
    U->>P: Select rows
    P->>P: BulkAdvancePlanner.Plan(selection)
    U->>P: Advance selected
    loop each advanceable line, one at a time
        P->>R: next line
        R->>S: Advance(line, key)
        S->>A: TransitionLineAsync(line, ETag, key)
        A-->>S: success / error
        S-->>R: AdvanceOutcome
        R-->>P: progress "Advancing N of M"
    end
    P->>P: reload board once; keep failed lines selected
    U->>P: Try failed again (optional)
    P->>R: retry failed, same keys, skip stale
```

## Components and Interfaces

### Pure types (namespace `PenguinPlank.Web.Operations`)

| Type | Signature | Responsibility |
|---|---|---|
| `StageProgressBuilder` | `static StageProgress Build(int stageNumber, int stageCount)` | Returns `StageProgress(Filled, Total, IsContinuous, Text, AccessibleText)`. `Filled = stageNumber` (0 when unknown), `IsContinuous` when `stageCount > MaximumSegments` (10), text "stage X of Y" only when `stageNumber > 0`. Covers 1.2 to 1.7. |
| `WoodBadgeBuilder` | `static WoodBadgeSet Build(IReadOnlyList<WoodComponentContract> composition, IReadOnlyDictionary<Guid, WoodSpeciesName> names)` | Distinct species with a known name, ordered by proportion descending (null last, then name), first `MaximumVisibleBadges` (3) visible, the rest as `OverflowCount`. Covers 2.1, 2.2, 2.6 to 2.8. |
| `WoodTint` | `static WoodTintKey For(string speciesName)` | Returns `Cherry`, `Walnut`, `Maple` or `Neutral`. A name matches when any whole word equals the species word, ignoring case ("Black Walnut" is Walnut). Covers 2.3, 2.4. |
| `BoardColumnBuilder` | `static IReadOnlyList<BoardColumn> Build(IReadOnlyList<QueueRow> shown)` | Groups rows by current stage name (case-insensitive, trimmed). Column order is the smallest stage index of that name across the shown rows' batch stage lists; lines with no stage form a leading "Not started" column. No empty columns. Each `BoardColumn` has `StageName`, `Units`, `Rows`. Covers 4.6 to 4.9. |
| `BulkAdvancePlanner` | `static BulkAdvancePlan Plan(IReadOnlyList<QueueRow> selected)` | Partitions the selection into `Advance` (readiness Ready and a next stage) and `Skipped` (each with `SkipReason`: `Waiting`, `Blocked`, `LastStage`), plus unit totals. Covers 3.4, 3.6, 3.7. |
| `QueueSelection` | immutable set of line ids: `Toggle`, `SelectAll(shownIds)`, `Prune(shownIds)`, `Remove(ids)`, `Clear` | Selection rules, including "select all shown" toggling to empty and pruning rows hidden by filters. Covers 3.2, 3.17. |
| `QueueViewLinks` | `static QueueView Parse(string? value)`, `static string? Format(QueueView view)` | `QueueView { Table, Board }`. `Parse` maps any unknown or missing value to `Table`. `Format(Board)` is `"board"`, `Format(Table)` is `null` so default addresses stay clean. Covers 4.2, 4.4. |
| `StageStepperBuilder` | `static IReadOnlyList<StagePill> Build(IEnumerable<WorkflowStageResponse> stages)` | Sorts by `SequenceOrder`; `StagePill(Name, IsOptional, WaitHours)` where `WaitHours` is set only when `ExpectedWaitHours > 0`. Covers 5.1, 5.5, 5.6, 6.2. |
| `BoardViewPatcher` | `static WorkshopBoardView ApplyProgress(WorkshopBoardView view, LineProgressResponse progress)` | Returns a view where the line's `StageId`, `StageName`, `NextStageId`, `NextStageName`, `WaitUntilUtc` and `ETag` reflect the server's response, using the batch's ordered stage list. All other lines are unchanged. Used by the Dashboard for the immediate update (7.4). |

### Wood badge fallback (name-derived)

`WoodBadgeBuilder.Build` gains an overload taking the variant name. When the composition yields no badge it returns badges derived from the name: the species words are the last alphabetic word of each lookup species name plus the fixed words Cherry, Walnut and Maple; each is matched as a whole word, case-insensitive, once, in order of position in the name; the badge shows the title-cased species word and `WoodTint.For(word)`. A composition that yields at least one badge always wins. The `SpeciesId` of a derived badge is the matching lookup species id when exactly one lookup species ends in that word, otherwise `Guid.Empty`. Covers requirements 2.15 to 2.19.

### Services (injected, registered in `OperationsServiceCollectionExtensions`)

```csharp
public sealed record AdvanceRequest(BoardLine Line, string IdempotencyKey, string? OverrideReason);

public enum AdvanceFailure { None, Stale, Rejected, Connectivity }

public sealed record AdvanceOutcome(LineProgressResponse? Progress, AdvanceFailure Failure, ApiError? Error);

public interface ILineAdvanceService
{
    Task<AdvanceOutcome> AdvanceAsync(AdvanceRequest request, CancellationToken cancellationToken);
}
```

- `LineAdvanceService` wraps `IProductionApiClient.TransitionLineAsync`. It builds the `StageTransitionContract` from `Line.NextStageId` and passes `Line.ETag` and the key. `ProductionLineActions` is changed to call it, so the single-line behavior in the row and details panel does not change.
- `BulkAdvanceRunner` takes `ILineAdvanceService` and `IIdempotencyKeyGenerator`. `RunAsync(plan, progress, ct)` advances plan lines sequentially and returns `BulkRunResult` with per-line `AdvanceOutcome`. It keeps one `CommandKeyTracker` per line so `RetryFailedAsync` reuses the original key. Stale outcomes are reported and excluded from retry. The runner never sets an override reason.
- The runner and service use only injected abstractions, so they run under unit tests with a hand-written fake.

### Razor components

| Component | Purpose |
|---|---|
| `StageProgressIndicator` | Renders `StageProgress`: segment spans, text and `role="img"` with the accessible label. |
| `WoodBadges` | Renders `WoodBadgeSet` as pills with class `wood-badge wood-<key>` and a "+N" pill. |
| `StageAdvanceButton` | Button for an advanceable line. Owns busy state, error text, "Try again" (same key) and the stale "Refresh" path. Raises `OnAdvanced(AdvanceOutcome)`. Used in the Board card, the Dashboard and the table row. The table row keeps its existing Waiting, Blocked and Last stage branches. |
| `QueueBoard`, `LineCard` | The Board view and its cards (4.10 to 4.18). |
| `BulkActionBar` | Sticky bar with counts, skip reasons, Advance selected, Clear selection, progress, failure list and Try failed again. |
| `ViewSwitcher` | `Table | Board` segmented button group using `aria-pressed`. |
| `StageStepper`, `ClockIcon` | Ordered list of stage pills with `→` separators and an inline SVG clock. |
| `UserArea` | Email, role and Sign out; rendered in the sidebar footer and in the narrow-screen top bar. |

### Page changes

- `WorkshopBoard.razor`: adds `_view` (from the `view` query parameter), `_selection`, header and row checkboxes in the table, the View_Switcher beside the grouping toggle, the Board branch, the Bulk_Action_Bar, and a once-per-load wood species read in `OnInitializedAsync`. Changing the view replaces the page address with `?view=board` (or removes it), preserving other query parameters. Switching view clears the selection (3.18). After a filter change the page calls `Selection.Prune`.
- `ProductionQueueBuilder`: `ProductInfo` gains `IReadOnlyList<WoodComponentContract> Wood` (default empty) filled by `WorkshopBoardLoader` from `VariantResponse.WoodComposition`; `QueueRow` exposes it so builders stay pure.
- `WorkflowList.razor`: replaces the comma list with `StageStepper`, adds a `Total stages` column after `Optional`.
- `Home.razor`: replaces the grid and the action text (see Dashboard below).
- `MainLayout.razor`, `NavMenu.razor`: sidebar becomes a flex column (brand, scrollable navigation, user area).

### Dashboard

- Grid: `row g-3` with `col-12 col-md-6 col-xl-4` for deadlines and next actions, and `col-12 col-xl-4` for Next market (full width at medium sizes). Every card uses `h-100` so heights match. The old right-hand column wrapper goes away.
- Next actions: each Ready item shows `StageAdvanceButton` styled `btn-outline-secondary`. On success the page applies `BoardViewPatcher.ApplyProgress` to its in-memory board so the card updates immediately, shows a status message, then reloads only the production board by calling `BoardLoader.LoadAsync(Task.FromResult(<last dashboard result>))`. The dashboard endpoint, which is rate limited at 30 requests a minute, is read once per load and is never read again by an advance (7.5).
- Waiting, Blocked and Last stage items keep their current text and badges; Last stage shows a "Complete batch" link.

### API: wood species lookup

- `GET /api/v1/wood-species`, in the existing StaffOrOwner catalog group. Replaces the reserved 404 placeholder.
- Response: `WoodSpeciesNameResponse { Guid Id, string Name, bool IsArchived }` list, in `PenguinPlank.Contracts.Catalog`. It is a plain array rather than a paged envelope because the wood species table is small and the Web client needs all names at once.
- Application: `IWoodSpeciesNameReader.ListAsync(CancellationToken)` and a thin `ListWoodSpeciesNamesUseCase`. Infrastructure: `EfWoodSpeciesNameReader` uses `AsNoTracking` and projects only `Id`, `Name` and `ActiveFlag`, so the price column is never read.
- Web: `ICatalogApiClient.ListWoodSpeciesAsync`.
- Staff-exclusion: the new response has no cost fields. The existing `PhaseBStaffExclusionAcceptanceTests` only enumerates Phase B prefixes, so the new catalog route needs its own Staff-readability test.

### App shell

- `MainLayout.razor.css`: `.sidebar` becomes `display: flex; flex-direction: column; height: 100vh; position: sticky; top: 0;` at 641 px and wider. `.top-row` in the main area is `display: none` at 641 px and wider and unchanged below it.
- `NavMenu.razor.css`: the brand row uses the sidebar background with a thin `rgba(255,255,255,.12)` bottom border instead of the darker overlay. `.nav-scrollable` becomes `flex: 1 1 auto; overflow-y: auto; min-height: 0` instead of a fixed height.
- `UserArea` is rendered twice with different containers: `.sidebar-user` (visible at 641 px and wider) and `.top-row` (visible below). Hidden copies use `display: none`, so assistive technology and keyboard focus see only one. Element ids differ (`sidebar-sign-out` and `topbar-sign-out`).
- The sign-out error alert stays in the main content area.

### Styling and touch targets

All new styles use Flatly variables (`--bs-*`) or named variables added to `app.css`:

```css
:root {
    --pp-wood-cherry-bg: #f6e3df;  --pp-wood-cherry-fg: #7a2e22;
    --pp-wood-walnut-bg: #e6dcd3;  --pp-wood-walnut-fg: #4a3326;
    --pp-wood-maple-bg:  #fbefd2;  --pp-wood-maple-fg:  #6b4a0b;
}
.touch-target { min-width: 44px; min-height: 44px; }
```

- Checkbox targets: the visible checkbox is 1.5 rem, wrapped in a label that provides the 44 by 44 px hit area.
- Queue row actions, the View_Switcher, the grouping toggle, the Bulk_Action_Bar buttons, the Dashboard advance button and Sign out get `touch-target` padding. Queue row padding grows to fit.
- Wood badge colors are checked by a test that reads the CSS variables and computes the WCAG contrast ratio.
- Optional stage pills use `border: 1px dashed var(--bs-secondary)` plus an "optional" text label. Timed pills show the clock icon and a visually hidden "waits N hours" text.
- A visually hidden live region (`role="status"`) on the Workshop and Dashboard announces advance results (10.6).

## Data Models

New immutable types (all in `PenguinPlank.Web.Operations` unless noted):

```csharp
public sealed record StageProgress(int Filled, int Total, bool IsContinuous, string? Text, string AccessibleText);
public sealed record WoodSpeciesName(Guid Id, string Name, bool IsArchived);
public enum WoodTintKey { Neutral, Cherry, Walnut, Maple }
public sealed record WoodBadge(Guid SpeciesId, string Name, WoodTintKey Tint);
public sealed record WoodBadgeSet(IReadOnlyList<WoodBadge> Visible, int OverflowCount);
public sealed record BoardColumn(string StageName, int Units, IReadOnlyList<QueueRow> Rows);
public enum SkipReason { Waiting, Blocked, LastStage }
public sealed record SkippedLine(QueueRow Row, SkipReason Reason);
public sealed record BulkAdvancePlan(IReadOnlyList<QueueRow> Advance, IReadOnlyList<SkippedLine> Skipped, int SelectedUnits);
public enum QueueView { Table, Board }
public sealed record StagePill(string Name, bool IsOptional, int? WaitHours);
public sealed record BulkRunResult(IReadOnlyList<(Guid LineId, AdvanceOutcome Outcome)> Outcomes);
// PenguinPlank.Contracts.Catalog
public sealed record WoodSpeciesNameResponse { public required Guid Id { get; init; } public required string Name { get; init; } public required bool IsArchived { get; init; } }
```

Changed existing types: `ProductInfo` gets `Wood` (default empty). `QueueRow` exposes the line's wood composition. No database table, column or migration changes, and no changes to existing API contracts.

## Error Handling

| Situation | Behavior |
|---|---|
| Wood lookup fails | Queue renders without badges; non-blocking notice "Wood badges are unavailable right now" with Try again (2.14). |
| Species id on a variant has no name in the lookup | That species is skipped; other badges still render. |
| Single advance fails (connectivity) | Inline error, Try again reuses the same key (3.9, 7.7). |
| Single advance fails (stale version, HTTP 412) | "Changed by someone else" message and Refresh; no retry with the old token (3.15, 7.8). |
| Advance rejected (validation, wait still running on the server) | Reason from `CatalogMessages.Describe`; line stays selected in bulk and is not retried automatically. |
| Bulk run partly fails | Run continues; the bar lists failed lines with reasons and offers Try failed again (3.12 to 3.14). |
| Dashboard reload after advance fails | Existing `#dash-stale` banner path; the patched view stays on screen with its last good data. |
| Dashboard rate limit | Not triggered by advance because the dashboard endpoint is not re-read (7.5). |
| Sign-out fails | Existing error alert in the main area (9.7). |
| Unknown `view` parameter | Falls back to Table. |

## Testing Strategy

Standards: xUnit, CsCheck (already referenced, 100 or more iterations), bUnit, Playwright, real SQL Server for API behavior. No test sleeps. Time is controlled with `FakeTimeProvider`.

- **Property tests (CsCheck)** for the pure types and the bulk runner, one test per Correctness Property below.
- **Example unit tests** for edge cases: stage number zero, exactly 10 and 11 stages, no wood, four species, unknown species word, 0 and null wait hours, empty selection.
- **Component tests (bUnit)** for rendering and state: selection and bar, view switcher, Line_Card states, stepper markup, Total stages column, Dashboard advance button including failure and stale states, shell user area, wood lookup failure and call count. New fakes follow `FakeProductionAttachmentClient`: a fake `ICatalogApiClient` and a fake `ILineAdvanceService`.
- **API tests against real SQL Server** (`AcceptanceApiFactory`): the lookup is readable by Staff and Owner, rejects anonymous callers, includes archived species, and its JSON contains no `price`, `cost` or `supplier` property when a priced species is seeded.
- **CSS and layout checks:** a unit test parses `app.css` for the wood variables and asserts a contrast ratio of at least 4.5 to 1 for each pair. Browser tests (Playwright) cover layout facts that need real rendering: touch targets of at least 44 by 44 px, the three-column Dashboard grid at 1280 px, two columns at 1000 px, the single column at 600 px, the sidebar spanning the viewport, and Board columns side by side or stacked.
- **Browser flows (minimal):** bulk advance of two lines, Board quick advance, Dashboard advance. Keyboard-only selection and advance in one test.
- **Regression:** existing `WorkshopDashboardComponentTests`, `ProductionQueueBuilderTests`, `DashboardSummaryBuilderTests`, browser tests for Workshop and Dashboard, and any test that finds "Sign out" (it now has two instances, one hidden) are updated where this design replaces markup (12.5). The browser suite already reads the dashboard often, so new browser flows must not add dashboard loads beyond the existing rate-limit headroom (the test host limit was raised in the dashboard test fix).

### Property-based testing library and configuration

CsCheck 4.9.1 (already used). Each property test runs at least 100 iterations and carries a comment `Feature: shop-floor-ui-enhancements, Property N`. Async properties (the bulk runner) use `SampleAsync` with `threads: 1` where a shared fake is involved.

### Requirement coverage

| Requirement | Covered by |
|---|---|
| 1 | Property 1, StageProgressIndicator component tests |
| 2 | Properties 2 and 3, contrast test, API tests, lookup component tests |
| 3 | Properties 4, 5 and 6, BulkActionBar component tests, browser bulk flow |
| 4 | Properties 7 and 8, QueueBoard and LineCard component tests, browser layout tests |
| 5 and 6 | Property 9, StageStepper and WorkflowList component tests |
| 7 | Property 10, StageAdvanceButton and Dashboard component tests, browser Dashboard flow |
| 8, 9 | Browser layout tests, UserArea component tests |
| 10 | Browser bounding-box test, keyboard test, live-region component tests |
| 11 | Existing regression tests, CSS variable smoke check |
| 12 | The test plan itself |

## Correctness Properties

*A property is a characteristic that should hold across all valid inputs. Properties link the requirements to automated tests of the pure logic.*

### Property 1: Stage progress model

*For any* stage count N from 1 to 40 and any stage number X from 0 to N, `StageProgressBuilder.Build(X, N)` has `Filled = X`, `Total = N`, is continuous exactly when N is greater than 10, has the text "stage X of N" when X is greater than 0, and has no stage number in its text when X is 0.

**Validates: Requirements 1.2, 1.3, 1.5, 1.6**

### Property 2: Wood badge set

*For any* wood composition and any set of species names, `WoodBadgeBuilder.Build` returns one badge for each distinct species that has a known name, each with a non-empty name, ordered by proportion from largest to smallest (null proportions last, ties by name), with at most 3 visible badges and an overflow count equal to the number of remaining badges. An empty composition returns no badges.

**Validates: Requirements 2.1, 2.2, 2.6, 2.7, 2.8**

### Property 3: Wood tint assignment

*For any* species name made of words, the tint is Cherry, Walnut or Maple exactly when some whole word equals "cherry", "walnut" or "maple" ignoring case and surrounding whitespace; otherwise the tint is Neutral. Changing the case of the name never changes the tint.

**Validates: Requirements 2.3, 2.4**

### Property 4: Bulk plan partition

*For any* set of queue rows with any mix of readiness, `BulkAdvancePlanner.Plan` splits the selection into two disjoint sets that together equal the selection. The advance set is exactly the rows that are Ready and have a next stage, and every skipped row carries the reason that matches its readiness (Waiting, Blocked or LastStage). The unit total equals the sum of the selected rows' quantities.

**Validates: Requirements 3.4, 3.6, 3.7**

### Property 5: Selection rules

*For any* set of shown line ids and any prior selection, selecting all yields exactly the shown ids, applying the header toggle when all are selected yields the empty set, and pruning against the shown ids yields a subset of the shown ids that keeps every selected id still shown.

**Validates: Requirements 3.2, 3.17**

### Property 6: Bulk run behavior

*For any* plan and any sequence of per-line outcomes (success, connectivity failure, rejection, stale), `BulkAdvanceRunner` calls the advance service exactly once for each line in the plan, never has more than one call in flight, uses a distinct idempotency key for each line and the line's own version token, never sends an override reason, and continues after a failure. A retry of the failed lines calls only lines that failed without a stale outcome, reuses each line's original key, and never calls a line that succeeded.

**Validates: Requirements 3.8, 3.9, 3.10, 3.12, 3.14, 3.15**

### Property 7: View parameter round trip

*For any* `QueueView`, parsing its formatted value returns the same view, and *for any* string that is not "board" (ignoring case), parsing returns Table.

**Validates: Requirements 4.2, 4.4**

### Property 8: Board columns

*For any* set of shown queue rows, `BoardColumnBuilder.Build` places every row in exactly one column, keyed by its stage name ignoring case and whitespace. No column is empty, each column's units equal the sum of its rows' quantities, and the columns are ordered so that each column's smallest stage index across the shown batches is not smaller than the one before it.

**Validates: Requirements 4.6, 4.7, 4.8, 4.9**

### Property 9: Stage stepper pills

*For any* list of workflow stages in any order, `StageStepperBuilder.Build` returns one pill for each stage, sorted by sequence order, keeps each stage's optional flag, sets a wait only when the stage's wait hours are greater than zero, and the number of pills equals the "Total stages" value, which is at least the number of optional pills.

**Validates: Requirements 5.1, 5.5, 5.6, 6.2**

### Property 10: Advance patch

*For any* board view and any line in it, applying a progress response that moves the line to its next stage produces a view where that line sits at the new stage, its next stage is the one after it in the batch's stage list (or none at the last stage), its version token and wait time come from the response, and every other line and batch is unchanged.

**Validates: Requirements 7.4**
