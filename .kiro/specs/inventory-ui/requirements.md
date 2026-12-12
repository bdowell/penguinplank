# Requirements Document

## Introduction

The Inventory tab opens the Stock page (`/stock`, `Pages/Stock/StockPage.razor`). A row of six buttons mixes two views (Balances, Movements) with four actions (Receive, Damage, Donation, Adjust). The Balances table shows "SKU (variant name)" without the product, Unit cost and Total cost columns that are 0.00 on every row in the dev data (172 balances, all zero cost), and zero-quantity rows (67 of 172). Its variant filter needs an Apply button. The Shopify count is not shown, although Shopify is the source of truth for stock. The page also loads only the first 200 variants for its labels. This change separates views from actions and makes the balances easier to read, with the Shopify count next to the local count. It is the third of three stacked PRs and starts from the Variants branch. It changes the browser client only.

Verified in code (branch `feature/variants-list-ui`, `97ff89c`):

- `InventoryBalanceResponse` has `VariantId`, `LocationId`, `Quantity`, `UnitCost` and `TotalCost`. `StockBalancesView` shows only the workshop location (`WorkshopLocation.LoadAsync`) and pages through balances with an Apply-filters form.
- `InventoryMovementResponse` has `MovementType` (`Receipt`, `Transfer`, `Sale`, `Return`, `Damage`, `Donation`, `Correction`), `MovementDate`, `Reason`, `SourceLocationId`, `DestinationLocationId` and `Lines` (variant and quantity).
- `StockEntryForm` records a stock change of a given `Kind` (Receipt, Damage, Donation, Adjustment) and shows a success message; Adjust is Owner only.
- `StockPage` reads variants with one request of 200 (`PagingOptions(1, 200)`).
- The Shopify count comes from `ShopifyStockLookup` and `VariantStockText`; product names and wood pills follow the Variants page pattern.

## Glossary

- **Inventory_Page**: the `/stock` page.
- **Balance_Row**: one variant's workshop balance.
- **Stock_Change_Panel**: the panel that records Receive, Damage, Donation or Adjust.
- **Shopify_Count**: the available quantity Shopify reported at the last sync.

## Requirements

### Requirement 1: Views and actions

**User Story:** As a user, I want views and actions separated, so that I can tell looking from changing.

#### Acceptance Criteria

1. THE Inventory_Page SHALL use the heading "Inventory" to match its tab, and a one-sentence intro.
2. THE Inventory_Page SHALL show a two-option view switch, "Balances" and "Movements", with `aria-pressed`, defaulting to Balances.
3. THE Inventory_Page SHALL show a "Record a stock change" button that opens the Stock_Change_Panel above the current view.
4. THE Stock_Change_Panel SHALL let the user choose the change type (Receive, Damage, Donation, and Adjust for the Owner only), show that type's existing help text, and render the existing `StockEntryForm` for it.
5. WHEN a stock change is recorded, THE Inventory_Page SHALL keep the success message visible, close or reset the panel, and reload the current view.
6. THE Inventory_Page SHALL let the user close the Stock_Change_Panel without recording.

### Requirement 2: Readable balances

**User Story:** As a user, I want balances that name the product and hide noise, so that I see what I actually hold.

#### Acceptance Criteria

1. THE Balance_Row SHALL show the product name, the variant name (or "Default"), the SKU in small text, and wood pills, like the Variants page.
2. THE Inventory_Page SHALL read all variants and product names once per page load, with no 200-item limit.
3. THE Balance_Row SHALL show the quantity right-aligned with digits of equal width, and a zero quantity in muted text.
4. THE Inventory_Page SHALL show a "Hide zero balances" switch, on by default, that hides rows with a quantity of zero.
5. THE Inventory_Page SHALL show a filter box that narrows the balances by product name, variant name or SKU as the user types, with no Apply button.
6. THE Inventory_Page SHALL show a summary "N units across M items" for the rows shown.
7. THE Inventory_Page SHALL show the Unit cost and Total cost columns only to the Owner and only when at least one shown balance has a cost above zero.

### Requirement 3: Shopify count next to local stock

**User Story:** As a user, I want the Shopify count next to the local count, so that I can spot differences before they cause problems.

#### Acceptance Criteria

1. THE Balance_Row SHALL show an "In Shopify" value next to the local quantity, using `VariantStockText` (a number, "0 · Out of stock", or "Unknown" with its reason).
2. WHERE the Shopify_Count is known and differs from the local quantity, THE Balance_Row SHALL show a Warning badge "Differs by N" (N is the absolute difference) and a subtle warning tint on the row.
3. WHERE the Shopify_Count equals the local quantity or is unknown, THE Balance_Row SHALL show no difference badge.
4. THE Inventory_Page SHALL show a "Only differences" switch, off by default, that shows only rows with a difference badge.
5. THE Inventory_Page SHALL read the Shopify_Count for the shown variants in batches, and SHALL show the existing read-failed explanation once if the read fails.

### Requirement 4: Movements

**User Story:** As a user, I want each movement's type and direction clear, so that I can read the history quickly.

#### Acceptance Criteria

1. THE Movements view SHALL show the movement type as a Status_Badge: Receipt and Return Success, Sale Info, Transfer Neutral, Damage and Donation Warning, Correction Neutral.
2. THE Movements view SHALL show each line as the product and variant name with a signed quantity relative to the workshop: "+N" in success text when stock came into the workshop, "−N" in danger text when it left, and the signed correction amount for a Correction.
3. THE Movements view SHALL show the date in the business time zone instead of UTC text.
4. THE Movements view SHALL keep its existing filters and their validation, the Owner-only carried cost, and paging.

### Requirement 5: Verification

**User Story:** As the owner, I want tests and screenshots, so that later changes do not undo this.

#### Acceptance Criteria

1. THE change SHALL include unit tests for the balance filtering, the difference calculation, the cost-column rule, the summary text, the movement type badges and the signed line quantity.
2. THE change SHALL include component tests for the view switch, the Stock_Change_Panel for Owner and Staff (Adjust only for the Owner), the reload after a recorded change, the balance rows, hide zero, the filter box, the Shopify column and difference badge, only differences, the cost columns rule and the movements rows.
3. THE change SHALL keep the format check, the warnings-as-errors build and all existing unit, integration and browser tests passing, updating tests that used the old section buttons, the Apply-filters button on balances or the "Stock" heading.
4. THE change SHALL include before and after screenshots of Balances and Movements at 1280 and 600 px, and of the open Stock_Change_Panel at 1280 px.
