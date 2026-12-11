# Design Document

## Overview

Browser-only layout and state change to the Recipes page. One new pure function (`RecipeShares.ForPart`) feeds the part share; everything else is markup and scoped CSS in `LumberCosting.razor` and `RecipePartEditor.razor`. Styles go in their `.razor.css` files (create them if missing) rather than `app.css`, except reuse of the existing Dashboard tile classes (`.dash-stat`, `.dash-stat-label`, `.dash-stat-value`).

## Architecture

```mermaid
flowchart LR
    RC[RecipeChecks.Totals] --> LC[LumberCosting.razor: result tiles, Add to order gate]
    PB[PartEdit.BoardFeet] --> RS[RecipeShares.ForPart]
    RC --> RS
    RS --> PE[RecipePartEditor.razor: header badge and share]
```

## Components and Interfaces

| Item | Detail |
|---|---|
| `RecipeShares.ForPart(decimal? partBoardFeet, decimal? totalBoardFeet)` | In `Web/Costing`. Returns `int?`: null when either is null or the total is zero or below; otherwise `partBoardFeet / totalBoardFeet * 100` rounded half away from zero to a whole number, clamped to 0..100. |
| `RecipePartEditor` new parameter `TotalBoardFeet` (`decimal?`) | Passed from `LumberCosting` (`totals.BoardFeet`), used for the share. |
| Result tiles | Replace the `dl#recipe-totals` content with a `div#recipe-totals` holding two `div.card.card-body.dash-stat` tiles in a `row g-2` (`col-12 col-sm-6 col-lg-4`): label in `.dash-stat-label`, value in `.dash-stat-value` with the existing ids `recipe-board-feet` and `recipe-cost`, and the incomplete badge in the cost tile. Keep `recipe-totals-note` below. |
| Add to order gate | `disabled="@(_busy || IsDirty)"`; when `IsDirty`, render `<span id="recipe-add-to-order-reason" class="small text-warning-emphasis">Save your changes first. Orders use the saved recipe.</span>` next to the button and set `aria-describedby` to it. Remove the bottom note paragraph. |
| Editor width | `section.recipe-editor { max-width: 72rem; }` in scoped CSS. |
| Number inputs | Add a `recipe-number` class to the number inputs and give it `max-width: 9rem` from 768 px up. |
| Part header | Drop `ms-md-auto` from `part-{n}-summary`; render the board feet as `<span id="part-{n}-board-feet" class="badge text-bg-light border">0.934 bf</span>` and, when the share is known, `· 57%` inside the same badge. Keep `flex-wrap` so the summary wraps on narrow screens. |

## Data Models

No new data.

## Error Handling

Unknown board feet keep today's text ("Enter every part's size..." in the tiles, the existing placeholder in the part badge) and show no share.

## Testing Strategy

- xUnit examples for `RecipeShares.ForPart`: null part, null total, zero total, 0.934 of 1.633 = 57, half rounding, part equal to total = 100.
- bUnit tests extending `LumberCostingRecipeScreenTests` and `LumberCostingComponentTests` patterns: tiles with ids and values, incomplete badge in the cost tile, Add to order enabled when saved, disabled with the reason after an edit, enabled again after save, no bottom note, part header badge text with share and without share.
- Throwaway Playwright test (not committed) for before and after screenshots at 1920, 1280 and 600 px.
