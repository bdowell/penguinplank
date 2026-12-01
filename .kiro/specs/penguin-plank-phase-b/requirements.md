# Requirements Document

## Introduction

This document defines the Phase B requirements for the Penguin Plank private business application: **Workshop, stock and market operations**. Penguin Plank is a small handmade hardwood home-goods business operated alongside full-time employment. Phase B is the first useful operational release. It builds on the implemented Phase A foundation (shared catalog, authentication and authorization, audit, ETag concurrency, idempotency, media storage, integration foundation, Blazor shell) and adds the stock ledger, production batches, market events with packing and allocations, sales with returns and reversals, event reconciliation, and the operational dashboard.

Phase B delivers requirements **R02** (Workshop production), **R03** (Market planning and packing), **R04** (Inventory and event reconciliation), and the Phase B portion of **R09** (Dashboard and search), plus plan items B1 through B6 of the master specification (`Steering/Penguin-Plank-Kiro-Spec.md`, Section 12). The stock ledger and atomic command services (B1) are delivered before any packing or sales user interface.

Phase B activates entities that Phase A modeled as designed-only (Location, InventoryMovement, InventoryMovementLine, InventoryBalance, InventoryAllocation, ProductionWorkflow, WorkflowStage, ProductionBatch, BatchLine, StageHistory, Event, PackingTemplate, PackingTemplateItem, EventPackingItem, Equipment, Sale, SaleLine, SaleReturn, ReturnLine, EventReconciliation). Where the Phase A schema lacks a column or constraint that a Phase B behavior needs, Phase B adds it through an additive, reviewed migration.

Phase B is not completion of the full business scope. Phase B does not define acceptance criteria for later-phase features.

### Phase B scope decisions

- **Cost handling:** Costing, cost assignment, weighted-average cost, event expenses, and profitability belong to Phase C (R05, R06). Phase B carries existing cost fields unchanged through ledger movements and sale records, does not calculate cost, and does not expose cost to Staff.
- **Dashboard scope:** Phase B delivers the dashboard panels that depend only on Phase B data: next markets, production deadlines, and stock and packing shortages. Listing backlog, wholesale follow-ups, event contribution, and costing gaps are delivered with their owning phases.
- **Retained Phase A foundations:** Phase B reuses the Phase A Idempotency_Key pipeline, ETag and If-Match concurrency, audit recording, authorization policies, ProblemDetails conventions, and typed Result conventions without redefining them.
- **Role assumptions:** Owner and Staff may both record production progress, packing, transfers, sales, and returns. Stock adjustments, sale reversals, stage-history corrections, drying-time overrides, and variance-resolving event closure require the Owner, as stated in the master specification.

### Scope exclusions (no Phase B requirements are written for these)

- Product costing, cost estimates, cost assignment rules, event expenses, contribution and profitability reports, owner financial UI (Phase C).
- CSV and external-sales imports, report exports (Phase C), and external-order posting from Shopify, Square, Faire, or Etsy (Phases C and E).
- Media roles, listing tasks, channel readiness (Phase D); wholesale accounts, contacts, interactions, and follow-ups (Phase D).
- Concrete platform connectors, outgoing inventory publishing, channel quotas, social publishing (Phases E through G).
- Camera-based barcode scanning, customer-facing features, payment processing, card data storage, offline writes, and native mobile clients.
- Automatic email or message sending.

## Glossary

- **System**: The Penguin Plank application as a whole (API, application and domain services, infrastructure, and Blazor WebAssembly browser client), unless a more specific component is named.
- **API**: The ASP.NET Core 10 HTTPS JSON service exposing business endpoints under `/api/v1`.
- **Browser_Client**: The Blazor WebAssembly responsive web client.
- **Owner**: A staff account role with access to all business modules, stock adjustments, reversals, and financial information.
- **Staff**: A staff account role with access to catalog, production, packing, event stock, and sales capture, and with no access to unit cost, margin, profit, or user administration.
- **Actor**: The authenticated Owner, Staff user, or recorded system worker identity responsible for a business mutation.
- **Idempotency_Key**: The caller-supplied key that makes a mutating command retry-safe, persisted by the Phase A idempotency pipeline with caller, operation, and payload hash.
- **Row_Version**: The optimistic-concurrency token of a mutable aggregate, exposed as an HTTP ETag and required through `If-Match` for edits.
- **Product / ProductVariant / ProductPiece**: The Phase A catalog hierarchy. A ProductVariant is a sellable SKU with a Tracking_Mode of serialized or quantity. A ProductPiece is one physical item.
- **Location**: A place where finished stock is held. Location types are Workshop, Event, and Quarantine. Each Event location has a unique location code and may reference one Event.
- **Stock_Ledger**: The append-only record of InventoryMovement and InventoryMovementLine entries. A ledger entry is never updated or deleted after it is written.
- **InventoryMovement**: A ledger header recording movement type, movement date, Actor, reason, related command or sale, and source and destination Locations.
- **Movement_Type**: One of Receipt, Transfer, Sale, Return, Damage, Donation, or Correction.
- **InventoryBalance**: The projection of on-hand whole-unit quantity for one ProductVariant at one Location, unique per variant and Location and reconcilable to the Stock_Ledger.
- **Stock_Command**: An application command that writes Stock_Ledger entries and updates InventoryBalance records in one database transaction.
- **Available_Stock**: For a ProductVariant at the Workshop Location, the InventoryBalance quantity that is eligible for allocation and transfer, excluding quantity in Quarantine Locations and excluding active InventoryAllocation quantity already committed to other Events.
- **InventoryAllocation**: A planning record reserving a quantity of a ProductVariant, or one ProductPiece, for an Event. An allocation is never a stock movement.
- **Allocation_State**: One of Reserved, Fulfilled, or Released.
- **Workflow_Template**: A configurable ordered list of WorkflowStage records, each with an optional expected wait duration, from which production batches are started.
- **Workflow_Snapshot**: An immutable copy of a Workflow_Template captured when a ProductionBatch starts.
- **ProductionBatch**: A planned production run with a priority, target date, workflow snapshot, and one or more BatchLine records.
- **BatchLine**: A ProductVariant-specific line of a ProductionBatch with a planned quantity and a current stage.
- **Sublot**: A child BatchLine split from a parent BatchLine, with its own quantity and stage.
- **StageHistory**: The append-only record of stage transitions and corrections for a BatchLine or Sublot, including prior stage, new stage, Actor, timestamp, note, and correction reason.
- **Quality_Disposition**: The classification of completed batch quantity as Accepted, Rework, or Scrap.
- **Wait_Until**: The earliest time at which a BatchLine or Sublot may enter its next stage, set when the current stage requires drying or curing.
- **Event**: A market or other selling occasion with name, venue, address, timezone, start and end, setup and load-out times, application status, fees, notes, and internal and public descriptions.
- **Event_Status**: The lifecycle state of an Event: Planned, Applied, Accepted, InProgress, Closed, or Canceled.
- **PackingTemplate**: A reusable list of products, consumables, and reusable equipment with planned quantities and instructions.
- **EventPackingItem**: A packing-plan line for an Event that references a ProductVariant, a consumable, or an Equipment record and records planned, allocated, and packed quantities and checklist state.
- **Equipment**: A reusable non-saleable item (display stand, canopy, checkout equipment) tracked by checklist status and not by InventoryBalance.
- **Consumable**: A non-saleable supply (bags, tags, conditioner for use at the booth) tracked by packing quantity and not sold through a Sale.
- **Sale**: A recorded sale with sale date, channel, optional Event, optional external reference, optional Contact reference, payment method, and one or more SaleLine records.
- **SaleLine**: A line of a Sale recording variant, optional piece, quantity, price, discount, and tax, and a link to the Stock_Ledger movement that consumed stock.
- **Sale_Disposition**: The state of a serialized ProductPiece with respect to sale: None, Sold, or Returned.
- **SaleReturn**: A return recorded against an original SaleLine with returned quantity, refund amount, and a return disposition.
- **Return_Disposition**: One of Restock, Quarantine, or Scrap.
- **Sale_Reversal**: A linked compensating record that cancels a Sale in full without deleting the original Sale or its ledger entries.
- **Lookup_Query**: A request to identify an item by SKU, Code 128 barcode value, or piece code, whether typed, pasted, or entered by a keyboard-emulating scanner.
- **EventReconciliation**: The closing record of an Event holding, per ProductVariant and Location, opening quantity, movements, expected ending quantity, counted quantity, variance, and variance resolution.
- **Expected_Ending_Quantity**: For one variant and Location: opening quantity plus receipts, plus transfers in, plus restocked returns, minus sales, minus transfers out, minus donations, minus damage, plus signed corrections.
- **Variance**: The counted quantity minus the Expected_Ending_Quantity for one variant and Location.
- **Variance_Resolution**: A documented Owner-approved reason and correction movement that explains a nonzero Variance.
- **Dashboard**: The Browser_Client landing view showing operational priorities.
- **Packing_List**: A printable and phone-friendly view of an Event packing plan with checklist state, shortages, missing equipment, and unfinished products.
- **ProblemDetails**: The structured error response carrying a stable business error code and a correlation identifier.
- **Reference_Environment**: A declared, documented hardware and dataset configuration used to measure performance targets.

## Requirements

### Requirement 1: B1 - Stock ledger and balances (R04)

**User Story:** As an Owner, I want an append-only stock ledger with reconcilable balances per variant and location, so that every unit of finished stock has a traceable history and a trustworthy on-hand quantity.

#### Acceptance Criteria

1. THE System SHALL record every change to finished-stock quantity as an InventoryMovement with one or more InventoryMovementLine entries carrying Movement_Type, movement date, Actor, reason, variant, optional piece, and quantity.
2. THE System SHALL support the Movement_Type values Receipt, Transfer, Sale, Return, Damage, Donation, and Correction.
3. THE System SHALL store each InventoryMovementLine quantity as a positive whole number and SHALL reject any movement line whose quantity is zero, negative, or fractional.
4. THE System SHALL treat Stock_Ledger entries as append-only and SHALL reject any attempt to update or delete an InventoryMovement or InventoryMovementLine after it is written.
5. THE System SHALL maintain exactly one InventoryBalance per ProductVariant and Location pair.
6. IF a Stock_Command would reduce an InventoryBalance below zero, THEN THE System SHALL reject the command, leave all InventoryBalance and Stock_Ledger records unchanged, and return an error response indicating insufficient stock.
7. WHEN a Stock_Command succeeds, THE System SHALL write the Stock_Ledger entries and update every affected InventoryBalance within one database transaction.
8. IF any step of a Stock_Command fails after a partial write, THEN THE System SHALL roll back the Stock_Ledger entries and InventoryBalance changes of that command so that no partial effect remains.
9. THE System SHALL provide a reconciliation check that, for every variant and Location, equates the InventoryBalance quantity with the signed sum of Stock_Ledger lines for that variant and Location.
10. THE System SHALL identify a Workshop Location and SHALL support creating Event Locations with a unique location code and an optional Quarantine Location.
11. WHEN a ProductVariant has a Tracking_Mode of serialized, THE System SHALL record the ProductPiece on every movement line for that variant and SHALL maintain exactly one current Location for each ProductPiece.
12. IF a movement line names a ProductPiece whose current Location differs from the movement source Location, THEN THE System SHALL reject the command and leave all balances unchanged.
13. WHEN a Stock_Command references an archived ProductVariant or archived ProductPiece, THE System SHALL reject the command with an error response indicating the record is archived.
14. WHEN an InventoryMovement is recorded for a ProductVariant for the first time, THE System SHALL treat that variant as having stock history for the purposes of the Phase A Tracking_Mode change restriction.
15. THE System SHALL carry the existing cost fields of a movement line unchanged through Transfer movements and SHALL NOT calculate cost in Phase B.

### Requirement 2: B1 - Atomic stock command services (R04)

**User Story:** As an Owner, I want retry-safe, concurrency-safe commands for receiving, transferring, and adjusting stock, so that simultaneous or repeated requests never create or lose stock.

#### Acceptance Criteria

1. WHEN a receipt command is submitted with a variant, Location, positive whole quantity, and optional pieces, THE System SHALL record a Receipt movement and increase the InventoryBalance at that Location.
2. WHEN a transfer command is submitted, THE System SHALL decrease the source Location InventoryBalance and increase the destination Location InventoryBalance within one transaction.
3. WHEN an Owner submits an adjustment command with a signed quantity and a non-empty reason, THE System SHALL record a Correction movement and apply it to the InventoryBalance.
4. IF a Staff user submits a stock adjustment command, THEN THE System SHALL reject the command with a forbidden error response and leave all balances unchanged.
5. IF an adjustment command omits the reason, THEN THE System SHALL reject the command and leave all balances unchanged.
6. WHEN a Damage or Donation movement is submitted with a variant, source Location, and positive whole quantity, THE System SHALL decrease the source InventoryBalance and record the movement.
7. THE System SHALL require an Idempotency_Key on every receipt, transfer, adjustment, damage, and donation command.
8. WHEN a Stock_Command is retried with the same Idempotency_Key and an identical payload, THE System SHALL return the original result and SHALL NOT write additional movements or change any InventoryBalance.
9. IF a Stock_Command reuses an Idempotency_Key with a changed payload, THEN THE System SHALL reject the command as an idempotency conflict and leave all balances unchanged.
10. WHEN two Stock_Commands concurrently attempt to consume the same on-hand quantity at one Location, THE System SHALL serialize the commands so that the resulting InventoryBalance is never negative and the sum of successful consumptions never exceeds the starting quantity.
11. WHEN an InventoryBalance is returned by the API, THE System SHALL expose its Row_Version as an ETag.
12. WHEN GET list requests for balances and movements are made, THE System SHALL support filtering by variant, Location, Movement_Type, and date range, apply stable sorting, apply a default page size of 50 and a maximum of 200, and return a total count.
13. WHEN a Stock_Command completes, THE System SHALL record an AuditEntry naming the Actor, action, and affected entities.
14. THE System SHALL NOT expose any endpoint that updates or deletes an InventoryBalance directly.

### Requirement 3: B2 - Workflow templates and batch creation (R02)

**User Story:** As an Owner, I want configurable workflow templates and production batches with variant-specific lines, so that the workshop plans work using stages that match each product type.

#### Acceptance Criteria

1. THE System SHALL provide a default Workflow_Template for boards containing the ordered stages planned, glue-up, flatten/dimension, CNC/detailing, sanding, grain raising, final sanding, oiling, conditioning, quality check, and ready.
2. WHEN an Owner creates or edits a Workflow_Template, THE System SHALL allow stages to be omitted, reordered, and given an optional expected wait duration, and SHALL require an edit to carry the current Row_Version.
3. WHEN an Owner creates a ProductionBatch, THE System SHALL require a target date, a priority, a Workflow_Template, and at least one BatchLine, each with a non-archived ProductVariant and a positive whole planned quantity.
4. WHEN a ProductionBatch starts, THE System SHALL capture a Workflow_Snapshot of the selected Workflow_Template.
5. WHEN a Workflow_Template is edited after a ProductionBatch has started, THE System SHALL leave the Workflow_Snapshot of that batch unchanged.
6. IF a ProductionBatch creation request supplies a target date earlier than the planned start date, THEN THE System SHALL reject the request with a validation error.
7. WHEN a ProductionBatch is created, THE System SHALL record the Actor and timestamp and SHALL set the initial stage of each BatchLine to the first stage of the Workflow_Snapshot.
8. THE System SHALL keep work-in-progress quantities separate from finished stock, such that quantities in a ProductionBatch do not appear in any InventoryBalance until the accepted output is received.
9. WHEN GET list requests for ProductionBatch records are made, THE System SHALL support filtering by status, priority, target date range, and variant, apply stable sorting, apply the default and maximum page sizes, and return a total count.

### Requirement 4: B2 - Stage progression, sublots, and waits (R02)

**User Story:** As a Staff user, I want to advance batch lines and split them into sublots that progress independently, so that production records match how pieces actually move through the shop.

#### Acceptance Criteria

1. WHEN a stage transition is submitted for a BatchLine or Sublot, THE System SHALL record a StageHistory entry containing prior stage, new stage, Actor, timestamp, and optional note.
2. IF a stage transition names a stage that is not defined in the Workflow_Snapshot of the batch, THEN THE System SHALL reject the transition and leave the BatchLine unchanged.
3. WHEN a stage transition is submitted, THE System SHALL require an expected Row_Version through `If-Match` and SHALL reject a stale version with a conflict response.
4. WHEN a BatchLine is split, THE System SHALL create one or more Sublots with positive whole quantities whose total equals the quantity of the parent BatchLine, each retaining the parent link and the current stage.
5. IF the Sublot quantities of a split do not sum to the quantity being split, THEN THE System SHALL reject the split and leave the BatchLine unchanged.
6. WHEN Sublots of one BatchLine progress to different stages, THE System SHALL preserve the planned quantity of the parent BatchLine unchanged.
7. WHILE a BatchLine or Sublot is in a stage with an expected wait duration, THE System SHALL record Wait_Until as the stage entry time plus the wait duration and SHALL display the remaining wait.
8. IF a transition is requested for a BatchLine or Sublot before its Wait_Until time and no Owner override is supplied, THEN THE System SHALL reject the transition and return an error response indicating the remaining wait.
9. WHEN an Owner overrides a Wait_Until time, THE System SHALL require a non-empty reason and SHALL record the reason and Actor in StageHistory.
10. WHEN an Owner corrects a stage, THE System SHALL require a non-empty correction reason, SHALL append a correction entry to StageHistory, and SHALL preserve all prior StageHistory entries unchanged.
11. THE System SHALL provide a button-driven advance action for every stage transition so that no production transition requires drag-and-drop.
12. WHEN a StageHistory entry is read, THE System SHALL return entries in chronological order for the BatchLine or Sublot.

### Requirement 5: B2 - Quality disposition and retry-safe batch completion (R02)

**User Story:** As an Owner, I want completion to require a quality disposition for all quantity and to create finished stock exactly once, so that rejected output never becomes saleable and retries never duplicate stock.

#### Acceptance Criteria

1. WHEN a ProductionBatch completion is submitted, THE System SHALL require a Quality_Disposition of Accepted, Rework, or Scrap for every unit of every BatchLine and Sublot.
2. IF the dispositioned quantities of a BatchLine do not sum to its quantity, THEN THE System SHALL reject the completion and leave the batch, stock, and pieces unchanged.
3. WHEN a ProductionBatch completes with accepted quantity for a ProductVariant with a Tracking_Mode of serialized, THE System SHALL create one ProductPiece per accepted unit and one Receipt movement line per piece at the Workshop Location.
4. WHEN a ProductionBatch completes with accepted quantity for a ProductVariant with a Tracking_Mode of quantity, THE System SHALL record one Receipt movement line for the accepted quantity at the Workshop Location.
5. WHEN a ProductPiece is created by batch completion, THE System SHALL reference the CareProfileVersion in effect at the time of completion and SHALL leave the piece story in the unpublished Draft state.
6. THE System SHALL NOT create ProductPiece records, Receipt movements, or InventoryBalance increases for units dispositioned as Rework or Scrap.
7. WHEN units are dispositioned as Rework, THE System SHALL return those units to a stage of the Workflow_Snapshot selected by the Actor and SHALL record the transition in StageHistory.
8. WHEN units are dispositioned as Scrap, THE System SHALL record the scrap quantity, Actor, timestamp, and reason and SHALL preserve all prior history.
9. THE System SHALL require an Idempotency_Key on the batch completion command.
10. WHEN the batch completion command is retried with the same Idempotency_Key and an identical payload, THE System SHALL return the original result and SHALL NOT create additional pieces, Receipt movements, or InventoryBalance changes.
11. WHEN the batch completion command is submitted for a ProductionBatch that is already completed under a different Idempotency_Key, THE System SHALL reject the command with a conflict response and leave stock and pieces unchanged.
12. WHEN a ProductionBatch completion creates pieces and Receipt movements, THE System SHALL perform all creations and the status change within one database transaction.
13. IF any step of a batch completion fails after a partial write, THEN THE System SHALL roll back so that no piece, movement, or balance change from that attempt remains.
14. WHEN a mixed-output batch completes, THE System SHALL leave the Rework quantity outside any InventoryBalance and SHALL show the Rework and Scrap quantities in the completed batch record.

### Requirement 6: B3 - Events and packing templates (R03)

**User Story:** As an Owner, I want events with venue, timing, and fee details and reusable packing templates, so that market preparation starts from consistent plans.

#### Acceptance Criteria

1. WHEN an Owner creates an Event, THE System SHALL require a name, venue, timezone, start date and time, and end date and time, and SHALL accept optional address, setup time, load-out time, application status, fees, notes, and internal and public descriptions.
2. IF an Event is created or edited with an end earlier than its start, a setup time later than its start, or a load-out time earlier than its end, THEN THE System SHALL reject the request with a validation error.
3. WHEN an Event is created, THE System SHALL set its public description publication state to Draft and SHALL store the public description separately from the internal description.
4. WHEN an Event is created, THE System SHALL create one Event Location with a unique location code for that Event.
5. THE System SHALL interpret Event times using the timezone stored on the Event, including daylight saving time rules.
6. THE System SHALL enforce legal Event_Status transitions and SHALL reject an illegal transition with an error response and leave the Event unchanged.
7. WHEN an Event is edited, THE System SHALL require the current Row_Version through `If-Match` and SHALL reject a stale version with a conflict response.
8. WHEN an Owner or Staff user creates a PackingTemplate, THE System SHALL accept items that reference products, Consumables, and Equipment, each with a planned quantity and optional instructions.
9. WHEN a packing plan is created for an Event from a PackingTemplate, THE System SHALL copy the template items into EventPackingItem lines without creating a continuing dependency on later template edits.
10. WHEN a packing plan is created, THE System SHALL include products, consumables, and reusable equipment as distinct item kinds.
11. WHEN GET list requests for Event records are made, THE System SHALL support filtering by status and date range, apply stable sorting, apply the default and maximum page sizes, and return a total count.
12. WHERE a Staff user requests an Event, THE System SHALL return only the Event fields permitted for Staff and SHALL exclude fee and financial fields reserved for the Owner.

### Requirement 7: B3 - Event allocations (R03)

**User Story:** As an Owner, I want to allocate finished stock to events without moving it, so that I can plan multiple markets and see conflicts before packing.

#### Acceptance Criteria

1. WHEN an allocation is created for an Event, THE System SHALL record the variant, the optional ProductPiece, and a positive whole allocated quantity with Allocation_State Reserved, and SHALL NOT create any Stock_Ledger entry or change any InventoryBalance.
2. WHEN an allocation is submitted, THE System SHALL compare the requested quantity with Available_Stock for the variant at the Workshop Location minus the active allocated quantity across all Events.
3. IF the sum of active allocations for a variant across all Events would exceed eligible Available_Stock, THEN THE System SHALL reject the allocation with an error response indicating the shortage and leave all allocations unchanged.
4. WHEN a ProductPiece is allocated, THE System SHALL permit at most one active allocation for that piece across all Events.
5. IF an allocation names a ProductPiece that is already sold or has an active allocation, THEN THE System SHALL reject the allocation and leave all allocations unchanged.
6. WHEN two allocation commands for the same variant are submitted concurrently, THE System SHALL serialize them so that the sum of successful allocations never exceeds eligible Available_Stock.
7. WHEN an allocation is edited or released, THE System SHALL require the current Row_Version through `If-Match` and SHALL reject a stale version with a conflict response.
8. WHEN an allocation is released, THE System SHALL set its Allocation_State to Released and SHALL make the quantity available to other Events.
9. THE System SHALL require an Idempotency_Key on allocation creation and SHALL return the original result on a retry with an identical payload.
10. WHEN allocations are listed for an Event, THE System SHALL show for each variant the planned, allocated, and packed quantities and the shortage against the packing plan.

### Requirement 8: B3 - Packing, event stock transfer, and cancellation (R03)

**User Story:** As a Staff user, I want to pack products by an explicit transfer and check off equipment and consumables, so that checking a box never silently moves inventory.

#### Acceptance Criteria

1. WHEN an EventPackingItem checklist box is checked, THE System SHALL record the checklist state only and SHALL NOT create a Stock_Ledger entry or change any InventoryBalance.
2. WHEN a pack command is submitted for a product EventPackingItem, THE System SHALL execute a transfer from the Workshop Location to the Event Location, record the packed quantity, and decrease the matching allocation by the packed quantity according to its Allocation_State rules, without deducting the quantity a second time.
3. IF a pack command quantity exceeds the packable quantity for the item, THEN THE System SHALL reject the command and leave all balances, allocations, and packed quantities unchanged.
4. THE System SHALL require an Idempotency_Key on the pack command and SHALL return the original result on a retry with an identical payload.
5. WHEN Equipment is marked packed, THE System SHALL track its checklist status only and SHALL NOT treat Equipment as saleable inventory or create an InventoryBalance for it.
6. WHEN a Consumable is marked packed, THE System SHALL record the packed quantity on the packing item and SHALL NOT create a Sale or finished-stock movement for it.
7. WHEN a return-stock command is submitted for an Event, THE System SHALL transfer the specified quantity from the Event Location back to the Workshop Location and SHALL permit a partial quantity.
8. IF a return-stock command quantity exceeds the on-hand quantity at the Event Location, THEN THE System SHALL reject the command and leave all balances unchanged.
9. WHEN an Event is canceled, THE System SHALL release every unfulfilled allocation and SHALL leave the Event Location InventoryBalance unchanged.
10. IF an Event is canceled while stock remains at its Event Location, THEN THE System SHALL require the stock to be returned through explicit return-stock commands before the Event can reach a final canceled state and SHALL list the quantities still to be returned.
11. WHEN a variant is packed with fewer units than planned, THE System SHALL show the unpacked difference as a shortage on the packing view.
12. WHEN a ProductPiece is transferred, THE System SHALL update its current Location to the destination Location in the same transaction.

### Requirement 9: B4 - Sales (R04)

**User Story:** As a Staff user, I want to record sales at a market quickly and safely, so that revenue and stock are accurate and a sale is never shown as successful until the server confirms it.

#### Acceptance Criteria

1. WHEN a sale is submitted, THE System SHALL require sale date, channel, and at least one line with a variant, positive whole quantity, unit price, discount, and tax, and SHALL accept an optional Event, optional external reference, optional Contact reference, and an optional payment method of cash or card.
2. THE System SHALL store only the payment method value of cash or card for a Sale and SHALL NOT store card numbers, card tokens, or other card details.
3. WHEN a Sale is recorded, THE System SHALL record a Sale movement that decreases the InventoryBalance at the Location of the sale, in the same database transaction as the Sale and SaleLine records.
4. WHEN a sale names an Event, THE System SHALL consume stock from the Event Location of that Event.
5. IF a sale line quantity exceeds the on-hand quantity at the sale Location, THEN THE System SHALL reject the entire sale and leave all balances, ledger entries, and sale records unchanged.
6. WHEN a serialized ProductPiece is sold, THE System SHALL permit exactly one active Sale_Disposition of Sold for that piece and SHALL reject a second sale of the same piece with an error response indicating the piece is already sold.
7. WHEN two clients submit sales of the last unit of a variant at an Event Location concurrently, THE System SHALL accept exactly one sale and reject the other with an insufficient-stock error.
8. THE System SHALL require an Idempotency_Key on the sale command and SHALL return the original Sale and ledger result on a retry with an identical payload without creating additional movements.
9. IF a sale command reuses an Idempotency_Key with a changed payload, THEN THE System SHALL reject the command as an idempotency conflict and leave all records unchanged.
10. IF a sale line has a negative price, a negative discount, a negative tax, or a discount exceeding the line price, THEN THE System SHALL reject the sale with a validation error.
11. THE System SHALL round every USD amount of a sale to cents using the single centralized money rounding policy at the Sale boundary.
12. WHEN a Sale is recorded, THE System SHALL record the Actor, timestamp, and an AuditEntry.
13. THE System SHALL leave the sale cost snapshot fields empty in Phase B and SHALL NOT present unknown cost as zero.
14. WHEN a Staff user retrieves a Sale, THE System SHALL return sale prices, discounts, and tax and SHALL exclude all cost, margin, and profit fields.
15. WHEN a sale references an archived ProductVariant or archived ProductPiece, THE System SHALL reject the sale with an error response indicating the record is archived.

### Requirement 10: B4 - Returns and sale reversals (R04)

**User Story:** As an Owner, I want returns linked to their original sale and reversals recorded as compensating entries, so that history is preserved and balances stay reconcilable.

#### Acceptance Criteria

1. WHEN a return is submitted, THE System SHALL require the original SaleLine, a positive whole returned quantity, a refund amount, and a Return_Disposition of Restock, Quarantine, or Scrap.
2. IF a return quantity plus all earlier returned quantity for a SaleLine exceeds the sold quantity of that SaleLine, THEN THE System SHALL reject the return and leave all records unchanged.
3. WHEN a return has the disposition Restock, THE System SHALL record a Return movement that increases the InventoryBalance at the Workshop Location, or at the Event Location when the return is received at the Event, as the Actor selects.
4. WHEN a return has the disposition Quarantine, THE System SHALL record a Return movement that increases the InventoryBalance at a Quarantine Location and SHALL leave the returned quantity ineligible for Available_Stock.
5. WHEN a return has the disposition Scrap, THE System SHALL record the scrap quantity and reason without increasing any saleable InventoryBalance.
6. WHEN a serialized ProductPiece is returned with the disposition Restock, THE System SHALL end its active Sold disposition and place the piece at the selected Location, and SHALL permit a later new sale of that piece.
7. THE System SHALL require an Idempotency_Key on the return command and SHALL return the original result on a retry with an identical payload.
8. WHEN an Owner submits a sale reversal for a Sale, THE System SHALL create a linked Sale_Reversal record and compensating ledger movements and SHALL NOT delete or alter the original Sale, SaleLine, or ledger entries.
9. IF a Staff user submits a Sale_Reversal, THEN THE System SHALL reject the command with a forbidden error response and leave all records unchanged.
10. IF a Sale has already been fully reversed, THEN THE System SHALL reject a second Sale_Reversal for that Sale with a conflict response.
11. IF a Sale has partial returns, THEN THE System SHALL reverse only the unreturned quantity of each SaleLine and SHALL link the reversal to the original Sale.
12. THE System SHALL require an Idempotency_Key on the Sale_Reversal command and SHALL return the original result on a retry with an identical payload.
13. WHEN a return or Sale_Reversal is recorded, THE System SHALL perform the record and its ledger movements within one database transaction and SHALL write an AuditEntry.

### Requirement 11: B4 - Item lookup and scanner input (R04)

**User Story:** As a Staff user, I want to find an item by SKU, barcode, or piece code, so that I can identify items quickly at a market without selling by accident.

#### Acceptance Criteria

1. WHEN a Lookup_Query matches a ProductVariant SKU, ProductVariant barcode, or ProductPiece piece code exactly, THE System SHALL return the matching item with its current on-hand quantity by Location.
2. WHEN a Lookup_Query is submitted, THE System SHALL treat input that ends with a carriage-return or line-feed character, as emitted by a keyboard-emulating scanner, as a complete query.
3. WHEN a Lookup_Query matches no item, THE System SHALL return an empty result with a not-found indication and SHALL NOT create or modify any record.
4. WHEN a Lookup_Query matches an item, THE System SHALL identify the item only and SHALL NOT create a Sale or any Stock_Command.
5. WHERE the Browser_Client shows the item-lookup view on a phone-sized screen, THE System SHALL provide a manual text field for entering a SKU, barcode, or piece code.
6. WHEN a Lookup_Query matches an archived record, THE System SHALL return the record marked as archived.
7. WHEN a Lookup_Query is submitted, THE System SHALL trim leading and trailing whitespace and SHALL match codes without case sensitivity.

### Requirement 12: B4 - Event reconciliation and closure (R04)

**User Story:** As an Owner, I want to reconcile each event's stock with counted quantities and close it with documented variances, so that missing or surplus stock is explained and not invented away.

#### Acceptance Criteria

1. WHEN reconciliation is requested for an Event, THE System SHALL calculate for each variant at the Event Location the Expected_Ending_Quantity as opening quantity plus receipts, plus transfers in, plus restocked returns, minus sales, minus transfers out, minus donations, minus damage, plus signed corrections.
2. WHEN a user submits an ending count for an Event variant, THE System SHALL record the counted quantity and calculate the Variance as the counted quantity minus the Expected_Ending_Quantity.
3. WHEN the Variance is nonzero, THE System SHALL display the Variance and SHALL require an Owner-approved correction with a non-empty reason before the Event can close.
4. IF an Event close command is submitted while any variant has a nonzero Variance without a Variance_Resolution, THEN THE System SHALL reject the command and leave the Event status unchanged.
5. WHEN an Owner approves a Variance_Resolution, THE System SHALL record a Correction movement for the Variance, linked to the EventReconciliation, with the reason and Actor.
6. IF a Staff user submits a Variance_Resolution or a close command for an Event with a nonzero Variance, THEN THE System SHALL reject the command with a forbidden error response.
7. WHEN an Event closes, THE System SHALL record the EventReconciliation with opening, movement totals, expected, counted, Variance, and resolution for each variant and SHALL set the Event_Status to Closed.
8. THE System SHALL NOT create stock to cover missing quantity and SHALL NOT assume remaining stock was returned to the workshop when an Event closes.
9. WHEN an Event closes with stock remaining at its Event Location, THE System SHALL leave the remaining InventoryBalance unchanged and SHALL list the remaining quantities for return or disposition.
10. WHEN an Event is closed, THE System SHALL reject new sales against that Event Location with an error response indicating the Event is closed.
11. THE System SHALL require an Idempotency_Key on the event close command and SHALL return the original result on a retry with an identical payload.
12. FOR ALL Events, the Expected_Ending_Quantity for each variant at the Event Location SHALL equal the InventoryBalance quantity at the Event Location computed from the Stock_Ledger when no counted correction has been applied.
13. WHEN a pack, sale, donation, count, return, and close sequence is executed for an Event, THE System SHALL produce an EventReconciliation whose per-variant quantities reconcile to the Stock_Ledger.
14. WHEN an EventReconciliation is retrieved by a Staff user, THE System SHALL return quantities and Variance and SHALL exclude all cost and profit fields.

### Requirement 13: B5 - Operational dashboard and search (R09)

**User Story:** As a Staff user or Owner, I want a dashboard of upcoming markets, production deadlines, and shortages, and a fast search, so that I can see what needs attention first.

#### Acceptance Criteria

1. WHEN the Dashboard loads, THE System SHALL show the next upcoming Events ordered by start time.
2. WHEN the Dashboard loads, THE System SHALL show ProductionBatch records ordered by target date and SHALL mark each overdue batch and each batch due before the start of the next upcoming Event.
3. WHEN the Dashboard loads, THE System SHALL show blocked stages, remaining quantities, and next actions for open ProductionBatch records.
4. WHEN the Dashboard loads, THE System SHALL show stock shortages and packing shortages, defined as the planned quantity of an EventPackingItem minus its packed quantity and minus eligible Available_Stock when that value is positive.
5. WHEN the Dashboard loads, THE System SHALL show missing Equipment and unpacked Consumables for upcoming Events.
6. WHEN a search is submitted, THE System SHALL search by SKU, piece code, product name, and Event name and SHALL perform filtering, sorting, and pagination on the server.
7. WHEN a search is submitted, THE System SHALL apply the default page size of 50, the maximum page size of 200, and SHALL return a total count.
8. WHEN a search returns Event results for a Staff user, THE System SHALL exclude fields reserved for the Owner.
9. WHEN the Dashboard shows an overdue or shortage item, THE System SHALL link the item to the record that resolves the issue.
10. THE System SHALL leave listing backlog, wholesale follow-ups, event contribution, and costing gap panels absent in Phase B.
11. WHEN the Dashboard determines overdue status and event proximity, THE System SHALL use an injected TimeProvider and the Event timezone.

### Requirement 14: B5 - Printable packing lists and phone packing view (R03)

**User Story:** As a Staff user, I want a printable checklist and a phone-friendly packing view, so that I can load for a market without a desktop.

#### Acceptance Criteria

1. WHEN a Packing_List is requested for an Event, THE System SHALL return products, Consumables, and Equipment grouped by item kind with planned, allocated, and packed quantities and checklist state.
2. WHEN a Packing_List is displayed, THE System SHALL clearly identify shortages, missing Equipment, and unfinished products.
3. WHEN a user prints the Packing_List, THE System SHALL render a print-optimized layout through the browser print function without requiring a desktop-only plugin.
4. WHERE the Browser_Client displays the Packing_List at a narrow width, THE System SHALL present cards or detail sheets with large action targets, keyboard access, and accessible labels.
5. WHEN a user checks a checklist item on the phone packing view, THE System SHALL persist the state through the API and show the item as checked only after the API confirms it.
6. IF the API is unreachable when a user submits a pack, check, or sale action, THEN THE Browser_Client SHALL display an unsaved or error state and SHALL NOT queue the mutation for later submission.
7. WHEN the Packing_List is retrieved by a Staff user, THE System SHALL exclude cost and fee fields.

### Requirement 15: B6 - Authorization, audit, and data protection for Phase B

**User Story:** As an Owner, I want Phase B endpoints to enforce Owner and Staff boundaries, audit every mutation, and reject unauthenticated access, so that the new operational data is protected.

#### Acceptance Criteria

1. THE System SHALL require authentication for every Phase B endpoint and SHALL deny unauthenticated callers access to stock, production, event, and sale data.
2. WHEN a Staff user requests unit cost, margin, profit, event fees, or financial report data through any Phase B endpoint or field, THE System SHALL deny access to that data.
3. WHEN a Phase B mutation is recorded, THE System SHALL record an AuditEntry with the Actor, action, affected entities, timestamp, and a permitted change summary.
4. THE System SHALL record the Actor and timestamp for each Stock_Command, StageHistory entry, allocation, packing action, Sale, return, reversal, and Event close.
5. THE System SHALL NOT include card details, personal contact details, or secrets in Phase B audit entries or logs.
6. WHEN the Browser_Client submits a Phase B mutation, THE System SHALL require CSRF protection for that request.
7. THE System SHALL serialize Phase B API responses from explicit per-response DTO allowlists and SHALL NOT serialize persistence entities or navigation graphs.
8. WHEN an API operation produces a Phase B error, THE System SHALL return a ProblemDetails response carrying a stable business error code and a correlation identifier.
9. THE System SHALL add Phase B business error codes for insufficient stock, serialized piece unavailable, allocation exceeds availability, illegal state transition, wait period active, disposition incomplete, batch already completed, event closed, variance unresolved, return exceeds sold quantity, and sale already reversed.
10. THE System SHALL apply rate limiting to costly Phase B operations including reconciliation and dashboard aggregation.

### Requirement 16: B5 - Browser experience for workshop, stock, and markets

**User Story:** As a Staff user or Owner, I want browser views for the workshop board, stock, markets, packing, and sales, so that I can perform the Phase B workflows from a desktop or phone.

#### Acceptance Criteria

1. THE Browser_Client SHALL provide navigation entries for Workshop, Products & Stock, and Markets in addition to the Phase A Dashboard and Settings entries.
2. THE Browser_Client SHALL provide a workshop board showing batches by stage with overdue work, work due before upcoming Events, blocked stages, remaining quantities, and next actions.
3. THE Browser_Client SHALL provide views for stock balances and movements, receipt and transfer entry, and Owner-only adjustment entry.
4. THE Browser_Client SHALL provide Event views for details, allocations, packing, sale entry, ending count, return and discrepancy resolution, and close.
5. WHEN the Browser_Client displays a stale-edit conflict from a 412 response, THE Browser_Client SHALL present a refresh prompt and SHALL NOT overwrite the current state.
6. WHEN the Browser_Client submits a sale, THE Browser_Client SHALL display the sale as successful only after the API confirms it.
7. WHERE the Browser_Client displays Phase B data at a narrow width, THE Browser_Client SHALL present cards or detail sheets in place of wide tables with preserved keyboard access and accessible labels.
8. WHEN the Browser_Client generates an Idempotency_Key for a Phase B command, THE Browser_Client SHALL reuse the same key for user-initiated retries of that same pending command.
9. THE Browser_Client SHALL show Owner-only controls only to Owner sessions and SHALL NOT rely on hiding controls as the sole authorization mechanism.

### Requirement 17: B1 - Phase B schema, reference data, and migrations

**User Story:** As an Owner, I want Phase B schema additions delivered through reviewed migrations with constraints that protect stock invariants, so that the database itself rejects invalid ledger and balance states.

#### Acceptance Criteria

1. WHEN Phase B schema changes are required, THE System SHALL deliver them as additive EF Core migrations applied as a reviewed deployment step and SHALL NOT automatically migrate the production database on startup.
2. THE System SHALL enforce in the database a unique InventoryBalance per variant and Location, a nonnegative InventoryBalance quantity, and a positive InventoryMovementLine quantity.
3. THE System SHALL enforce in the database a unique location code, a unique piece current-Location assignment, and a unique active Sale_Disposition of Sold per ProductPiece.
4. THE System SHALL enforce in the database foreign keys for Phase B relationships that Phase A modeled as scalar seams and SHALL NOT use cascade delete for ledger, sale, production, or reconciliation history.
5. THE System SHALL enforce in the database valid Event date ranges and positive allocation, planned, and packed quantities.
6. THE System SHALL index InventoryBalance by variant and Location, BatchLine by stage and target date, Event by start date, and InventoryAllocation by Event and variant.
7. THE System SHALL seed the default board Workflow_Template, the Workshop Location, and the default Quarantine Location as editable reference data and SHALL NOT seed demonstration stock or sales in production.
8. WHERE example data is loaded for development or testing, THE System SHALL mark the data clearly as example data and SHALL keep the data out of production by default.
9. THE System SHALL store Phase B timestamps as UTC datetimeoffset values and Event and production date-only fields with their intended local dates.
10. THE System SHALL keep Phase B Domain code free of EF Core, ASP.NET Core, HTTP, UI, and file I/O dependencies.

### Requirement 18: B6 - Concurrency, reconciliation, and mobile acceptance verification

**User Story:** As an Owner, I want the master specification's Phase B acceptance scenarios to pass against real SQL Server and a narrow mobile browser, so that I can trust the operational release before using it at a market.

#### Acceptance Criteria

1. WHEN Phase B is verified, THE System SHALL pass an integration test against real SQL Server and actual migrations that completes a mixed-output board batch with accepted pieces received exactly once, rework outside saleable stock, and scrap recorded (master scenario 1).
2. WHEN Phase B is verified, THE System SHALL pass a test that splits a batch line, advances the parts independently, and confirms the total planned quantity is unchanged (master scenario 2).
3. WHEN Phase B is verified, THE System SHALL pass a test that allocates stock to two Events and rejects conflicting allocations (master scenario 3).
4. WHEN Phase B is verified, THE System SHALL pass a concurrency test that transfers stock to an Event and sells the last unit from two clients simultaneously, resulting in exactly one successful sale (master scenario 4).
5. WHEN Phase B is verified, THE System SHALL pass tests that retry a sale and a batch completion with the same Idempotency_Key and confirm one economic result and one set of movements (master scenario 5, excluding import requests, which belong to Phase C).
6. WHEN Phase B is verified, THE System SHALL pass a test that reverses a sale and processes a partial return with Restock and Quarantine dispositions and confirms balances reconcile to the Stock_Ledger (master scenario 6, excluding event-contribution reports, which belong to Phase C).
7. WHEN Phase B is verified, THE System SHALL pass a test that packs, sells, donates, counts, returns, and closes an Event and requires a documented resolution for a discrepancy (master scenario 7).
8. WHEN Phase B is verified, THE System SHALL pass tests confirming that Staff cannot obtain unit cost or profit fields through any Phase B endpoint and that unauthenticated callers cannot fetch stock, production, event, or sale data (master scenarios 10 and 11, Phase B endpoints).
9. WHEN Phase B is verified, THE System SHALL pass a test that submits a stale ETag edit to a Phase B aggregate and receives a conflict and refresh prompt (master scenario 13, Phase B aggregates).
10. WHEN Phase B is verified, THE System SHALL pass a Playwright test that completes packing and sale flows in a narrow mobile browser using accessible controls (master scenario 15).
11. WHEN Phase B is verified, THE System SHALL demonstrate that a stock ledger replay for every variant and Location equals the InventoryBalance projection after the above scenarios.
12. WHEN Phase B is verified, THE System SHALL record the master scenarios deferred to later phases as 8 and 9 (Phase C), 12 (Phase A, already verified), 14 (Phase A restore baseline, re-run for the Phase B schema), and 16 through 21 (Phases E through G).
13. WHEN Phase B performance is verified, THE System SHALL measure Phase B read and mutation latency for stock, sale, and dashboard operations on real SQL Server with seeded data and 10 concurrent users, against the documented p95 read target of under 500 ms and mutation target of under one second, on a declared Reference_Environment.
14. WHERE a workflow belongs to Phase C through Phase G, THE System SHALL defer its performance validation to the later phase and SHALL NOT introduce performance thresholds beyond those stated above.
15. WHEN the Phase B schema is deployed, THE System SHALL support a database and media backup and restore to a fresh environment followed by a read and write smoke check that includes a stock ledger reconciliation.
