# Requirements Document

## Introduction

Several data-heavy pages in the Penguin Plank browser client show their most important values as plain text, with the same weight as everything around them. This change uses color and emphasis to bring those values forward on four pages: event reconciliation, event packing, expenses and the event list and details. It follows the audit "UI color and emphasis audit" (high-value items 1 to 4).

It changes the browser client only. No API, contract or data change. It keeps the existing look (Bootswatch Flatly, Bootstrap classes), adds no new palette or icon library, and never relies on color alone.

Verified in code on `main` (`e993baa`):

- Event status values are `Planned`, `Applied`, `Accepted`, `InProgress`, `Closed` and `Canceled` (`Domain/Markets/EventStatus.cs`, `EventStatusTransitionPolicy.cs`).
- A reconciliation line has `Variance` (null when not counted), `RequiresCount`, `IsResolved`, and `ReconciliationView.NeedsResolution` and `DescribeState` already exist (`Web/Markets/ReconciliationView.cs`).
- A packing item has `Kind` (`Product`, `Consumable` or `Equipment`), `PlannedQuantity`, `ActualQuantity` and `IsChecked`, and `PackingQuantities.RemainingToPack` exists.
- An expense with a null `DeductiblePercent` shows "Needs review"; the summary has `UnreviewedCount`.

## Glossary

- **Web_Client**: the Blazor WebAssembly browser client.
- **Tone**: one of Neutral, Info, Success, Warning or Danger, each shown with the matching Flatly theme class.
- **Status_Badge**: a small pill that shows a status in text and in its Tone.
- **Reconciliation_Page**: the event ending count and close page (`EventReconciliation.razor`).
- **Reconciliation_Line**: one variant card on the Reconciliation_Page.
- **Packing_Page**: the event packing checklist (`EventPacking.razor` and `PackingSection.razor`).
- **Packing_Item**: one item card on the Packing_Page.
- **Expenses_Page**: the Owner expenses page (`ExpenseEditor.razor`).
- **Event_List**: the events list page (`EventList.razor`).
- **Event_Details**: the event details page (`EventDetails.razor`).
- **Upcoming_Badge**: a badge that says how soon an event starts.

## Requirements

### Requirement 1: Shared color vocabulary

**User Story:** As a user, I want each color to mean one thing everywhere, so that I can read a page at a glance.

#### Acceptance Criteria

1. THE Web_Client SHALL use the Danger Tone for loss or blocking states, Warning for states that need a person's attention, Success for done or healthy states, Info for in-progress states and Neutral for archived, final or informational states.
2. THE Web_Client SHALL show every Status_Badge with its status text, so that color is never the only signal.
3. THE Web_Client SHALL use only the Bootswatch Flatly theme classes for these Tones and SHALL NOT add a new color palette.
4. THE Web_Client SHALL decide each Tone in a pure function that can be tested without rendering a page.
5. THE Web_Client SHALL give every badge a text-to-background contrast ratio of at least 4.5 to 1: Success, Info and Warning badges use dark text on the theme color, and Danger badges use a darker red with white text. This applies to all badges in the app, not only the new ones.

### Requirement 2: Reconciliation emphasis

**User Story:** As a person closing an event, I want missing and surplus stock to stand out, so that I can see what blocks closing without reading every card.

#### Acceptance Criteria

1. THE Reconciliation_Page SHALL show the variance of each Reconciliation_Line as a Status_Badge: Danger for a negative variance (missing), Warning for a positive variance (surplus), Success "Matches" for zero, and Warning "Not counted" when the line has no count.
2. WHERE a non-zero variance is resolved, THE Reconciliation_Page SHALL show its variance badge in the Neutral Tone with the text "resolved".
3. THE Reconciliation_Line SHALL show Expected, Counted and Variance in a larger, bolder row than the stock flow lines (opening, receipts, sales and so on), and SHALL show the flow lines in muted text.
4. THE Reconciliation_Page SHALL show a summary above the cards with the number of lines not counted, the number of variances to resolve, the number resolved and the number that match, each as a Status_Badge in its Tone.
5. THE Reconciliation_Page SHALL keep the existing state text, the red card border for lines that need resolution, the close guidance and every existing control.

### Requirement 3: Packing emphasis

**User Story:** As a person packing for an event, I want to see what is still left to pack, so that nothing is forgotten.

#### Acceptance Criteria

1. WHERE a Packing_Item is a Product or Consumable, THE Packing_Page SHALL show a Status_Badge: Warning "N left to pack" when the remaining quantity is above zero, and Success "Fully packed" when it is zero.
2. THE Packing_Page SHALL show a checked-off Packing_Item with a Success "Checked off" badge and an unchecked one with muted "Not checked off" text.
3. THE Packing_Page SHALL show, at the top of each packing section, a progress bar and the text "N of M checked off", with an accessible label that states the same.
4. WHEN every Packing_Item in a section is checked off, THE Packing_Page SHALL show that section's progress in the Success Tone.
5. THE Packing_Page SHALL keep every existing control, the checklist-only wording and the existing packing behavior.
6. WHERE a line on the packing list page (`EventPacking.razor`) has a shortage, missing equipment or an unfinished product, THE Packing_Page SHALL show each problem as a Status_Badge (Danger for a shortage or missing equipment, Warning for an unfinished product) in addition to the existing problem text.
7. THE Packing_Page SHALL apply criteria 1 to 4 to both the dedicated packing list page (`EventPacking.razor`) and the packing block on Event_Details (`PackingSection.razor`).

### Requirement 4: Expenses emphasis

**User Story:** As the Owner, I want expenses that need review to stand out, so that I finish the review before tax time.

#### Acceptance Criteria

1. THE Expenses_Page SHALL show "Needs review" as a Warning Status_Badge and SHALL give that expense row a subtle warning background.
2. WHERE a summary row has an unreviewed count above zero, THE Expenses_Page SHALL show that count as a Warning Status_Badge; a zero count stays plain text.
3. THE Expenses_Page SHALL right-align the money and count columns in the summary and expense tables, with digits of equal width so totals line up.
4. THE Expenses_Page SHALL keep its existing columns, actions and behavior.

### Requirement 5: Event status and upcoming events

**User Story:** As the Owner or Staff, I want event status and timing to stand out, so that I can spot the next market and events that need an answer.

#### Acceptance Criteria

1. THE Event_List and Event_Details SHALL show the event status as a Status_Badge: Planned Neutral, Applied Warning, Accepted Success, InProgress Info, Closed Neutral and Canceled Neutral with the word "Canceled".
2. THE Event_List and Event_Details SHALL show the status in words, splitting "InProgress" into "In progress".
3. WHERE an event is not Closed or Canceled and starts within the next 7 days, THE Event_List SHALL show an Upcoming_Badge reading "Today", "Tomorrow" or "In N days", in the Info Tone.
4. THE Web_Client SHALL count the days between today and the event's start date in the event's own timezone.
5. THE Web_Client SHALL read the current time through `TimeProvider` so the Upcoming_Badge can be tested with a fixed time.
6. THE Event_List SHALL keep its status filter, columns and links.

### Requirement 6: Verification

**User Story:** As the Owner, I want automated checks for the new emphasis, so that later changes do not remove it.

#### Acceptance Criteria

1. THE Web_Client SHALL have unit tests for each Tone function: event status, variance state, packing state, the reconciliation summary counts and the upcoming-day text, including boundary cases.
2. THE Web_Client SHALL have component tests showing the badges, text and classes on the four pages, including that Staff markup never contains the word "cost".
3. THE change SHALL keep the format check, the warnings-as-errors build and all existing unit and browser tests passing.
4. THE change SHALL include a before and after screenshot of each of the four pages for review.
