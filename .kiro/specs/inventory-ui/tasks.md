# Implementation Plan: Inventory UI

## Overview

Third of three stacked PRs. Helpers and before screenshots first, then the page shell and balances (one file set), then movements, then the checkpoint.

## Tasks

- [x] 1. Add the inventory helpers
  - Create `BalanceRowModel`, `BalanceRows`, `BalanceFilter`, `BalanceSummaryText`, `BalanceCostColumns`, `MovementTypeTone` and `MovementLineSign` in `src/PenguinPlank.Web/Stock` per the design, with example tests.
  - _Requirements: 2.3, 2.4, 2.5, 2.6, 2.7, 3.1, 3.2, 3.3, 3.4, 4.1, 4.2, 5.1_

- [x] 2. Capture before screenshots
  - With a throwaway Playwright test (not committed), seed workshop balances (zero and non-zero, one with a Shopify count that differs, one that matches), a few movements of different types, and save Balances and Movements at 1280 and 600 px to `%TEMP%\inventory-before-*.png`.
  - _Requirements: 5.4_

- [x] 3. Rebuild the page shell and balances
  - Heading and intro, view switch, "Record a stock change" panel with the `OnRecorded` callback, once-per-load variant, product and species reads without the 200 limit, and the new balances view (rows, Shopify column, difference badge, filters, summary, cost columns rule). Update tests that used the old section buttons, Apply filters on balances or the "Stock" heading; add bUnit tests.
  - _Requirements: 1.1, 1.2, 1.3, 1.4, 1.5, 1.6, 2.1, 2.2, 2.3, 2.4, 2.5, 2.6, 2.7, 3.1, 3.2, 3.3, 3.4, 3.5, 5.2_

- [-] 4. Improve the movements view
  - Type badges, product and variant names with signed quantities, local dates; keep filters, carried cost and paging. Update and add tests.
  - _Requirements: 4.1, 4.2, 4.3, 4.4, 5.2_

- [~] 5. Final checkpoint
  - Format check, warnings-as-errors build, whole UnitTests, IntegrationTests and BrowserTests projects, and after screenshots (`%TEMP%\inventory-after-*.png`, plus the open panel). Ask the user if questions arise.
  - _Requirements: 5.3, 5.4_

## Notes

- Based on `feature/variants-list-ui` (PR #54). Retarget to `main` after #54 merges.
- Task 3 owns `StockPage.razor`, `StockBalancesView.razor` and `StockEntryForm.razor`; task 4 owns `StockMovementsView.razor`. They run one after the other because task 4 uses the data task 3 passes down.

## Task Dependency Graph

```json
{
  "waves": [
    { "id": 0, "tasks": ["1", "2"] },
    { "id": 1, "tasks": ["3"] },
    { "id": 2, "tasks": ["4"] },
    { "id": 3, "tasks": ["5"] }
  ]
}
```
