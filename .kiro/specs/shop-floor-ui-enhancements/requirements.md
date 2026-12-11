# Requirements Document

## Introduction

This feature makes the Penguin Plank browser client faster to scan and easier to use from the shop floor. It changes three screens and the application shell: the Workshop production queue, the Workflows list, the Dashboard, and the sidebar and user area. It keeps the current look (Bootswatch Flatly, the dark sidebar, Bootstrap utility classes, scoped CSS) and adds no icon library.

What was inspected in the code before writing this document (branch `feature/workflow-cnc-attachments`, which has the same Web code as `main` apart from attachment changes):

- The production queue is `Pages/Operations/WorkshopBoard.razor`. Each row shows the stage as plain text ("stage X of Y", built by `ProductionQueueBuilder`, which already provides `StageNumber` and `StageCount`). Filters, search, grouping, the New batch panel and the details panel exist and must keep working.
- The Workflows tab is `Pages/Operations/WorkflowList.razor`. It joins stage names with commas and shows an Optional count. A stage has `Name`, `SequenceOrder`, `IsOptional` and `ExpectedWaitHours` (a stage with a wait is a timed stage). There is no stage category field.
- Advancing a line is `IProductionApiClient.TransitionLineAsync` and is called from `ProductionLineActions.razor` with a version token and an idempotency key. There is no bulk advance endpoint.
- Production rows carry no wood field. A variant records its wood in `WoodComposition` (species ids and proportions). Species names come from the Owner-only costing endpoint `/api/v1/costing/wood-types`, which also carries prices. The Owner decided that wood badges use the variant wood composition, with a new species-name lookup that Staff can read. Because no variant in the dev data has a recorded composition and the web app has no screen to record one, the Owner then chose a fallback: when no composition is recorded, the badge is derived from the species word in the variant name (criteria 2.15 to 2.19).
- The Dashboard page is `Pages/Home.razor`, routed at `/` (the request called it `/dashboard`). Its "Workshop next actions" items are static text. The dashboard API endpoint is rate limited (30 requests a minute per user) and is read once per load.
- The shell is `Layout/MainLayout.razor`. The sidebar is already full height, and a separate top bar in the main area holds the signed-in email and Sign out.
- There is no icon library. Existing icons are inline data-URI SVGs in `NavMenu.razor.css`.

Assumptions to confirm during review:

- A1. The Board view groups lines by the current stage name, because no stage category exists in the data. Adding a category field is out of scope.
- A2. The user area (email, role, Sign out) moves to the bottom of the dark sidebar on screens 641 px and wider. On narrower screens the shell stays as it is today.
- A3. Bulk advance runs as repeated single-line advances from the browser, one at a time. It does not add a server bulk endpoint.
- A4. A touch target means at least 44 by 44 CSS pixels.
- A5. Bulk advance and the quick-advance buttons skip lines that are waiting, blocked, or at their last stage. The Owner wait override and batch completion stay in the details panel.

## Glossary

- **Penguin_Plank_Web**: The Blazor WebAssembly browser client.
- **Penguin_Plank_Api**: The ASP.NET Core API that the browser client calls.
- **Workshop_Page**: The production tab at `/workshop`.
- **Production_Queue**: The list of open production lines on the Workshop_Page, shown as a table or a board.
- **Queue_Row**: One open production line in the Production_Queue.
- **Table_View**: The existing table form of the Production_Queue.
- **Board_View**: The column form of the Production_Queue, with one column per current stage.
- **View_Switcher**: The `Table | Board` control on the Workshop_Page.
- **Line_Card**: One Queue_Row shown as a card in the Board_View.
- **Stage_Progress_Indicator**: A segmented bar plus text showing which stage a line is at out of the stages in its batch.
- **Wood_Badge**: A small pill showing a wood species name, tinted by species.
- **Wood_Species_Lookup**: A read-only Penguin_Plank_Api endpoint that returns wood species ids and names only, for Staff and Owner.
- **Advanceable_Line**: A Queue_Row that is ready (no wait running), is not blocked, and has a next stage.
- **Advance_Operation**: The existing single-line stage advance (`TransitionLineAsync`), with its version token and idempotency key.
- **Bulk_Action_Bar**: The bar on the Workshop_Page that appears while one or more Queue_Rows are selected.
- **Workflows_Page**: The workflows tab at `/workshop/workflows`.
- **Stage_Stepper**: The row of stage pills joined by arrows that replaces the comma-separated stage list.
- **Optional_Stage**: A workflow stage with `IsOptional` set.
- **Timed_Stage**: A workflow stage with an `ExpectedWaitHours` value greater than zero.
- **Dashboard_Page**: The home page at route `/`.
- **Next_Actions_Card**: The "Workshop next actions" card on the Dashboard_Page.
- **App_Shell**: The layout around every signed-in page: the dark sidebar, the main content area and the user area.
- **User_Area**: The signed-in email, role and Sign out control.
- **Touch_Target**: The clickable area of a control, measured in CSS pixels.
- **Owner**: A signed-in user with the Owner role.
- **Staff**: A signed-in user with the Staff role. Staff never see cost data.

## Requirements

### Requirement 1: Visual stage progress

**User Story:** As a shop worker, I want to see how far along each line is at a glance, so that I can find work by progress without reading text.

#### Acceptance Criteria

1. THE Production_Queue SHALL show a Stage_Progress_Indicator for each Queue_Row in the Table_View and each Line_Card in the Board_View.
2. THE Stage_Progress_Indicator SHALL draw one segment for each stage in the line's batch and fill the segments from the first stage up to and including the current stage.
3. THE Stage_Progress_Indicator SHALL show the text "stage X of Y" next to the segments, where X is the current stage number and Y is the number of stages in the line's batch.
4. THE Stage_Progress_Indicator SHALL give the segmented bar an accessible text equivalent of "stage X of Y".
5. IF a line's current stage is not in its batch's stage list, THEN THE Stage_Progress_Indicator SHALL show no filled segment and SHALL NOT show a stage number.
6. WHEN a batch has more than 10 stages, THE Stage_Progress_Indicator SHALL draw one continuous bar instead of segments.
7. THE Stage_Progress_Indicator SHALL use the stage count of the batch's own stage snapshot, including any skipped optional stages.

### Requirement 2: Wood species badges

**User Story:** As a shop worker, I want the wood species shown as a coloured badge, so that I can spot Cherry, Walnut and Maple work quickly.

#### Acceptance Criteria

1. THE Production_Queue SHALL show one Wood_Badge for each wood species recorded on the line's variant.
2. THE Wood_Badge SHALL always show the species name as text.
3. THE Wood_Badge SHALL use a warm reddish-brown tint for Cherry, a deep brown tint for Walnut, and a light amber or tan tint for Maple.
4. THE Wood_Badge SHALL use a neutral tint for any species that has no assigned tint.
5. THE Wood_Badge SHALL have a text-to-background contrast ratio of at least 4.5 to 1.
6. WHERE a variant records more than one species, THE Production_Queue SHALL order the Wood_Badges by proportion from largest to smallest.
7. WHERE a variant records more than three species, THE Production_Queue SHALL show the first three Wood_Badges and a "+N" indicator for the rest.
8. WHERE a variant records no wood, THE Production_Queue SHALL show no Wood_Badge and no placeholder.
9. THE Penguin_Plank_Api SHALL provide a Wood_Species_Lookup that returns each species id, name and archived flag.
10. THE Wood_Species_Lookup SHALL return no price, cost or supplier field.
11. THE Wood_Species_Lookup SHALL be readable by both Staff and Owner.
12. THE Wood_Species_Lookup SHALL include archived species, so that variants that still use them show their badge.
13. THE Workshop_Page SHALL read the Wood_Species_Lookup once per page load.
14. IF the Wood_Species_Lookup request fails, THEN THE Workshop_Page SHALL show the Production_Queue without Wood_Badges and SHALL show a notice that wood badges are unavailable.
15. WHERE a variant records no wood composition, THE Workshop_Page SHALL derive Wood_Badges from the species words that appear as whole words in the variant name, ignoring case.
16. THE Workshop_Page SHALL take the species words from the last word of each species name in the Wood_Species_Lookup (for example Cherry from \"Cherry (4/4)\"), and SHALL always also recognise Cherry, Walnut and Maple.
17. WHEN a variant records a wood composition that yields at least one Wood_Badge, THE Workshop_Page SHALL show only the badges from that composition and SHALL NOT add badges derived from the name.
18. THE Workshop_Page SHALL show a derived Wood_Badge with the species word in title case, in the same tint rules as a recorded one, ordered by position in the name and without repeats.
19. WHERE a variant has no recorded wood and its name contains no species word, THE Workshop_Page SHALL show no Wood_Badge.

### Requirement 3: Bulk stage advancement

**User Story:** As a shop worker, I want to select several lines and advance them together, so that I can update many batches from the shop floor in one step.

#### Acceptance Criteria

1. THE Table_View SHALL show a selection checkbox on each Queue_Row, with an accessible name that includes the product and variant.
2. THE Table_View SHALL show a header checkbox that selects every Queue_Row currently shown, and that clears the selection when every shown row is already selected.
3. WHEN one or more Queue_Rows are selected, THE Workshop_Page SHALL show a Bulk_Action_Bar that stays visible while the page scrolls.
4. THE Bulk_Action_Bar SHALL show the number of selected lines, the total units, the number of lines that will advance, and the number of lines that will be skipped.
5. THE Bulk_Action_Bar SHALL provide an "Advance selected" button that names the number of lines it will advance, and a "Clear selection" button.
6. THE Workshop_Page SHALL treat a selected line as skipped when it is not an Advanceable_Line.
7. WHEN a skipped line is selected, THE Bulk_Action_Bar SHALL give the reason for each kind of skip: waiting, blocked, or at the last stage.
8. WHEN the user chooses "Advance selected", THE Workshop_Page SHALL run the Advance_Operation once for each Advanceable_Line in the selection.
9. THE Workshop_Page SHALL send each bulk advance with its own idempotency key and the line's current version token.
10. THE Workshop_Page SHALL run the bulk advances one at a time, with no more than one advance request in flight.
11. WHILE a bulk advance is running, THE Bulk_Action_Bar SHALL show progress as "Advancing N of M" and SHALL disable its buttons.
12. IF the Advance_Operation fails for a line, THEN THE Workshop_Page SHALL continue with the remaining lines.
13. WHEN a bulk advance finishes with failures, THE Bulk_Action_Bar SHALL list each failed line with its reason and SHALL provide a "Try failed again" button.
14. WHEN the user chooses "Try failed again", THE Workshop_Page SHALL retry only the failed lines and SHALL reuse each line's original idempotency key.
15. IF the Penguin_Plank_Api reports that a line was changed by someone else, THEN THE Bulk_Action_Bar SHALL report that line as changed and SHALL NOT retry it with the old version token.
16. WHEN a bulk advance finishes, THE Workshop_Page SHALL reload the Production_Queue once, clear the selection of lines that advanced, and keep the failed lines selected.
17. WHEN a filter or search hides a selected Queue_Row, THE Workshop_Page SHALL remove that row from the selection.
18. WHEN the user switches to the Board_View, THE Workshop_Page SHALL clear the selection.
19. THE Workshop_Page SHALL leave wait overrides, stage corrections and batch completion to the details panel, and SHALL NOT perform them in a bulk advance.

### Requirement 4: Table and Board views

**User Story:** As a shop lead, I want to switch the production queue to a board of stages, so that I can see where work is piling up.

#### Acceptance Criteria

1. THE Workshop_Page SHALL show a View_Switcher with the options "Table" and "Board" next to the "Group by workflow and stage" toggle.
2. THE Workshop_Page SHALL open in the Table_View unless the page address asks for the Board_View.
3. WHEN the user chooses an option in the View_Switcher, THE Workshop_Page SHALL show that view and SHALL mark the chosen option as pressed.
4. WHEN the Board_View is shown, THE Workshop_Page SHALL record the view in the page address so that the address can be shared and reloaded.
5. WHILE the Board_View is shown, THE Workshop_Page SHALL hide the "Group by workflow and stage" toggle.
6. THE Board_View SHALL group the lines that pass the current filters into one column for each current stage name.
7. THE Board_View SHALL order the columns by the earliest stage sequence of that stage name across the workflows shown.
8. THE Board_View SHALL show a column only when it has at least one line.
9. THE Board_View SHALL show each column's stage name and total units in the column header.
10. THE Line_Card SHALL show the product name, variant name, Wood_Badges, quantity in units, target date, and a quick-advance button.
11. WHERE a line is overdue, THE Line_Card SHALL mark its target date as overdue in text and style.
12. WHERE a line is a rework line, THE Line_Card SHALL show the Rework badge that the Table_View shows.
13. WHEN a line is an Advanceable_Line, THE Line_Card SHALL show a quick-advance button named "Advance to" followed by the next stage name.
14. WHEN the user chooses the quick-advance button, THE Workshop_Page SHALL run the Advance_Operation for that line.
15. WHILE a line is waiting, THE Line_Card SHALL show the Waiting badge and the remaining time in place of the quick-advance button.
16. WHILE a line is blocked, THE Line_Card SHALL show the Blocked badge and a link to its details.
17. WHILE a line is at its last stage, THE Line_Card SHALL show a "Complete batch" button that opens the line's details.
18. WHEN the user chooses a Line_Card, THE Workshop_Page SHALL open the line's details panel.
19. WHILE the screen is narrower than 768 px, THE Board_View SHALL stack its columns vertically.
20. WHILE the screen is 768 px or wider, THE Board_View SHALL place its columns side by side and SHALL scroll sideways when they do not fit.

### Requirement 5: Workflow stage stepper

**User Story:** As an Owner or Staff member, I want to see each workflow's stages as a connected sequence, so that I can read the order and spot optional and timed steps.

#### Acceptance Criteria

1. THE Workflows_Page SHALL show each stage of a workflow as a pill, in sequence order, in place of the comma-separated list.
2. THE Stage_Stepper SHALL join consecutive stage pills with a "→" arrow.
3. THE Stage_Stepper SHALL hide the arrows from assistive technology.
4. THE Stage_Stepper SHALL be an ordered list with an accessible name that says it lists the stages in order.
5. THE Stage_Stepper SHALL draw an Optional_Stage pill with a dashed border and a muted "optional" label.
6. THE Stage_Stepper SHALL draw a Timed_Stage pill with a clock icon inside the pill.
7. THE Stage_Stepper SHALL give the clock icon an accessible name that includes the wait in hours.
8. WHERE a stage is both optional and timed, THE Stage_Stepper SHALL show both the dashed border and the clock icon.
9. THE Stage_Stepper SHALL wrap onto further lines when the stages do not fit, and SHALL keep each arrow on the same line as the pill before it.
10. THE Workflows_Page SHALL draw the clock icon as an inline graphic and SHALL NOT add an icon library.

### Requirement 6: Total stage count

**User Story:** As an Owner, I want to see how many stages each workflow has, so that I can compare workflows without counting pills.

#### Acceptance Criteria

1. THE Workflows_Page SHALL show a "Total stages" column next to the "Optional" column.
2. THE Workflows_Page SHALL show in that column the number of stages in each workflow, optional stages included.
3. THE Workflows_Page SHALL align the "Total stages" values to the right, as it does the "Optional" values.
4. WHILE the screen is narrower than 641 px, THE Workflows_Page SHALL show the "Total stages" value in the stacked row with its column label.

### Requirement 7: Actionable Dashboard next actions

**User Story:** As a shop worker, I want to advance a batch from the Dashboard, so that I do not have to open the Workshop to do a simple stage update.

#### Acceptance Criteria

1. WHEN a line in the Next_Actions_Card is an Advanceable_Line, THE Dashboard_Page SHALL show a secondary button named "Advance to" followed by the next stage name, in place of the static action text.
2. WHEN the user chooses that button, THE Dashboard_Page SHALL run the Advance_Operation for the line with the line's current version token and a new idempotency key.
3. WHILE the Advance_Operation is running, THE Dashboard_Page SHALL disable that button and SHALL show that it is working.
4. WHEN the Advance_Operation succeeds, THE Dashboard_Page SHALL show the line at its new stage without waiting for a full reload.
5. WHEN the Advance_Operation succeeds, THE Dashboard_Page SHALL reload the production figures and SHALL NOT read the dashboard summary endpoint again.
6. WHEN the Advance_Operation succeeds, THE Dashboard_Page SHALL show a status message that names the product and the new stage.
7. IF the Advance_Operation fails, THEN THE Dashboard_Page SHALL show the reason next to the line and SHALL offer "Try again" that reuses the same idempotency key.
8. IF the Penguin_Plank_Api reports that the line was changed by someone else, THEN THE Dashboard_Page SHALL show that message and SHALL offer a refresh instead of a retry.
9. WHILE a line is waiting, THE Next_Actions_Card SHALL show the Waiting badge and the remaining time and SHALL NOT show an advance button.
10. WHILE a line is blocked, THE Next_Actions_Card SHALL show the Blocked badge and SHALL NOT show an advance button.
11. WHILE a line is at its last stage, THE Next_Actions_Card SHALL show a "Complete batch" link to the line in the Workshop.
12. THE Dashboard_Page SHALL use the same Advance_Operation behaviour as the Workshop_Page, so that both enforce the same stage and wait rules.

### Requirement 8: Balanced Dashboard layout

**User Story:** As a user on a laptop or tablet, I want the Dashboard cards laid out evenly, so that there is no large empty area beside them.

#### Acceptance Criteria

1. WHILE the screen is 1200 px or wider, THE Dashboard_Page SHALL place "Upcoming deadlines", "Workshop next actions" and "Next market" in three columns of equal width below the summary cards.
2. WHILE the screen is between 768 px and 1199 px wide, THE Dashboard_Page SHALL place "Upcoming deadlines" and "Workshop next actions" side by side with equal width, and "Next market" across the full width below them.
3. WHILE the screen is narrower than 768 px, THE Dashboard_Page SHALL stack the three cards in one column.
4. THE Dashboard_Page SHALL start the first card at the left edge of the content area, with no empty column to its left.
5. WHILE cards share a row, THE Dashboard_Page SHALL give them the same height.
6. THE Dashboard_Page SHALL keep the existing four summary cards above the three cards, unchanged in content and links.

### Requirement 9: App shell and user area

**User Story:** As a user, I want the sidebar to run cleanly from the top-left corner and my account controls to sit inside it, so that the layout looks tidy and the content area is clear.

#### Acceptance Criteria

1. WHILE the screen is 641 px or wider, THE App_Shell SHALL draw the dark sidebar from the top edge to the bottom edge of the viewport at the left edge.
2. WHILE the screen is 641 px or wider, THE App_Shell SHALL show the "Penguin Plank" brand at the top of the sidebar on the sidebar's own background colour.
3. WHILE the screen is 641 px or wider, THE App_Shell SHALL show the User_Area at the bottom of the sidebar.
4. WHILE the screen is 641 px or wider, THE App_Shell SHALL NOT show a separate top bar across the main content area.
5. THE App_Shell SHALL keep the sidebar's navigation list scrollable independently of the User_Area, so that the User_Area stays visible when the list is long.
6. WHEN the user chooses Sign out, THE App_Shell SHALL sign the user out as it does today and SHALL disable the Sign out button while the request runs.
7. IF sign-out fails, THEN THE App_Shell SHALL show the existing sign-out error message in the main content area.
8. WHILE the screen is narrower than 641 px, THE App_Shell SHALL keep its current top bar, navigation toggle and User_Area placement.
9. THE App_Shell SHALL keep the "Skip to main content" link as the first focusable control and SHALL keep the sidebar and User_Area hidden when printing.

### Requirement 10: Touch targets and accessibility

**User Story:** As a user on a shop tablet or laptop, I want large, easy controls, so that I can use the screens quickly with gloves or one hand.

#### Acceptance Criteria

1. THE Penguin_Plank_Web SHALL give every control added or restyled by this feature a Touch_Target of at least 44 by 44 CSS pixels.
2. THE controls covered by criterion 1 SHALL include the row and header selection checkboxes, the View_Switcher options, the "Group by workflow and stage" toggle, the quick-advance and advance buttons, the Bulk_Action_Bar buttons and the Sign out button.
3. THE Penguin_Plank_Web SHALL keep the existing visible focus ring on every control added or restyled by this feature.
4. THE Penguin_Plank_Web SHALL NOT use colour as the only way to show progress, species, optional stages, timed stages, overdue dates or selection.
5. THE Penguin_Plank_Web SHALL operate every new control by keyboard.
6. THE Penguin_Plank_Web SHALL announce bulk and single advance results to assistive technology through a status region.

### Requirement 11: Preserved behaviour and design consistency

**User Story:** As the Owner, I want all current features to keep working, so that the new layout does not cost me anything I rely on.

#### Acceptance Criteria

1. THE Workshop_Page SHALL keep the quick filters, search, workflow, stage and order filters, "Clear filters", grouping, the New batch panel, the details panel, the row actions and the 15-second wait refresh working in both the Table_View and the Board_View.
2. THE Workshop_Page SHALL keep honouring the `show`, `order`, `line` and `batch` page address parameters.
3. THE Workshop_Page SHALL keep the existing element ids and accessible names of controls that this feature does not replace.
4. THE Penguin_Plank_Web SHALL define every new colour from the Bootswatch Flatly theme variables or from named variables in `app.css`, and SHALL NOT introduce a new colour palette.
5. THE Penguin_Plank_Web SHALL NOT show cost, price or margin data to Staff on any screen changed by this feature.
6. THE Penguin_Plank_Web SHALL keep the existing Owner-only and Staff-visible behaviour of the wait override, stage correction, split and batch completion actions.

### Requirement 12: Verification

**User Story:** As the Owner, I want automated checks for the new behaviour, so that later changes do not break the shop-floor screens.

#### Acceptance Criteria

1. THE Penguin_Plank_Web SHALL include unit tests for the stage progress calculation, the wood badge ordering, tint assignment and overflow, the board column grouping and ordering, and the bulk advance plan that separates advanceable lines from skipped ones.
2. THE Penguin_Plank_Web SHALL include component tests for the selection and Bulk_Action_Bar, the View_Switcher, the Line_Card states, the Stage_Stepper, the Total stages column, and the Next_Actions_Card advance button including its failure and changed-by-someone-else states.
3. THE Penguin_Plank_Api SHALL include tests that the Wood_Species_Lookup returns no cost fields, is readable by Staff and Owner, and rejects anonymous callers.
4. THE Penguin_Plank_Web SHALL include browser tests for a bulk advance, a Board_View quick advance and a Dashboard advance.
5. WHEN an existing test depends on markup that this feature replaces, THE change that replaces it SHALL update that test.
6. THE Penguin_Plank_Web SHALL keep the format check, the warnings-as-errors build and all existing tests passing.
