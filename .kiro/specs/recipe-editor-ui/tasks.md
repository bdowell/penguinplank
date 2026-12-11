# Implementation Plan: Recipe Editor UI

## Overview

Browser-only change to the Recipes page. Pure share function and before screenshots first, then the two components in parallel (they touch different files), then the checkpoint with after screenshots.

## Tasks

- [x] 1. Add the part share function
  - Create `RecipeShares.ForPart` in `src/PenguinPlank.Web/Costing` per the design, with the example tests listed in the design's testing strategy.
  - _Requirements: 1.5, 5.1_

- [x] 2. Capture before screenshots
  - With a throwaway Playwright test (not committed), open the Recipes page as the Owner with a saved two-part recipe and save full-page screenshots at 1920, 1280 and 600 px to `%TEMP%\recipe-before-*.png`.
  - _Requirements: 5.4_

- [x] 3. Update the recipe page (`LumberCosting.razor`)
  - Result tiles, the Add to order gate with its reason, removal of the bottom note, the 72rem editor width, and passing `TotalBoardFeet` to each part editor. Add bUnit tests and update any test that asserted the old totals markup or the bottom note.
  - _Requirements: 1.1, 1.2, 1.3, 1.4, 2.1, 2.2, 2.3, 2.4, 2.5, 3.1, 3.3, 5.2_

- [x] 4. Update the part editor (`RecipePartEditor.razor`)
  - The `TotalBoardFeet` parameter, the summary next to the name, the board feet badge with share, and the `recipe-number` input sizing. Add bUnit tests and update any test that asserted the old header markup.
  - _Requirements: 1.5, 3.2, 3.3, 4.1, 4.2, 4.3, 4.4, 5.2_

- [x] 5. Final checkpoint
  - Format check, warnings-as-errors build, whole UnitTests project, whole BrowserTests project, and the after screenshots to `%TEMP%\recipe-after-*.png` with the same throwaway test. Ask the user if questions arise.
  - _Requirements: 5.3, 5.4_

## Notes

- Task 3 passes `TotalBoardFeet` to `RecipePartEditor`, which task 4 adds. Whichever finishes second makes sure both sides compile together.

## Task Dependency Graph

```json
{
  "waves": [
    { "id": 0, "tasks": ["1", "2"] },
    { "id": 1, "tasks": ["3", "4"] },
    { "id": 2, "tasks": ["5"] }
  ]
}
```
