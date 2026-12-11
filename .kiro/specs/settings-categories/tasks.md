# Implementation Plan: Settings by Category

## Overview

Browser-only change to `src/PenguinPlank.Web/Pages/Placeholders/SettingsEditor.razor`. No API, contract or data change. Styles go in a new scoped `SettingsEditor.razor.css` (not `app.css`) to avoid conflicts with open PR #46.

## Tasks

- [x] 1. Add the MB and byte conversion helper
  - Create a pure static `MediaSizeUnits` in `src/PenguinPlank.Web/Administration` (or the nearest existing Web folder for settings helpers) with `ToMegabytes(long bytes)` returning a display decimal (whole numbers without decimals, others rounded to two places) and `ToBytes(decimal megabytes)` rounding to the nearest byte, plus the rule that an unchanged display value keeps the loaded byte value.
  - Add example unit tests: 20971520 to 20, 209715200 to 200, a non-whole value, round trip, unchanged value keeps exact bytes, zero and negative rejected.
  - _Requirements: 2.1, 2.2, 2.3, 2.4, 2.5, 5.1_

- [x] 2. Regroup the Settings form
  - Rebuild `SettingsEditor.razor` as one form with one outer `fieldset` (kept so the stale-version disable still covers everything), containing three cards in a `row g-3` (`col-12 col-lg-6`): "Region and units", "Costing defaults", "Media uploads", each with a heading and an accessible group name. Keep every input id, the messages, the Save button and Reload settings.
  - Timezone becomes a `select` built with `TimezoneOptions.Build` exactly as the Event form does; the saved value stays selectable. Size fields use `MediaSizeUnits` with an "MB" suffix; recipe waste gets a "%" suffix. Inputs are sized to their content.
  - Add help text under each field linked with `aria-describedby`: recipe waste "Applies to new recipe parts."; every other field "Saved for later use and not applied yet." Replace the long introduction with one short sentence.
  - Update `tests/UnitTests/Web/SettingsEditorTests.cs` and add component tests for the groups and their order, the dropdown with a non-listed saved timezone, MB display and the bytes sent on save, the unchanged-value rule, the help texts and `aria-describedby`, validation messages, and the stale-version disable.
  - _Requirements: 1.1, 1.2, 1.3, 1.4, 1.5, 1.6, 2.1, 3.1, 3.2, 3.3, 3.4, 4.1, 4.2, 4.3, 4.4, 5.2_

- [x] 3. Checkpoint
  - Ensure `dotnet format PenguinPlank.sln --verify-no-changes`, `dotnet build PenguinPlank.sln -warnaserror` and the whole UnitTests project pass. Ask the user if questions arise.
  - _Requirements: 5.3_

- [-] 4. Polish headings, help text and rate formatting
  - Make the group headings visibly larger and bolder than the field labels (scoped CSS or Bootstrap classes).
  - Region and units and Media uploads: one "Saved for later use and not applied yet." note under the heading, referenced by every input in the group through `aria-describedby`, with no per-field copies. Costing defaults keeps per-field notes (the two rates "Saved for later use and not applied yet.", recipe waste "Applies to new recipe parts.").
  - Show the labor and overhead rates with 2 to 6 decimals (format "0.00####", invariant culture for the input value) and keep stored precision on save.
  - Update the component tests for the new help-text placement and add tests for the heading class and the rate display (0, 25.5, 12.123456) and that an unchanged rate saves the exact loaded value.
  - _Requirements: 1.2, 3.5, 4.1, 4.2, 4.3_

## Notes

- The labor and overhead rate units (per hour, percent) are not recorded anywhere in the code, so their labels stay as they are.

## Task Dependency Graph

```json
{
  "waves": [
    { "id": 0, "tasks": ["1"] },
    { "id": 1, "tasks": ["2"] },
    { "id": 2, "tasks": ["3"] },
    { "id": 3, "tasks": ["4"] }
  ]
}
```
