# Requirements Document

## Introduction

The Variants page (`/catalog/variants`, `Pages/Catalog/VariantList.razor`) lists SKU, variant name, the Shopify count, retail price and status, with a dark Edit button and an Owner-only recipe button on every row. The orange "Add recipe" button reads as the main action on most rows, the outline "Edit recipe" looks disabled, the product a variant belongs to is not shown, and "Active" repeats on every row. This change brings the Variants page in line with the redesigned Products page. It is the second of three stacked PRs and starts from the navigation branch.

It changes the browser client, plus one small server change: the variant search also matches a barcode exactly, so the removed Lookup page's barcode search is still available from the catalog.

Verified in code (branch `feature/navigation-flatten`, `5e2c387`):

- `VariantResponse` has `Sku`, `Name`, `Barcode`, `ProductId`, `RetailPrice`, `Currency`, `WoodComposition` and `IsActive`. The server search (`EfCatalogReader`) matches the SKU, the variant name or the product name, and not the barcode.
- The Shopify count comes from `ShopifyStockLookup` (batches of 50 against `/api/v1/fulfillment/stock`, a database read of the last sync, not rate limited). `ShopifyStockText` formats the count and the reason when it is unknown.
- Recipe presence comes from `VariantRecipeLookup` (Owner only). `RecipeLink.razor` renders the recipe buttons.
- The Products page helpers exist: `VariantSummaryText.FormatMoney`, `WoodBadgeBuilder` with the name fallback, `WoodBadges.razor`, `StatusBadge`, and the live-search and grouping patterns in `ProductList.razor`.

## Glossary

- **Variants_Page**: the `/catalog/variants` page.
- **Variant_Row**: one variant in the list.
- **Recipe_Cell**: the Owner-only cell that shows whether the variant has a lumber recipe.
- **Product_Group**: the variants of one product shown under a header when grouping is on.

## Requirements

### Requirement 1: Lighter row actions

**User Story:** As a user, I want the SKU to open the variant and the recipe state to be quiet, so that the list is not a wall of buttons.

#### Acceptance Criteria

1. THE Variant_Row SHALL show the SKU as a link to the variant's edit page, keeping the row header id `variant-{id}`, with a touch target at least 44 px tall.
2. THE Variants_Page SHALL NOT show a separate Edit button on each row.
3. WHERE the user is the Owner, THE Variants_Page SHALL show a "Recipe" column; for an active variant with a recipe the Recipe_Cell SHALL show a Success "Recipe" badge linking to the recipe, and for an active variant without one it SHALL show a muted "Add recipe" link; archived variants SHALL show nothing.
4. WHILE the recipe lookup has not succeeded, THE Recipe_Cell SHALL be empty, as today.
5. THE Variants_Page SHALL NOT show the Recipe column to Staff.

### Requirement 2: Product, wood and status in the row

**User Story:** As a user, I want each variant's product and woods shown, so that I can tell variants with similar names apart.

#### Acceptance Criteria

1. THE Variant_Row SHALL show the product name and, below it, the variant name (or "Default" in muted text when the variant has no name).
2. THE Variants_Page SHALL read all product names once per page load.
3. THE Variant_Row SHALL show the variant's wood pills using `WoodBadgeBuilder` with the name fallback, reading the species lookup once per page load.
4. THE Variants_Page SHALL drop the Status column; THE Variant_Row of an archived variant SHALL show a Neutral "Archived" badge next to the SKU and muted row text.
5. IF the product names cannot be read, THEN THE Variant_Row SHALL show the variant name only and the page SHALL show a notice that product names are unavailable.

### Requirement 3: Stock and price

**User Story:** As a user, I want out-of-stock variants and prices easy to read, so that I can see what I can sell.

#### Acceptance Criteria

1. WHERE the Shopify count is a number above zero, THE Variant_Row SHALL show it as a plain number.
2. WHERE the Shopify count is zero, THE Variant_Row SHALL show "0" with the muted text "Out of stock".
3. WHERE the Shopify count is unknown, THE Variant_Row SHALL keep today's text and reason from `ShopifyStockText`.
4. THE Variant_Row SHALL show the retail price with `VariantSummaryText.FormatMoney` ("$85", "$85.50", "45 CAD"), and "Not set" in muted text when there is no price.

### Requirement 4: Live search, barcode match and archived

**User Story:** As a user, I want results while I type and to find a variant by scanning its barcode, so that I no longer need a separate lookup page.

#### Acceptance Criteria

1. WHEN the user stops typing for 300 milliseconds, THE Variants_Page SHALL search; WHEN the user presses Enter, it SHALL search at once; THE page SHALL NOT show a Search button.
2. THE Penguin_Plank_Api variant search SHALL also match a variant whose barcode equals the search term exactly (after trimming), in addition to the SKU, variant name and product name.
3. THE "Include archived" option SHALL apply immediately.
4. THE Variants_Page SHALL show "Showing N of M variants" while a search is active or archived variants are included, with a "Clear filters" button.
5. THE Variants_Page SHALL read the time for the search delay through `TimeProvider`.

### Requirement 5: Group by product

**User Story:** As a user, I want to see variants grouped under their product, so that I can review one product's range at a time.

#### Acceptance Criteria

1. THE Variants_Page SHALL show a "Group by product" switch (id `variant-group`), off by default.
2. WHILE grouping is on, THE Variants_Page SHALL show every matching variant under one collapsible header per product, sorted by product name, each header showing the product name and its variant count, and SHALL hide the pager.
3. WHILE grouping is on, THE Variants_Page SHALL read the Shopify counts and recipe presence for every shown variant, in batches.
4. WHEN the user collapses a header, THE Variants_Page SHALL hide that group's rows and expose the state with `aria-expanded`.

### Requirement 6: Intro

**User Story:** As a user, I want a short intro, so that the list starts higher on the page.

#### Acceptance Criteria

1. THE Variants_Page SHALL replace its intro with one short sentence and keep the "Add variant" button and its link.

### Requirement 7: Verification

**User Story:** As the owner, I want tests and screenshots, so that later changes do not undo this.

#### Acceptance Criteria

1. THE change SHALL include unit tests for the stock text, the variant grouping and the default-name text.
2. THE change SHALL include an integration test against real SQL Server that the variant search matches an exact barcode and does not match a partial barcode.
3. THE change SHALL include component tests for the SKU link, the Recipe column for Owner and Staff, product names and their failure notice, wood pills, the archived badge, stock and price text, live search with a fixed time, Enter, Include archived, Clear filters and grouping with collapse.
4. THE change SHALL keep the format check, the warnings-as-errors build and all existing unit, integration and browser tests passing, updating tests that relied on the Edit button, the recipe buttons, the Status column or the Search button.
5. THE change SHALL include before and after screenshots at 1280 and 600 px, with grouping off and on.
