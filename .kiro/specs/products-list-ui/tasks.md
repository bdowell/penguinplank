# Implementation Plan: Products List UI

## Overview

Browser-only change to the Products page. Pure helpers and before screenshots first, then the page in two steps (rows, then search, filter and grouping), then the checkpoint with after screenshots.

## Tasks

- [x] 1. Add the product list helpers
  - Create `ProductStatusTone`, `VariantSummaryText`, `ProductDetails`, `ProductGrouping` and `ProductCategoryOptions` in `src/PenguinPlank.Web/Catalog` per the design, with example tests for every case in the design's testing strategy.
  - _Requirements: 2.2, 3.1, 3.2, 3.3, 4.1, 4.2, 4.3, 5.3, 6.2, 8.1_

- [x] 2. Capture before screenshots
  - With a throwaway Playwright test (not committed), open the Products page as the Owner with seeded products in several categories (Draft, published and archived, with variants of different prices and woods) and save full-page screenshots at 1280 and 600 px to `%TEMP%\products-before-*.png`.
  - _Requirements: 8.4_

- [x] 3. Rebuild the product rows and layout
  - Name as link, no Edit button, one Status column, Variants column, wood pills, archived rows muted, variant and species reads once per load with the failure notice, shorter intro, and the `CatalogPage` alignment change. Update tests that relied on the Edit button or the old columns; add bUnit tests.
  - _Requirements: 1.1, 1.2, 1.3, 1.4, 2.1, 2.2, 2.3, 3.1, 3.4, 3.5, 4.1, 4.4, 7.1, 7.2, 7.3, 8.2, 8.3_

- [~] 4. Add live search, the category filter and grouping
  - Debounced search with `TimeProvider`, Enter, no Search button, Category filter including Uncategorized, Include archived applied at once, "Showing N of M products" and Clear filters, and the Group by category switch with collapsible headers and the pager hidden. Update tests that used the Search button; add bUnit tests.
  - _Requirements: 5.1, 5.2, 5.3, 5.4, 5.5, 5.6, 5.7, 6.1, 6.2, 6.3, 6.4, 8.2, 8.3_

- [~] 5. Final checkpoint
  - Format check, warnings-as-errors build, whole UnitTests project, whole BrowserTests project, and after screenshots (`%TEMP%\products-after-*.png`, grouping off and on) with the same throwaway test. Ask the user if questions arise.
  - _Requirements: 8.3, 8.4_

## Notes

- Tasks 3 and 4 both edit `ProductList.razor`, so they run one after the other.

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
