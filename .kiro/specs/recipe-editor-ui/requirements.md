# Requirements Document

## Introduction

The Recipes page (`/workshop/recipes`, Owner only; `Pages/Costing/LumberCosting.razor` with one `RecipePartEditor.razor` per part) works out the board feet and lumber cost of one product. Those two results are small text, the form stretches across very wide screens, the per-part summary sits far from the part name, and "Add saved recipe to order" stays enabled while changes are unsaved. This change fixes those four things. It changes the browser client only: no API, contract or data change.

Verified in code on `main` (`247ace8`):

- `RecipeChecks.Totals` returns `RecipeTotals(BoardFeet, Cost, UnpricedGroups, CostIsIncomplete)`, and `PartEdit.BoardFeet()` gives one part's board feet (`Web/Costing/RecipeChecks.cs`).
- The page tracks unsaved changes (`IsDirty`) and shows "Unsaved changes", "New recipe, not saved yet" or "Saved".
- "Add saved recipe to order" is shown when the recipe has been saved (`_eTag` set) and does not need a reload. It adds the variant to order planning, which uses the saved recipe. A note at the bottom of the page says "Save changes first", but the button stays enabled while changes are unsaved.

## Glossary

- **Recipe_Page**: the Recipes page and its editor.
- **Result_Tiles**: the two headline figures, board feet per product and estimated lumber cost per product.
- **Part_Header**: the clickable header of one part, which shows its name and summary.
- **Part_Share**: one part's board feet as a percentage of the recipe total.
- **Add_To_Order**: the "Add saved recipe to order" button.

## Requirements

### Requirement 1: Results as headline figures

**User Story:** As the Owner, I want the board feet and lumber cost to stand out, so that I can read the answer the page exists for at a glance.

#### Acceptance Criteria

1. THE Recipe_Page SHALL show board feet per product and estimated lumber cost per product as Result_Tiles near the top of the editor, each with a small label and a large value, styled like the Dashboard summary cards.
2. WHERE the cost is incomplete, THE Recipe_Page SHALL keep the existing "Incomplete: ..." warning badge inside the cost tile.
3. WHERE the totals cannot be worked out yet, THE Recipe_Page SHALL show the existing explanation text in the tile in place of a number.
4. THE Recipe_Page SHALL keep the element ids `recipe-totals`, `recipe-board-feet`, `recipe-cost`, `recipe-cost-incomplete` and `recipe-totals-note`, and the note "Estimates use finished volume plus the waste allowance."
5. WHERE a part's board feet and the recipe total are both known and the total is above zero, THE Recipe_Page SHALL show that part's Part_Share as a whole percentage, and SHALL show no share otherwise.

### Requirement 2: Add to order only from a saved recipe

**User Story:** As the Owner, I want to be stopped from adding a recipe to an order while my changes are unsaved, so that the order never uses a recipe I did not mean.

#### Acceptance Criteria

1. WHILE the recipe has unsaved changes, THE Recipe_Page SHALL disable Add_To_Order.
2. WHILE Add_To_Order is disabled for unsaved changes, THE Recipe_Page SHALL show the reason "Save your changes first. Orders use the saved recipe." next to the button and SHALL link it with `aria-describedby`.
3. WHEN the Owner saves the recipe, THE Recipe_Page SHALL enable Add_To_Order again and remove the reason.
4. THE Recipe_Page SHALL remove the separate note at the bottom of the page, because the reason now sits next to the button.
5. THE Recipe_Page SHALL keep the existing behavior of Add_To_Order when the recipe is saved, including the "Open Order Planning" link.

### Requirement 3: Readable form width

**User Story:** As the Owner on a wide screen, I want the form kept to a readable width, so that related fields stay close together.

#### Acceptance Criteria

1. THE Recipe_Page SHALL limit the recipe editor to a maximum width of 72rem and align it to the left of the content area.
2. THE Recipe_Page SHALL size number inputs (pieces, waste, length, width, thickness, strip count, strip width and price) to their content, with a maximum width of 9rem, instead of stretching to fill their column.
3. WHILE the screen is narrower than 768 px, THE Recipe_Page SHALL keep its current stacked layout.

### Requirement 4: Part summary next to the part name

**User Story:** As the Owner, I want each part's summary beside its name, so that I can match the numbers to the part without scanning across the screen.

#### Acceptance Criteria

1. THE Part_Header SHALL show the part summary (pieces, grain, dimensions) directly after the part name instead of at the far right.
2. THE Part_Header SHALL show the part's board feet as a neutral badge, followed by its Part_Share when one is shown, for example "0.934 bf · 57%".
3. THE Part_Header SHALL keep the ids `part-{n}-summary` and `part-{n}-board-feet`, the problem badge, the chevron and the expand and collapse behavior.
4. WHILE the screen is narrower than 768 px, THE Part_Header SHALL let the summary wrap under the name.

### Requirement 5: Verification

**User Story:** As the Owner, I want tests and screenshots for these changes, so that later work does not undo them.

#### Acceptance Criteria

1. THE change SHALL include unit tests for the Part_Share calculation, including unknown values, a zero total and rounding.
2. THE change SHALL include component tests for the Result_Tiles, the Add_To_Order states (saved, unsaved, saved again) and the Part_Header summary and share.
3. THE change SHALL keep the format check, the warnings-as-errors build and all existing unit and browser tests passing.
4. THE change SHALL include before and after screenshots of the Recipe_Page at 1920, 1280 and 600 px wide.
