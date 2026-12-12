# Implementation Plan: Variants List UI

## Overview

Second of three stacked PRs. Helpers, the server barcode match and the before screenshots first, then the rows, then search and grouping, then the checkpoint.

## Tasks

- [x] 1. Add the variant list helpers
  - Create `VariantStockText`, `VariantGrouping`, `VariantNameText` and `VariantListText` in `src/PenguinPlank.Web/Catalog` per the design, with example tests.
  - _Requirements: 2.1, 3.1, 3.2, 3.3, 4.4, 5.2, 7.1_

- [x] 2. Match an exact barcode in the variant search
  - Extend the variant search filter in `EfCatalogReader` and add the integration tests against real SQL Server.
  - _Requirements: 4.2, 7.2_

- [x] 3. Capture before screenshots
  - With a throwaway Playwright test (not committed), open the Variants page as the Owner with seeded variants (several products, a recipe on one variant, archived, unpriced, a zero and a positive Shopify count if the fixture allows) and save screenshots at 1280 and 600 px to `%TEMP%\variants-before-*.png`.
  - _Requirements: 7.5_

- [x] 4. Rebuild the variant rows
  - SKU link, no Edit button, `RecipeCell`, product and variant names with the failure notice, wood pills, Archived badge and muted row, stock and price text, shorter intro. Update tests that relied on the Edit button, the recipe buttons or the Status column; add bUnit tests.
  - _Requirements: 1.1, 1.2, 1.3, 1.4, 1.5, 2.1, 2.2, 2.3, 2.4, 2.5, 3.1, 3.2, 3.3, 3.4, 6.1, 7.3_

- [x] 5. Add live search and grouping
  - Debounced search, Enter, no Search button, Include archived applied at once, "Showing N of M variants" and Clear filters, Group by product with collapsible headers and the pager hidden. Update tests that used the Search button; add bUnit tests.
  - _Requirements: 4.1, 4.3, 4.4, 4.5, 5.1, 5.2, 5.3, 5.4, 7.3_

- [x] 6. Final checkpoint
  - Format check, warnings-as-errors build, whole UnitTests, IntegrationTests and BrowserTests projects, and after screenshots (`%TEMP%\variants-after-*.png`, grouping off and on). Ask the user if questions arise.
  - _Requirements: 7.4, 7.5_

## Notes

- Based on `feature/navigation-flatten` (PR #53). Retarget to `main` after #53 merges.
- Tasks 4 and 5 both edit `VariantList.razor`, so they run one after the other.

## Task Dependency Graph

```json
{
  "waves": [
    { "id": 0, "tasks": ["1", "2", "3"] },
    { "id": 1, "tasks": ["4"] },
    { "id": 2, "tasks": ["5"] },
    { "id": 3, "tasks": ["6"] }
  ]
}
```
