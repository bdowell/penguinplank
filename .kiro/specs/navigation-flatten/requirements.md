# Requirements Document

## Introduction

The browser client has three levels of navigation in places: the sidebar, a tab strip per section (`Layout/SectionTabs.razor`, driven by `Shell/NavigationCatalog.cs`), and a second tab strip inside some pages. The second strip appears in `Pages/Catalog/CatalogPage.razor` (Products | Variants) and `Pages/Markets/MarketPage.razor` (Events | New event, where "New event" is an action). The Products section also has a Lookup tab that repeats the lookup panel the Sales page already embeds, and a Photos & Listings tab that opens an empty placeholder. Page wrappers also differ: some center their content (`container-xl` in `MarketPage`, `StockPage`, non-compact `OpsPage`; `margin: 0 auto` in `SalesShell`) while the catalog pages are left-aligned, so content starts at different places on different pages.

This change gives every section a single level of tabs, removes the Lookup and Photos & Listings tabs, and aligns every page's content to the left. It changes the browser client only.

Verified in code on `main` (`b427586`): `NavigationCatalog` defines the Products section with tabs Catalog (`catalog/products`), Inventory (`stock`), Photos & Listings (`photos-listings`) and Lookup (`lookup`); `/lookup` is `Pages/Sales/LookupPage.razor`, which only wraps `ItemLookupPanel`, also used by `Pages/Sales/SaleEntryForm.razor`; `/photos-listings` is a `PlaceholderPage`; no other page links to `/lookup` or `/photos-listings`.

## Glossary

- **Section_Tabs**: the single tab strip under the page header for the current sidebar section.
- **Nested_Tabs**: a second tab strip inside a page, below the Section_Tabs.
- **Page_Wrapper**: the shared component that frames a page (`CatalogPage`, `MarketPage`, `StockPage`, `OpsPage`, `SalesShell`).
- **Web_Client**: the Blazor WebAssembly browser client.

## Requirements

### Requirement 1: One level of tabs

**User Story:** As a user, I want one row of tabs per section, so that I always know where I am.

#### Acceptance Criteria

1. THE Products section SHALL show the Section_Tabs "Products" (`catalog/products`), "Variants" (`catalog/variants`) and "Inventory" (`stock`), in that order.
2. THE Products tab SHALL be the current tab on `catalog/products`, `catalog/products/...`, `catalog/import` and `catalog/pieces...`; THE Variants tab SHALL be current on `catalog/variants` and `catalog/variants/...`; THE Inventory tab SHALL be current on `stock`.
3. THE catalog pages SHALL NOT show Nested_Tabs.
4. THE event pages SHALL NOT show Nested_Tabs; WHERE the Owner may create events, THE events list SHALL show a "New event" button next to the page heading that opens `events/new`.
5. THE Web_Client SHALL keep the sidebar sections, their order and their Owner-only rules unchanged.

### Requirement 2: Remove Lookup and Photos & Listings

**User Story:** As a user, I want only tabs that lead somewhere useful, so that I do not land on duplicate or empty pages.

#### Acceptance Criteria

1. THE Products section SHALL NOT show a Lookup tab or a Photos & Listings tab.
2. THE Web_Client SHALL remove the `/lookup` page and the `/photos-listings` placeholder page; a visit to either address SHALL show the existing not-found page.
3. THE Sales page SHALL keep the embedded item lookup panel unchanged.

### Requirement 3: Consistent page alignment

**User Story:** As a user, I want every page to start at the same place, so that the app feels consistent.

#### Acceptance Criteria

1. EVERY Page_Wrapper SHALL align its content to the left edge of the content area instead of centering it.
2. THE Sales and item lookup frame SHALL keep its narrow maximum width (48rem), aligned left.
3. THE compact Workshop and Dashboard pages SHALL keep their current full-width layout.

### Requirement 4: Verification

**User Story:** As the owner, I want tests and screenshots, so that the navigation stays consistent.

#### Acceptance Criteria

1. THE change SHALL update the navigation tests for the new Products tabs and the removed tabs, and add tests that no catalog or event page renders Nested_Tabs.
2. THE change SHALL add a component test for the "New event" button for the Owner and its absence for Staff.
3. THE change SHALL keep the format check, the warnings-as-errors build and all existing unit and browser tests passing, updating tests that navigated through the removed tabs or pages.
4. THE change SHALL include before and after screenshots of the Products, Variants, Inventory, Events, Sales and Workshop Workflows pages at 1280 px.
