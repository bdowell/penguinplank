# Requirements Document

## Introduction

The Products page (`/catalog/products`, `Pages/Catalog/ProductList.razor`) is a table of name, category, publication and status, with a dark "Edit" button on every row. In the dev data all 59 products are Draft and active, so two of the four columns repeat the same word on every row, and the Edit buttons are the heaviest thing on the page. The page also shows nothing about the variants under each product. This change makes the list easier to scan and more useful. It changes the browser client only: no API, contract or data change.

Verified in code and dev data on `main` (`8e55362`):

- `ProductResponse` has `Name`, `Category`, `PublicationState` (`Draft` or `PublicApproved`) and `IsActive`. `VariantResponse` has `ProductId`, `RetailPrice`, `Currency`, `WoodComposition`, `Name` and `IsActive`.
- `ProductListQuery` supports `Search`, `Category`, `PublicationState` and `IncludeArchived`. The list is paged, 20 per page (`CatalogListModel.DefaultPageSize`).
- The catalog list endpoints are not rate limited. Dev data: 59 products in 17 categories, 133 variants.
- `CatalogPage` wraps the content in `container-xl`, which centers it, so the page content does not line up with the Catalog tabs above it.
- The wood badge helpers from the shop-floor work exist (`WoodBadgeBuilder` with the name fallback, `WoodBadges.razor`, the `/api/v1/wood-species` lookup).

## Glossary

- **Products_Page**: the `/catalog/products` page.
- **Product_Row**: one product in the list.
- **Status_Badge**: the shared badge component (`Layout/StatusBadge.razor`).
- **Variant_Summary**: the variant count and retail price range of one product.
- **Category_Group**: the products of one category shown under a header when grouping is on.

## Requirements

### Requirement 1: Lighter row actions

**User Story:** As a user, I want the product name to open the product, so that the list is not dominated by a button on every row.

#### Acceptance Criteria

1. THE Product_Row SHALL show the product name as a link to the product's edit page.
2. THE Products_Page SHALL NOT show a separate "Edit" button on each row.
3. THE name link SHALL have a visible focus ring and a touch target at least 44 px tall.
4. THE Product_Row SHALL keep the row header id `product-{id}` so existing links and tests still find it.

### Requirement 2: One status column with badges

**User Story:** As a user, I want status shown only when it tells me something, so that unusual products stand out.

#### Acceptance Criteria

1. THE Products_Page SHALL replace the Publication and Status columns with one "Status" column.
2. THE Status column SHALL show a Neutral "Draft" badge for a Draft product, a Success "Published" badge for a `PublicApproved` product, and a Neutral "Archived" badge for an archived product, in addition to its publication badge.
3. THE Product_Row of an archived product SHALL show its name in muted text.

### Requirement 3: Variants and prices

**User Story:** As a user, I want to see how many variants each product has and what they sell for, so that I do not have to open each product.

#### Acceptance Criteria

1. THE Product_Row SHALL show a Variant_Summary such as "3 variants · $45–$85", counting only active variants unless archived products are included.
2. WHERE every counted variant has the same price, THE Variant_Summary SHALL show one price; WHERE no counted variant has a price, it SHALL show "No price"; WHERE a product has no counted variants, it SHALL show "No variants".
3. WHERE the variants use more than one currency, THE Variant_Summary SHALL show the range per currency.
4. THE Products_Page SHALL read all variants once per page load and SHALL NOT read them again when the search, filter or page changes.
5. IF the variants cannot be read, THEN THE Products_Page SHALL still show the products, leave the Variant_Summary empty, and show a notice that variant details are unavailable.

### Requirement 4: Wood pills

**User Story:** As a user, I want each product's woods as colored pills, so that I can spot Cherry, Walnut and Maple products at a glance.

#### Acceptance Criteria

1. THE Product_Row SHALL show the distinct woods of its counted variants as wood pills, using the same `WoodBadgeBuilder` rules and colors as the Workshop, including the name fallback.
2. THE Product_Row SHALL show at most three wood pills and a "+N" pill for the rest.
3. WHERE no wood can be found for a product, THE Product_Row SHALL show no pill.
4. THE Products_Page SHALL read the wood species lookup once per page load; IF it fails, THEN the Workshop name fallback words (Cherry, Walnut, Maple) still apply.

### Requirement 5: Live search and category filter

**User Story:** As a user, I want results to update while I type and to filter by category, so that I find a product quickly.

#### Acceptance Criteria

1. WHEN the user stops typing in the search box for 300 milliseconds, THE Products_Page SHALL search; WHEN the user presses Enter, it SHALL search at once.
2. THE Products_Page SHALL NOT show a separate Search button.
3. THE Products_Page SHALL show a Category filter with "All categories" and every category that has at least one product, sorted by name, plus "Uncategorized" when a product has no category.
4. WHEN the user picks a category, THE Products_Page SHALL show only products in that category, using the server `Category` filter where possible.
5. THE "Include archived" option SHALL apply immediately, without a Search button.
6. THE Products_Page SHALL show "Showing N of M products" while a search or filter is active, and a "Clear filters" button.
7. THE Products_Page SHALL read the current time through `TimeProvider` for the search delay, so it can be tested without waiting.

### Requirement 6: Group by category

**User Story:** As a user, I want to group the list by category, so that I can review one kind of product at a time.

#### Acceptance Criteria

1. THE Products_Page SHALL show a "Group by category" switch next to the filters, off by default.
2. WHILE grouping is on, THE Products_Page SHALL show the products that match the search and filters under one collapsible header per category, sorted by category name with "Uncategorized" last, each header showing the category and its product count.
3. WHILE grouping is on, THE Products_Page SHALL show every matching product on one page and SHALL hide the pager.
4. WHEN the user collapses a header, THE Products_Page SHALL hide that group's rows and keep the header, and the header SHALL expose its state with `aria-expanded`.

### Requirement 7: Layout and intro

**User Story:** As a user, I want the page content aligned with the tabs above it and a short intro, so that the page looks tidy.

#### Acceptance Criteria

1. THE catalog pages SHALL align their content with the left edge of the Catalog tabs instead of centering it, by changing the shared `CatalogPage` wrapper.
2. THE Products_Page SHALL replace its two-sentence intro with one short sentence.
3. THE Products_Page SHALL keep the "Add product" and "Import catalog" actions, their ids and the Owner-only rule for Import catalog.

### Requirement 8: Verification

**User Story:** As the owner, I want tests and screenshots, so that later changes do not undo this.

#### Acceptance Criteria

1. THE change SHALL include unit tests for the Variant_Summary text, the product status badges, the per-product wood pills and the category grouping, including empty and mixed-currency cases.
2. THE change SHALL include component tests for the name link, the status column, the variant and wood details, the variant-read failure notice, the search delay with a fixed time, Enter, the category filter, Include archived, Clear filters and grouping with collapse.
3. THE change SHALL keep the format check, the warnings-as-errors build and all existing unit and browser tests passing, updating tests that relied on the Edit button, the old columns or the Search button.
4. THE change SHALL include before and after screenshots of the Products_Page at 1280 and 600 px, with grouping off and on.
