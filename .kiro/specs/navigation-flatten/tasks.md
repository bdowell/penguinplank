# Implementation Plan: Flatten Navigation

## Overview

Before screenshots first, then the navigation and Events change, then the wrapper alignment, then the checkpoint with after screenshots.

## Tasks

- [x] 1. Capture before screenshots
  - With a throwaway Playwright test (not committed), sign in as the Owner and save full-page screenshots at 1280 px of Products, Variants, Inventory, Events, Sales and Workshop Workflows to `%TEMP%\nav-before-*.png`.
  - _Requirements: 4.4_

- [x] 2. Flatten the Products and Events navigation
  - Update `NavigationCatalog`, remove the Nested_Tabs from `CatalogPage` and `MarketPage`, add the "New event" button, left-align `MarketPage`, and delete the Lookup and Photos & Listings pages. Update and add the navigation, catalog shell and market page tests.
  - _Requirements: 1.1, 1.2, 1.3, 1.4, 1.5, 2.1, 2.2, 2.3, 3.1, 4.1, 4.2_

- [x] 3. Left-align the remaining page wrappers
  - Update `StockPage`, `OpsPage` and `SalesShell.razor.css`, and add a test that no Page_Wrapper uses `container-xl`.
  - _Requirements: 3.1, 3.2, 3.3, 4.1_

- [x] 4. Final checkpoint
  - Format check, warnings-as-errors build, whole UnitTests and BrowserTests projects (updating tests that used the removed tabs or pages), and after screenshots to `%TEMP%\nav-after-*.png`. Ask the user if questions arise.
  - _Requirements: 4.3, 4.4_

## Notes

- This is the first of three stacked PRs (navigation, then Variants, then Inventory). The Variants and Inventory branches start from this one.

## Task Dependency Graph

```json
{
  "waves": [
    { "id": 0, "tasks": ["1"] },
    { "id": 1, "tasks": ["2", "3"] },
    { "id": 2, "tasks": ["4"] }
  ]
}
```
