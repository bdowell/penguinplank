# Design Document

## Overview

Navigation data change in `NavigationCatalog`, markup removals in two Page_Wrappers, two page deletions, and wrapper class changes. No API change.

## Components and Interfaces

| Item | Change |
|---|---|
| `NavigationCatalog` Products section | Routes `["catalog", "stock"]`; tabs `new("Products", "catalog/products", ["catalog/products", "catalog/import", "catalog/pieces"])`, `new("Variants", "catalog/variants", ["catalog/variants"])`, `new("Inventory", "stock", ["stock"])`. Check how `FindTab` matches prefixes so `catalog/variants` does not match the Products tab. |
| `CatalogPage.razor` | Remove the `nav` with the Products/Variants `nav-tabs`; keep the section, heading and description. |
| `MarketPage.razor` | Remove the Events/New event `nav-tabs`; when `ShowNewEvent`, render the heading and an `a.btn.btn-primary#new-event` "New event" (href `events/new`) in a `d-flex flex-wrap align-items-center gap-2` header; replace `container-xl px-2` with `px-2`. |
| `LookupPage.razor`, `PhotosListings.razor` | Delete. |
| `StockPage.razor` | `container-xl px-2` becomes `px-2`. |
| `OpsPage.razor` | Non-compact `container-xl` becomes no container class (compact keeps `container-fluid`). |
| `SalesShell.razor.css` | `margin: 0 auto` becomes `margin: 0`. |

## Data Models

None.

## Error Handling

Visits to the removed routes fall through to the router's not-found content.

## Testing Strategy

- Update `PhaseBNavigationTests`, `CatalogShellComponentTests`, `MarketPageComponentTests` and the browser `NavigationSmokeTests`/`CoreWorkflowSmokeTests` where they reference the old tabs, `Lookup`, `Photos & Listings` or "New event" as a tab.
- New bUnit tests: Products section tabs and current-tab matching for each route; no `nav-tabs` inside `CatalogPage` and `MarketPage`; "New event" button for the Owner only; no `container-xl` in any Page_Wrapper.
- Throwaway Playwright test (not committed) for before and after screenshots.
