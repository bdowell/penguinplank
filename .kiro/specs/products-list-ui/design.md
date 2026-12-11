# Design Document

## Overview

Browser-only change. Pure helpers in `PenguinPlank.Web.Catalog` decide the text, badges and grouping; `ProductList.razor` renders them. The page reads products as today (paged, server filters), and additionally reads all variants and the wood species lookup once per page load. Grouping reads every matching product (all pages) so groups are complete.

## Architecture

```mermaid
flowchart LR
    PL[ProductList.razor] -->|paged, Search/Category/IncludeArchived| LP[ListProductsAsync]
    PL -->|once per load, all pages| LV[ListVariantsAsync via PageCollector]
    PL -->|once per load| WS[ListWoodSpeciesAsync]
    PL -->|once per load, all pages| CAT[ListProductsAsync for category options]
    LV --> PD[ProductDetails.Build]
    WS --> PD
    PD --> VS[VariantSummaryText]
    PD --> WB[WoodBadgeBuilder]
    PL --> ST[ProductStatusTone]
    PL --> GR[ProductGrouping]
```

## Components and Interfaces

| Type | Signature | Notes |
|---|---|---|
| `ProductStatusTone` | `static IReadOnlyList<StatusBadgeModel> For(ProductResponse product)` | `Draft` Neutral, `PublicApproved` Success "Published", unknown state Neutral with its raw text; plus Neutral "Archived" when `!IsActive`. |
| `VariantSummaryText` | `static string For(IReadOnlyList<VariantResponse> variants)` | Caller passes the counted variants. "No variants"; "1 variant"/"N variants"; " · " then price text: "No price" when none priced, "$45" when one price, "$45–$85" for a range; per currency joined by ", " when currencies differ. Money uses the invariant culture with the currency symbol for USD and the ISO code otherwise (for example "45.00 CAD"); whole amounts show without decimals. |
| `ProductDetails` | `static IReadOnlyDictionary<Guid, ProductDetail> Build(IReadOnlyList<VariantResponse> variants, IReadOnlyDictionary<Guid, WoodSpeciesName> species, bool includeArchived)` | `ProductDetail(string VariantSummary, WoodBadgeSet Wood)`. Counted variants are active ones, or all when `includeArchived`. Wood is the union of each counted variant's `WoodBadgeBuilder.Build(composition, species, variantName)` badges, deduplicated by name ignoring case, ordered by how many variants use the wood (most first) then name, capped by the existing three-plus-overflow rule. |
| `ProductGrouping` | `static IReadOnlyList<ProductGroup> Group(IEnumerable<ProductResponse> products)` | `ProductGroup(string Key, string Name, IReadOnlyList<ProductResponse> Products)`; category trimmed, case-insensitive; sorted by name, "Uncategorized" last; products keep input order. |
| `ProductCategoryOptions` | `static IReadOnlyList<string> From(IEnumerable<ProductResponse> products)` | Distinct trimmed categories sorted ordinal-ignore-case, plus "Uncategorized" last when any product has none. |

Search delay: a `TimeProvider.CreateTimer` restarted on each input (300 ms constant `SearchDelay`), firing `SearchAsync` on the UI thread; Enter submits the form and searches at once, cancelling the pending timer.

Category filter: a named category maps to `ProductListQuery.Category`. "Uncategorized" cannot be expressed as a server filter, so the page loads all matching products and filters to blank categories on the client, with the pager hidden (the same path as grouping). Category options come from one all-pages product read per load (and again when Include archived changes).

Grouping: when the switch is on (or "Uncategorized" is chosen), the page reads all pages for the current filters with `PageCollector`, groups with `ProductGrouping`, and hides `CatalogPager`. Collapse state is a set of group keys kept across reloads.

Layout: `CatalogPage` changes `container-xl px-2` to `px-2` (no centering), keeping the section and heading.

Row markup: `<th scope="row" id="product-{id}"><a class="product-link" href="catalog/products/{id}">Name</a></th>` with scoped CSS giving the link `display: inline-flex; min-height: 44px; align-items: center`. Columns: Name (with wood pills under it), Category, Variants, Status.

## Data Models

No new data. New read models: `ProductDetail`, `ProductGroup`.

## Error Handling

Variant read failure: products still render; Variants column empty; a warning `CatalogBanner` "Variant details are unavailable right now." with Try again that re-reads variants only. Species lookup failure: wood pills use the fixed fallback words. Category options read failure: the filter shows only "All categories".

## Testing Strategy

- xUnit examples for every helper (empty, single, range, mixed currency, unpriced, archived counting; status combinations; wood union and ordering; grouping and options with blank and mixed-case categories).
- bUnit with `FakeTimeProvider` for the search delay; fakes for `ICatalogApiClient` following the existing catalog component tests.
- Throwaway Playwright test (not committed) for before and after screenshots.
