# Design Document

## Overview

Same approach as the Products page: pure helpers in `PenguinPlank.Web.Catalog`, page markup in `VariantList.razor`, scoped CSS, and the live-search and grouping mechanics copied from `ProductList.razor` (the debounce timer, the client all-pages path with `PageCollector`, collapse state kept by key). One server change in `EfCatalogReader`.

## Components and Interfaces

| Item | Detail |
|---|---|
| `VariantStockText` | `static VariantStockView For(FulfillmentStockItemResponse? item, bool stockRead)` returning `(string Count, string? Note, bool Muted)`: a positive known count gives the number; zero gives "0" with note "Out of stock" and muted; unknown keeps `ShopifyStockText.Count` and `ShopifyStockText.Explanation`. |
| `VariantGrouping` | `static IReadOnlyList<VariantGroup> Group(IEnumerable<VariantResponse> variants, IReadOnlyDictionary<Guid, string> productNames)`; `VariantGroup(Guid ProductId, string Name, IReadOnlyList<VariantResponse> Variants)`; sorted by product name ordinal-ignore-case, unknown product names shown as "Unknown product" last; variants keep input order. |
| `VariantNameText` | `static string For(VariantResponse v)`: trimmed name, or "Default" when blank (the caller mutes "Default"). |
| `VariantListText` | Summary "Showing N of M variants" and header "{Product} · {n} variants" ("1 variant"). |
| `RecipeCell.razor` (replaces `RecipeLink.razor`; search for other uses first) | Owner only, active variants only, after the lookup succeeded: `StatusBadge` "Recipe" (Success) inside a link to `workshop/recipes?variantId={id}`, or a muted `a.recipe-add` "Add recipe". Accessible names "Edit recipe for variant {SKU}" and "Add recipe for variant {SKU}". |
| `EfCatalogReader` variant search | Add `|| variant.Barcode == term` to the existing filter. |
| Page data | Once per load: all products (names) and the species lookup. Per load of rows: Shopify counts (`ShopifyStockLookup`) and recipe presence (`VariantRecipeLookup`) for the shown variants; when grouped, for every matching variant (both helpers already batch). |

Row columns: SKU (link, Archived badge), Product and variant (product name, variant name, wood pills), In Shopify (right-aligned, tabular), Retail price (right-aligned, tabular), Recipe (Owner only).

## Data Models

No new stored data.

## Error Handling

Product names read failure: rows show the variant name only, plus a warning `CatalogBanner` "Product names are unavailable right now." with Try again. Shopify count failure keeps today's `ShopifyStockText.ReadFailedExplanation` line. Recipe lookup failure leaves the Recipe_Cell empty, as today.

## Testing Strategy

- xUnit examples for `VariantStockText`, `VariantGrouping`, `VariantNameText`, `VariantListText`.
- Integration test in `tests/IntegrationTests/Persistence/VariantSearchIntegrationTests.cs` (real SQL Server): exact barcode match; partial barcode does not match; SKU, name and product name still match.
- bUnit tests with `FakeTimeProvider` and a counting fake `ICatalogApiClient`, `ICostingApiClient` and `IFulfillmentApiClient`, following `ProductListComponentTests`.
- Throwaway Playwright test (not committed) for before and after screenshots.
