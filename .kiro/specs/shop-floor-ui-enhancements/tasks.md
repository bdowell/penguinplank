# Implementation Plan: Shop-Floor UI Enhancements

## Overview

This plan implements the approved requirements and design in C# (.NET 10, Blazor WebAssembly, ASP.NET Core, EF Core, SQL Server). It adds stage progress bars, wood badges, bulk advance and a Board view to the Workshop; a stage stepper and a total stage count to Workflows; actionable next actions and a balanced grid to the Dashboard; and a cleaner sidebar and user area to the app shell.

Order: shared styles and pure logic first (tasks 1 to 3), then the wood species lookup and the shared advance service (4 to 5), then the Workshop (6 to 7), Workflows (8), Dashboard (9), shell (10), browser tests (11) and a final checkpoint (12). No component task comes before the pure types and services it renders.

Conventions:

- Tasks marked `*` are optional (property tests) and may be skipped for a faster result. All other tasks, including their example and component tests, are required.
- Each property test task references the design's **Property N** and is tagged `Feature: shop-floor-ui-enhancements, Property N`.
- Requirement references use this feature's requirement numbers (for example 3.8 is Requirement 3, criterion 8).
- New `.cs` files use CRLF line endings and UTF-8 without a BOM. Run `dotnet format PenguinPlank.sln --verify-no-changes` and a warnings-as-errors build at each checkpoint.
- Do not add an icon library or a new colour palette. New colours use Flatly variables or the named variables defined in task 1.1.
- Staff must never receive cost, price or margin data. Do not change the Owner-only wait override, stage correction, split or batch completion behavior.

## Tasks

- [x] 1. Shared styles and icon
  - [x] 1.1 Add the design tokens and shared styles to `wwwroot/css/app.css`
    - Define `--pp-wood-*-bg` and `--pp-wood-*-fg` variables for Cherry, Walnut and Maple, the neutral badge style, `.wood-badge`, `.touch-target` (44 by 44 px minimum), segmented progress styles, the stepper pill styles (dashed border for optional), board column and card styles, and the sticky bulk bar.
    - Add a unit test that reads `app.css` and asserts a contrast ratio of at least 4.5 to 1 for each wood pair.
    - _Requirements: 2.3, 2.5, 5.5, 10.1, 11.4_
  - [x] 1.2 Create the `ClockIcon` component as an inline SVG
    - Accept a size and an accessible label parameter; add a component test that the markup is an inline `svg` and has the label.
    - _Requirements: 5.6, 5.7, 5.10_

- [x] 2. Pure logic in `PenguinPlank.Web.Operations`
  - [x] 2.1 Implement `StageProgressBuilder` and `StageProgress`
    - Segments, continuous bar above 10 stages, "stage X of Y" text, accessible text, and the stage-number-zero case.
    - Add example tests for stage 0, 1 of 1, 10 stages and 11 stages.
    - _Requirements: 1.2, 1.3, 1.4, 1.5, 1.6, 1.7_
  - [ ]* 2.2 Write property test for the stage progress model
    - **Property 1: Stage progress model**
    - **Validates: Requirements 1.2, 1.3, 1.5, 1.6**
  - [x] 2.3 Implement `WoodTint`, `WoodBadgeBuilder` and the wood types
    - Create `WoodSpeciesName`, `WoodTintKey`, `WoodBadge`, `WoodBadgeSet`. Order by proportion, cap at 3 visible with an overflow count, skip species with no known name.
    - Add example tests for no wood, four species, a null proportion, "Black Walnut", an unknown species and different casing.
    - _Requirements: 2.1, 2.2, 2.3, 2.4, 2.6, 2.7, 2.8_
  - [ ]* 2.4 Write property test for the wood badge set
    - **Property 2: Wood badge set**
    - **Validates: Requirements 2.1, 2.2, 2.6, 2.7, 2.8**
  - [ ]* 2.5 Write property test for wood tint assignment
    - **Property 3: Wood tint assignment**
    - **Validates: Requirements 2.3, 2.4**
  - [x] 2.6 Implement `BulkAdvancePlanner` and `QueueSelection`
    - The plan splits a selection into advance and skipped lines with a `SkipReason`. The selection type supports toggle, select all shown, prune and clear.
    - Add example tests for each readiness value and for an empty selection.
    - _Requirements: 3.2, 3.4, 3.6, 3.7, 3.17_
  - [ ]* 2.7 Write property test for the bulk plan partition
    - **Property 4: Bulk plan partition**
    - **Validates: Requirements 3.4, 3.6, 3.7**
  - [ ]* 2.8 Write property test for selection rules
    - **Property 5: Selection rules**
    - **Validates: Requirements 3.2, 3.17**
  - [x] 2.9 Implement `BoardColumnBuilder`, `BoardColumn`
    - Group by stage name ignoring case and whitespace, order by the earliest stage index across shown batches, leading "Not started" column for lines with no stage, no empty columns.
    - Add example tests for two workflows that share a stage name and for a line with no stage.
    - _Requirements: 4.6, 4.7, 4.8, 4.9_
  - [ ]* 2.10 Write property test for board columns
    - **Property 8: Board columns**
    - **Validates: Requirements 4.6, 4.7, 4.8, 4.9**
  - [x] 2.11 Implement `QueueView` and `QueueViewLinks`
    - Parse and format the `view` query parameter; default and unknown values map to Table.
    - Add example tests for "board", "BOARD", empty and garbage values.
    - _Requirements: 4.2, 4.4_
  - [ ]* 2.12 Write property test for the view parameter round trip
    - **Property 7: View parameter round trip**
    - **Validates: Requirements 4.2, 4.4**
  - [x] 2.13 Implement `StageStepperBuilder` and `StagePill`
    - Sort by sequence order, keep the optional flag, set the wait only for hours greater than zero.
    - Add example tests for null and zero wait hours and for out-of-order input.
    - _Requirements: 5.1, 5.5, 5.6, 5.8, 6.2_
  - [ ]* 2.14 Write property test for stage stepper pills
    - **Property 9: Stage stepper pills**
    - **Validates: Requirements 5.1, 5.5, 5.6, 6.2**
  - [x] 2.15 Implement `BoardViewPatcher`
    - Apply a `LineProgressResponse` to a `WorkshopBoardView` using the batch's ordered stage list; leave every other line unchanged.
    - Add example tests for a middle stage, the last stage and an unknown line id (no change).
    - _Requirements: 7.4_
  - [ ]* 2.16 Write property test for the advance patch
    - **Property 10: Advance patch**
    - **Validates: Requirements 7.4**

- [x] 3. Checkpoint - pure logic
  - Ensure the unit tests for tasks 1 and 2 pass, `dotnet format --verify-no-changes` is clean, and the warnings-as-errors build succeeds. Ask the user if questions arise.

- [x] 4. Wood species lookup
  - [x] 4.1 Add the lookup contract, Application boundary and Infrastructure reader
    - `WoodSpeciesNameResponse` in Contracts; `IWoodSpeciesNameReader` and `ListWoodSpeciesNamesUseCase` in Application; `EfWoodSpeciesNameReader` in Infrastructure using `AsNoTracking` and projecting only id, name and archived state; register in the composition root.
    - Add a unit test for the use case with a fake reader.
    - _Requirements: 2.9, 2.10, 2.12_
  - [x] 4.2 Replace the reserved placeholder route and add the Web client method
    - Implement `GET /api/v1/wood-species` in the existing StaffOrOwner catalog group, replacing the 404 placeholder in `CatalogEndpoints.cs`. Add `ICatalogApiClient.ListWoodSpeciesAsync` and its implementation.
    - _Requirements: 2.9, 2.11_
  - [x] 4.3 Write API integration tests against real SQL Server
    - Cover Staff and Owner success, an anonymous caller rejected, an archived species included, and a response with no `price`, `cost` or `supplier` property when a priced species is seeded. Remove or update any test that relied on the old 404 placeholder.
    - _Requirements: 2.9, 2.10, 2.11, 2.12, 11.5_

- [x] 5. Shared advance service and button
  - [x] 5.1 Extract `ILineAdvanceService` and `LineAdvanceService`
    - Move the advance request building and the `TransitionLineAsync` call out of `ProductionLineActions.razor`; map outcomes to `AdvanceOutcome` with `Stale`, `Rejected` and `Connectivity` failures. Keep `ProductionLineActions` behavior unchanged, including the Owner wait override. Register in `OperationsServiceCollectionExtensions`.
    - Add unit tests for the request built, the version token and key passed, and each failure mapping; keep the existing `ProductionLineActions` tests passing.
    - _Requirements: 3.9, 7.2, 7.12, 11.6_
  - [x] 5.2 Implement `BulkAdvanceRunner` and `BulkRunResult`
    - Sequential execution, one key tracker per line, progress callback, continue after failure, retry of failed non-stale lines with original keys, stale lines excluded, never sends an override reason.
    - Add unit tests with a hand-written fake service for success, failure, stale, cancellation and retry.
    - _Requirements: 3.8, 3.9, 3.10, 3.12, 3.13, 3.14, 3.15, 3.19_
  - [ ]* 5.3 Write property test for bulk run behavior
    - **Property 6: Bulk run behavior**
    - **Validates: Requirements 3.8, 3.9, 3.10, 3.12, 3.14, 3.15**
  - [x] 5.4 Create the `StageAdvanceButton` component
    - Busy state, error text, "Try again" with the same key, stale "Refresh", `OnAdvanced` callback, 44 px target. Use it in the table row action without changing the row's Waiting, Blocked and Last stage branches.
    - Add bUnit tests for success, busy, failure with retry, and stale.
    - _Requirements: 4.13, 4.14, 7.2, 7.3, 7.7, 7.8, 10.1_

- [x] 6. Workshop page
  - [x] 6.1 Carry wood data to the queue and read the species lookup once per page load
    - Add `Wood` to `ProductInfo` and fill it in `WorkshopBoardLoader` from `VariantResponse.WoodComposition`; expose it on `QueueRow`. Read the species lookup once in `WorkshopBoard.OnInitializedAsync` (not on each reload); on failure show the "wood badges are unavailable" notice with Try again.
    - Add tests for the loader mapping, one lookup call across a reload, and the failure notice.
    - _Requirements: 2.1, 2.13, 2.14_
  - [x] 6.2 Add `StageProgressIndicator` and `WoodBadges` to the table rows
    - Replace the plain "stage X of Y" text; show badges next to the variant name. Update existing markup tests that depend on the replaced text.
    - Add bUnit tests for segments, text, accessible label, badges, overflow and the missing-wood case.
    - _Requirements: 1.1, 1.4, 2.1, 2.2, 2.8, 10.4, 11.3_
  - [x] 6.3 Add selection and the Bulk_Action_Bar
    - Row and header checkboxes with accessible names, `QueueSelection` state, pruning on filter change, the sticky bar with counts, skip reasons, Advance selected, Clear selection, "Advancing N of M", failure list, Try failed again, one reload at the end, and a status region announcement.
    - Add bUnit tests for each state, including skipped lines, partial failure and filter pruning.
    - _Requirements: 3.1, 3.2, 3.3, 3.4, 3.5, 3.6, 3.7, 3.11, 3.13, 3.16, 3.17, 10.6_
  - [x] 6.4 Add the View_Switcher and the Board view
    - `ViewSwitcher`, `QueueBoard` and `LineCard`; the `view` query parameter updated with replace navigation; hide the grouping toggle in Board view; clear the selection when switching; cards show product, variant, badges, quantity, target date with overdue marking, Rework badge and the Waiting, Blocked, Last stage or quick-advance control; click opens the details panel.
    - Add bUnit tests for switching, parameter handling, every card state, and filters still applying in Board view.
    - _Requirements: 3.18, 4.1, 4.2, 4.3, 4.4, 4.5, 4.10, 4.11, 4.12, 4.13, 4.14, 4.15, 4.16, 4.17, 4.18, 4.19, 4.20, 11.1, 11.2_
  - [x] 6.5 Apply touch-target sizing and the live region to the Workshop page
    - Apply `touch-target` to checkboxes, switcher options, the grouping toggle, advance buttons and bar buttons; add the visually hidden status region for advance results; confirm the focus ring remains.
    - _Requirements: 10.1, 10.2, 10.3, 10.6_

- [x] 7. Checkpoint - Workshop
  - Ensure all unit and component tests pass, the existing Workshop and Dashboard component tests still pass, `dotnet format --verify-no-changes` is clean, and the warnings-as-errors build succeeds. Ask the user if questions arise.

- [x] 8. Workflows page
  - [x] 8.1 Add `StageStepper` and the Total stages column to `WorkflowList.razor`
    - Ordered list with an accessible name, pills joined by `aria-hidden` arrows, dashed optional pills with an "optional" label, clock icon and "waits N hours" text for timed stages, wrapping that keeps each arrow with the pill before it, and a right-aligned `Total stages` column after `Optional` with a `data-label`.
    - Add bUnit tests for the markup, optional and timed combinations, and the new column.
    - _Requirements: 5.1, 5.2, 5.3, 5.4, 5.5, 5.6, 5.7, 5.8, 5.9, 6.1, 6.2, 6.3, 6.4_

- [x] 9. Dashboard page
  - [x] 9.1 Rebuild the grid below the summary cards
    - Use equal-width columns (`col-md-6 col-xl-4`, Next market full width at medium sizes), `h-100` cards, and remove the right-column wrapper. Keep the four summary cards and all card ids unchanged.
    - _Requirements: 8.1, 8.2, 8.3, 8.4, 8.5, 8.6_
  - [x] 9.2 Make next actions advanceable
    - Show `StageAdvanceButton` (secondary style) for Ready items; keep Waiting, Blocked and Last stage items as they are, with a "Complete batch" link for the last stage. On success apply `BoardViewPatcher`, show a status message naming the product and stage, announce it, and reload only the production board with the dashboard result already in hand so the dashboard endpoint is not read again.
    - Add bUnit tests for success, busy, failure with retry, stale refresh, and a fake dashboard client whose call count stays at one after an advance.
    - _Requirements: 7.1, 7.2, 7.3, 7.4, 7.5, 7.6, 7.7, 7.8, 7.9, 7.10, 7.11, 7.12, 10.6_

- [x] 10. App shell
  - [x] 10.1 Create `UserArea` and restructure the sidebar
    - Make the sidebar a flex column (brand on the sidebar background, scrollable navigation, user area at the bottom) at 641 px and wider; hide the main-area top bar there; render `UserArea` in the sidebar footer and in the narrow top bar with distinct ids; keep sign-out behavior, the busy state, the error alert in the main area, the skip link and print rules.
    - _Requirements: 9.1, 9.2, 9.3, 9.4, 9.5, 9.6, 9.7, 9.8, 9.9, 10.1_
  - [x] 10.2 Update tests that depended on the old shell markup
    - Add bUnit tests for the user area and sign-out failure, and update any test that finds "Sign out" or the old top bar.
    - _Requirements: 9.6, 9.7, 12.5_

- [x] 11. Browser tests
  - [x] 11.1 Add Playwright flows for the Workshop
    - Select two lines and advance them; switch to Board and quick-advance a card; operate selection and advance by keyboard only. Keep dashboard loads within the existing rate-limit headroom.
    - _Requirements: 3.8, 3.16, 4.3, 4.14, 10.5, 12.4_
  - [x] 11.2 Add Playwright flows and layout checks for the Dashboard and shell
    - Advance from the Dashboard; check column counts and equal widths at 1280, 1000 and 600 px; check the sidebar spans the viewport and holds the user area; check touch-target sizes of at least 44 by 44 px for the controls listed in Requirement 10.2; check Board columns side by side and stacked.
    - _Requirements: 4.19, 4.20, 7.2, 8.1, 8.2, 8.3, 8.4, 8.5, 9.1, 9.3, 9.4, 10.1, 10.2, 12.4_

- [x] 12. Final checkpoint
  - Ensure `dotnet format PenguinPlank.sln --verify-no-changes`, the warnings-as-errors build, the full UnitTests, IntegrationTests and BrowserTests all pass, and that Staff screens show no cost data. Ask the user if questions arise.

- [x] 13. Wood badge fallback from the variant name
  - Extend `WoodBadgeBuilder` with a name-derived fallback (design section Wood badge fallback), pass `ProductInfo.VariantName` through `QueueRow`/`WoodBadgesFor` in the Workshop table and Board cards, and add example tests: composition wins over the name, name-derived Cherry/Walnut/Maple/Hickory, species words from the lookup, whole-word matching, no repeats, blank name, lookup failed (fixed words only).
  - _Requirements: 2.15, 2.16, 2.17, 2.18, 2.19_

## Notes

- Browser tests (task 11) depend on the dashboard rate-limit fix in PR #43 (the browser test host raises the costly-route limit). Merge or rebase onto it before running the browser suite.
- Task 5.1 touches `ProductionLineActions.razor`, which other tasks render. Keep its existing tests green before starting task 6.
- Implementation notes: the wood species route is `GET /api/v1/wood-species` (the catalog group prefix is `/api/v1`). Task 5.4 built `StageAdvanceButton` but left the table row action in `ProductionLineActions` as it was, because swapping it would change that component's success-message flow; the Board card and the Dashboard use the new button. The optional property-test tasks (marked `*`) were not implemented.
- Assumptions A1 to A5 in the requirements (stage-name board columns, user area in the sidebar footer, client-side bulk loop, 44 px targets, skip-not-override for bulk and quick advance) are open for review.

## Task Dependency Graph

```json
{
  "waves": [
    { "id": 0, "tasks": ["1.1", "1.2", "2.1", "2.3", "2.6", "2.9", "2.11", "2.13", "2.15", "4.1", "5.1", "10.1"] },
    { "id": 1, "tasks": ["2.2", "2.4", "2.5", "2.7", "2.8", "2.10", "2.12", "2.14", "2.16", "4.2", "5.2", "5.4", "8.1", "10.2"] },
    { "id": 2, "tasks": ["3", "4.3", "5.3"] },
    { "id": 3, "tasks": ["6.1", "9.1"] },
    { "id": 4, "tasks": ["6.2", "9.2"] },
    { "id": 5, "tasks": ["6.3"] },
    { "id": 6, "tasks": ["6.4"] },
    { "id": 7, "tasks": ["6.5"] },
    { "id": 8, "tasks": ["7"] },
    { "id": 9, "tasks": ["11.1", "11.2"] },
    { "id": 10, "tasks": ["12"] },
    { "id": 11, "tasks": ["13"] }
  ]
}
```
