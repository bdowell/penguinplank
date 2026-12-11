# Implementation Plan: UI Emphasis (high-value pages)

## Overview

Shared tone vocabulary first, then the four pages, then verification with before and after screenshots. Browser client only.

## Tasks

- [x] 1. Shared tone vocabulary
  - [x] 1.1 Add `Tone`, `ToneClasses`, `StatusBadgeModel` and the `StatusBadge` component
    - Pure types in `src/PenguinPlank.Web/Emphasis`; `StatusBadge.razor` next to the other small shared components in `Layout`. Add a `.tabular-nums` rule to `app.css`.
    - Add unit tests for `ToneClasses` and a bUnit test for `StatusBadge` (text, class, id, aria-label).
    - _Requirements: 1.1, 1.2, 1.3, 1.4_
  - [x] 1.2 Add `EventStatusTone`, `ReconciliationTone`, `ReconciliationSummary`, `PackingTone`, `PackingProgress` and `UpcomingEventText`
    - Implement per the design table, with example tests for every boundary listed in the design's testing strategy.
    - _Requirements: 2.1, 2.2, 2.4, 3.1, 3.3, 3.4, 5.1, 5.2, 5.3, 5.4, 6.1_
  - [ ]* 1.3 Write property test for reconciliation buckets
    - **Property 1: Reconciliation buckets**
    - **Validates: Requirements 2.4**
  - [ ]* 1.4 Write property test for packing progress bounds
    - **Property 2: Packing progress bounds**
    - **Validates: Requirements 3.3, 3.4**

- [x] 2. Capture before screenshots
  - With a throwaway Playwright test (not committed), save full-page screenshots of the reconciliation, packing, expenses and event list pages, with seeded data that shows each state, to `%TEMP%\emphasis-before-*.png`.
  - _Requirements: 6.4_

- [x] 3. Apply emphasis to the four pages
  - [x] 3.1 Reconciliation page
    - Summary strip, highlighted Expected/Counted/Variance block, variance `StatusBadge`, muted flow rows; keep state text, red border, close guidance and controls. Update tests that assert the old variance markup; add bUnit tests.
    - _Requirements: 2.1, 2.2, 2.3, 2.4, 2.5, 6.2_
  - [x] 3.2 Packing page
    - Section progress bar with text and accessible label, per-item quantity and checklist badges; keep controls and wording. Add bUnit tests.
    - _Requirements: 3.1, 3.2, 3.3, 3.4, 3.5, 6.2_
  - [x] 3.3 Expenses page
    - "Needs review" badge and row tint, unreviewed count badge, right-aligned tabular numbers. Add bUnit tests.
    - _Requirements: 4.1, 4.2, 4.3, 4.4, 6.2_
  - [x] 3.4 Event list and details
    - Status badges on both pages and the Upcoming_Badge on the list with an injected `TimeProvider`. Add bUnit tests with a fixed time.
    - _Requirements: 5.1, 5.2, 5.3, 5.4, 5.5, 5.6, 6.2_

- [x] 5. Packing list page emphasis
  - Apply the packing emphasis to `Pages/Markets/EventPacking.razor`, whose cards use `PackingListLineResponse`: add `PackingTone` and `PackingProgress` overloads for that type (tests included), a progress block per section, quantity and checklist badges per card (removing the duplicate Checklist row), and problem badges for shortage, missing equipment and unfinished product. Keep the existing problem text, controls and ids; update tests that assert the old Checklist row.
  - _Requirements: 3.1, 3.2, 3.3, 3.4, 3.5, 3.6, 3.7, 6.2_

- [x] 6. Badge contrast
  - In `app.css`, add named variables and rules so `.badge.text-bg-success`, `.badge.text-bg-info` and `.badge.text-bg-warning` use dark text (#212529) and `.badge.text-bg-danger` uses #b83226 with white text. Scope to `.badge` only, so buttons and alerts are unchanged. Add a unit test that reads `app.css` and the Flatly theme colors and asserts at least 4.5 to 1 for each badge tone.
  - _Requirements: 1.5_

- [x] 4. Final checkpoint
  - Format check, warnings-as-errors build, whole UnitTests project and the BrowserTests for Markets, Events, Expenses and the smoke suite; capture the after screenshots to `%TEMP%\emphasis-after-*.png` with the same throwaway test. Ask the user if questions arise.
  - _Requirements: 6.3, 6.4_

## Notes

- The Tone choices in the design (for example Applied as Warning, Accepted as Success) are a first proposal and easy to change in one place.
- The audit's medium and low items are out of scope for this spec.

## Task Dependency Graph

```json
{
  "waves": [
    { "id": 0, "tasks": ["1.1", "2"] },
    { "id": 1, "tasks": ["1.2"] },
    { "id": 2, "tasks": ["1.3", "1.4"] },
    { "id": 3, "tasks": ["3.1", "3.2", "3.3", "3.4"] },
    { "id": 4, "tasks": ["5", "6"] },
    { "id": 5, "tasks": ["4"] }
  ]
}
```
