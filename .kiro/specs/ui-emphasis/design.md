# Design Document

## Overview

A small shared vocabulary (a `Tone` enum, pure tone functions and one `StatusBadge` component) applied to four pages. The tone decisions are pure functions in `PenguinPlank.Web.Emphasis`, so they are unit tested; pages only render them. No API or data change.

## Architecture

```mermaid
flowchart LR
    T[Tone enum + ToneClasses] --> B[StatusBadge.razor]
    ET[EventStatusTone] --> B
    RT[ReconciliationTone + ReconciliationSummary] --> B
    PT[PackingTone + PackingProgress] --> B
    UD[UpcomingEventText] --> B
    B --> R[EventReconciliation]
    B --> P[PackingSection]
    B --> X[ExpenseEditor]
    B --> L[EventList / EventDetails]
```

## Components and Interfaces

All pure types live in `src/PenguinPlank.Web/Emphasis`.

| Type | Signature | Notes |
|---|---|---|
| `Tone` | `enum { Neutral, Info, Success, Warning, Danger }` | |
| `ToneClasses` | `static string Badge(Tone tone)` | Danger `text-bg-danger`, Warning `text-bg-warning`, Success `text-bg-success`, Info `text-bg-info`, Neutral `text-bg-light border`. |
| `StatusBadgeModel` | `record (string Text, Tone Tone)` | |
| `EventStatusTone` | `static StatusBadgeModel For(string? status)` | Mapping per Requirement 5.1; unknown or null gives Neutral with the raw text (or "Unknown"). "InProgress" displays as "In progress". |
| `ReconciliationTone` | `static StatusBadgeModel ForVariance(int? variance, bool isResolved)` | null: Warning "Not counted"; 0: Success "Matches"; resolved non-zero: Neutral "−3 resolved" / "+2 resolved"; negative: Danger "Missing 3"; positive: Warning "Surplus 2". |
| `ReconciliationSummary` | `static ReconciliationCounts Count(IEnumerable<EventReconciliationLineResponse> lines)` | `NotCounted` (`RequiresCount` or null variance), `ToResolve` (`ReconciliationView.NeedsResolution`), `Resolved`, `Matches`. Each line is counted in exactly one bucket. |
| `PackingTone` | `static StatusBadgeModel? ForQuantity(EventPackingItemResponse item)` | null for Equipment; otherwise "N left to pack" Warning or "Fully packed" Success using `PackingQuantities.RemainingToPack`. |
| `PackingProgress` | `static PackingProgressModel For(IEnumerable<EventPackingItemResponse> items)` | `Checked`, `Total`, `Percent` (0 when Total is 0), `Tone` (Success when Checked == Total and Total > 0, otherwise Info), `Text` "N of M checked off". |
| `UpcomingEventText` | `static string? For(DateTimeOffset start, string timezone, string? status, DateTimeOffset now)` | null for Closed or Canceled, past events, or more than 7 days away; "Today", "Tomorrow", "In N days". Days are counted between local dates in the event timezone (`TimeZoneInfo.FindSystemTimeZoneById`, fall back to UTC when unknown). |

`StatusBadge.razor` takes `Text` and `Tone` (or a `StatusBadgeModel`) and renders `<span class="badge {class}">Text</span>`, with an optional `Id` and `Label` (aria-label).

### Page changes

- **EventReconciliation**: summary strip of four badges above the cards. In each card, the Expected, Counted and Variance rows become a highlighted block (`fs-5 fw-semibold`) and the variance becomes a `StatusBadge`; the flow rows get `text-body-secondary small`. Keep the `reconciliation-variance` element (now wrapping the badge) and the state text.
- **PackingSection**: progress at the top of each section (Bootstrap `.progress` with `role="progressbar"`, `aria-valuenow/min/max`, `aria-label` "N of M checked off"), and per card the quantity badge and checklist badge.
- **ExpenseEditor**: `StatusBadge` for "Needs review", `table-warning` on those rows, warning badge for unreviewed counts above zero, `text-end` plus a `.tabular-nums` class (`font-variant-numeric: tabular-nums`) on money and count cells.
- **EventList / EventDetails**: `StatusBadge` from `EventStatusTone`; Event_List adds the Upcoming_Badge next to the event name, using an injected `TimeProvider`.

## Data Models

No new data. All inputs are existing contract types.

## Error Handling

Unknown status values and unknown timezones fall back to Neutral badges and UTC so a page never fails to render.

## Testing Strategy

- xUnit example tests for every pure type, including boundaries: variance −1, 0, +1, null, resolved; remaining 0 and above; 0 items; days 0, 1, 7, 8, past, and a timezone where the UTC date differs from the local date.
- bUnit tests on each page for the badges, classes and summary text, and that existing text and controls remain. Fakes follow the existing page tests.
- A throwaway Playwright test for before and after screenshots (not committed).

## Correctness Properties

### Property 1: Reconciliation buckets

*For any* set of reconciliation lines, `ReconciliationSummary.Count` places each line in exactly one bucket, and the four counts add up to the number of lines.

**Validates: Requirements 2.4**

### Property 2: Packing progress bounds

*For any* set of packing items, `PackingProgress.For` has `0 <= Checked <= Total`, `Percent` between 0 and 100, and the Success Tone exactly when every item is checked off and there is at least one item.

**Validates: Requirements 3.3, 3.4**
