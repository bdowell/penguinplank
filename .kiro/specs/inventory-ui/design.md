# Design Document

## Overview

Browser-only change. `StockPage` becomes a view switch plus an action button; `StockBalancesView` reads all workshop balances once (they are small: 172 in dev data) and filters them on the client; `StockMovementsView` keeps its server filters and paging and gets badges, signed quantities and local dates. Pure helpers in `PenguinPlank.Web.Stock` decide every rule.

## Components and Interfaces

| Type | Signature | Notes |
|---|---|---|
| `BalanceRowModel` | `record (InventoryBalanceResponse Balance, string ProductName, string VariantName, string Sku, WoodBadgeSet Wood, VariantStockView Shopify, int? ShopifyCount, int? Difference)` | `Difference` = `|Shopify − local|` when the Shopify count is known and differs, else null. |
| `BalanceRows.Build` | `(balances, variantsById, productNames, species, stockById, stockRead)` → `IReadOnlyList<BalanceRowModel>` | Sorted by product name, then variant name, then SKU. Read how `FulfillmentStockItemResponse` exposes the known count. |
| `BalanceFilter` | `record (string? Text, bool HideZero = true, bool OnlyDifferences = false)` with `Apply(rows)` | Text matches product name, variant name or SKU, trimmed, case-insensitive. |
| `BalanceSummaryText.For(rows)` | "N units across M items" (singular forms) | |
| `BalanceCostColumns.Show(rows, isOwner)` | true only for the Owner when any shown row has `UnitCost > 0` | |
| `MovementTypeTone.For(string type)` | `StatusBadgeModel` per Requirement 4.1; unknown types Neutral with the raw text | Text in words: "Receipt", "Return", "Sale", "Transfer", "Damage", "Donation", "Correction". |
| `MovementLineSign.For(movement, line, workshopLocationId)` | signed `int` | Into the workshop (destination is the workshop) positive, out of it (source is the workshop) negative; `Correction` uses the line's own signed quantity. Verify the sign conventions against `StockCommandValidator`/the domain before coding and record them in the XML doc. |

Page structure: header row with the heading and the "Record a stock change" button (`#stock-record`), the view switch (`#stock-view-balances`, `#stock-view-movements`, same look as the Workshop `ViewSwitcher`), the optional `StockChangePanel` (type radio buttons or a segmented control, the type's help text, `StockEntryForm`, and a Close button), then the view. `StockEntryForm` gains an optional `OnRecorded` `EventCallback` raised after a successful record, used to reload the view; its own success message stays.

Data: `StockPage` reads all variants (`PageCollector` over `ListVariantsAsync`, archived included), all product names and the species lookup once per load and passes them to both views. `StockBalancesView` reads all workshop balances with `PageCollector` and the Shopify counts for their variants with `ShopifyStockLookup`.

## Data Models

No new stored data.

## Error Handling

Variant or product name read failure keeps today's banner with Try again; rows fall back to the SKU. Shopify read failure shows `ShopifyStockText.ReadFailedExplanation` once and "Unknown" in the column, with no difference badges. Balance read failure keeps today's banner.

## Testing Strategy

- xUnit examples for every helper, including zero, negative corrections, unknown Shopify counts and archived variants.
- bUnit tests with fakes for `IInventoryApiClient`, `ICatalogApiClient` and `IFulfillmentApiClient`, following the existing `StockComponentTests` and `VariantListComponentTests`.
- Throwaway Playwright test (not committed) for before and after screenshots.
