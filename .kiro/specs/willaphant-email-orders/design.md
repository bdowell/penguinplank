# Design Document

## Overview

This document describes the technical design for integrating Willaphant order notifications received via email into the existing Penguin Plank order management system. The integration adds Willaphant as a fourth order source (alongside Shopify API, Faire API, and Etsy manual PDF) using read-only IMAP email polling as the inbound channel.

The design follows the established sync patterns: a background HostedService polls every 15 minutes, an Owner-only manual sync button triggers immediate polling, and a sync gate prevents concurrent executions. Orders are parsed from HTML emails, matched to catalog SKUs, and routed through automatic import or manual review. A manual fallback in Order Planning allows pasting emails directly. All import paths deduplicate by (OrderSource, OrderNumber) and converge on the same insertion logic.

## Key Design Decisions

### 1. IMAP Read-Only Polling with Local State Tracking

**Decision:** Use IMAP IDLE or periodic polling to retrieve unread Willaphant notification emails without modifying mailbox flags. Track processed message UIDs in a local database table to identify new messages across polling cycles.

**Rationale:** Requirement 1.4 originally specified marking emails as read, but this conflicts with read-only access (Requirement 1.7) and creates race conditions when multiple server instances or manual clients access the mailbox. Local UID tracking provides idempotent processing, allows catch-up after downtime, and handles UIDVALIDITY changes gracefully without relying on mailbox state mutations.

**Implementation:** A `WillaphantProcessedMessage` table stores `(MailboxUidValidity, MessageUid, ProcessedAtUtc)`. On each poll, the service:
1. Opens the mailbox and reads UIDVALIDITY
2. If UIDVALIDITY differs from the last stored value, clears local state (mailbox was reset)
3. Fetches UIDs of unread messages matching Willaphant patterns (sender + subject regex)
4. Filters out UIDs present in `WillaphantProcessedMessage` for the current UIDVALIDITY
5. Processes remaining messages and inserts their UIDs into `WillaphantProcessedMessage`

This approach handles reconnects (IMAP session expires, messages are refetched), mailbox resets (UIDVALIDITY changes, local state is cleared), and safe replay (a message UID is never processed twice under the same UIDVALIDITY).

### 2. Unified WillaphantOrderSyncService for All Paths

**Decision:** A single `WillaphantOrderSyncService` class handles scheduled polling, manual sync button, and automatic import logic. Manual paste in Order Planning calls a separate `ParseWillaphantEmailAsync` method but uses the same `ImportOrderAsync` deduplication logic.

**Rationale:** Centralizing sync logic in one service simplifies concurrency control (one semaphore), error handling (one sync state entity), and testing (one mock surface). The service exposes:
- `RefreshAsync(ActorContext, CancellationToken)` for manual sync (requires Owner role)
- `RefreshScheduledAsync(CancellationToken)` for HostedService (no authorization check)
- `GetSyncStatusAsync(CancellationToken)` for UI status row
- `ParseAndPreviewEmailAsync(string emailBody, ActorContext)` for manual paste preview (no import)
- `ImportParsedOrderAsync(ParsedWillaphantOrder, ActorContext)` for confirming manual paste or review queue

The sync gate (`SemaphoreSlim(1, 1)`) prevents concurrent executions of `RefreshAsync` and `RefreshScheduledAsync`. Manual paste preview does not acquire the gate (parsing is fast and stateless), but import confirmation does (database transaction).

### 3. Failed Poll vs. Failed Email Separation

**Decision:** A failed mailbox connection (IMAP authentication, network timeout, server unavailable) updates `WillaphantOrderSyncState.LastErrorMessage` and aborts the entire poll. 

Distinguish two email processing outcomes:
1. **Unparseable email** (order number cannot be extracted): Insert `UnparseableEmailReference` record with MessageUid and subject line; do NOT insert into review queue. Mark message as processed. Owner must manually paste the email in Order Planning.
2. **Parsed order with unresolved SKUs**: Insert into `WillaphantOrderReview` queue with normalized order data and specific line-level match failures. Mark message as processed.

**Rationale:** Requirement 14.1 mandates graceful handling of connection failures (record error, retry on next poll). Requirement 14.2 mandates that one bad email does not block subsequent orders. Requirement 13.2 prohibits storing raw email bodies. Distinguishing unparseable emails from parsed-but-unmatched orders ensures that:
- A network outage or credential expiration surfaces immediately in the UI sync status row
- A completely unparseable email retains only its MessageUid (mailbox reference) for retry while the message exists
- A parsed order with SKU mismatches goes to review queue with specific line-level errors and can be resolved without the original email

**Implementation:**

**Unparseable Email Handling:**
- `ParseEmailAsync` returns `Result.Failure("Order number not found")` or specific parse error
- Insert `UnparseableEmailReference`:
  ```csharp
  public sealed class UnparseableEmailReference : Entity
  {
      public long MailboxUidValidity { get; set; }
      public uint MessageUid { get; set; }
      public string SubjectLine { get; set; }  // max 500 chars, for Owner identification
      public string FailureReason { get; set; }  // e.g., "Order number not found"
      public DateTimeOffset ReceivedAtUtc { get; set; }
  }
  ```
- Mark message as processed in `WillaphantProcessedMessage` (never retry parse automatically)
- Owner views unparseable references in review UI with "Retry" button that refetches message by UID and re-parses
- If message is deleted or UIDVALIDITY changes, retry fails gracefully with "Message no longer available; use manual paste fallback"

**Parsed Order with Unmatched SKUs:**
- `ParseEmailAsync` succeeds, `MatchLinesToCatalogAsync` returns unmatched lines
- Insert `WillaphantOrderReview` with normalized order data (OrderNumber, dates, line items JSON)
- Mark message as processed (never re-parse; owner resolves SKUs in review UI)
- Original email body is not retained; owner works with normalized data

**Message Processing Safety:**
A message UID is inserted into `WillaphantProcessedMessage` only after:
1. Order is successfully imported to `FaireOrder`, OR
2. Order is inserted into `WillaphantOrderReview` queue, OR
3. Email is inserted into `UnparseableEmailReference`

This ensures that a restart after any outcome preserves that outcome:
- Restart after import → UID marked processed, order exists in `FaireOrder`, duplicate detection skips on retry
- Restart after review queue insertion → UID marked processed, review item exists, re-parse skipped
- Restart after unparseable email → UID marked processed, reference exists, re-parse skipped (manual retry available)

A transaction wraps the outcome insertion and UID marking to prevent partial state.

### 4. Manual Review Queue Without Raw Email Bodies

**Decision:** Store only the parsed and normalized order data in the review queue table: `OrderNumber`, `OrderDate`, `ShipDate`, `RetailerName`, and line items as JSON (Sku, Description, Quantity, UnitPrice). The `FailureReason` column contains a specific error (e.g., "Line 2: SKU 'ABC123' not found in catalog" or "Order number could not be extracted"). The original email body is never persisted.

**Rationale:** Requirement 13.2 prohibits storing raw email bodies in the database. Requirement 14.6 requires retry after catalog fixes. By storing normalized parsed data, the Owner can:
- View the extracted order in the review UI
- Manually select catalog SKUs for unmatched lines
- Confirm import without re-parsing the original email
- Benefit from catalog SKU additions (a later "Retry All" button re-runs matching without needing the email)

If parsing failed completely (no order number extracted), the order cannot enter the review queue (parsing is a prerequisite to normalization). Such emails are logged with their subject line and skipped; the Owner must manually paste them in Order Planning.

### 5. Deduplication Across All Import Paths

**Decision:** The `FaireOrder` table enforces a unique constraint on `(Source, OrderNumber)`. All import paths (automatic sync, manual paste, review confirmation) call a shared `ImportOrderAsync` method that:
1. Checks for an existing order with the same `Source` and `OrderNumber`
2. If found, returns a "duplicate" result without inserting (no error, increments `SkippedCount`)
3. If not found, inserts the order and line items in a transaction

**Rationale:** Requirement 7 mandates that pasting an email, automatic sync, and retries all count the same order only once. The database unique constraint provides enforcement at the data layer, preventing race conditions even if two manual syncs run concurrently (the second transaction fails with a constraint violation, which is caught and treated as a duplicate).

**Manual Import Resolves Review Items:** When an order is confirmed via manual paste or review queue, the import method checks if a review item exists for the same `(Source, OrderNumber)` and deletes it atomically in the same transaction. This ensures that:
- Pasting an email that's already in the review queue imports the order and removes the review item
- Confirming a review item imports the order and removes the review item
- Automatic sync skips orders already in the review queue (they're not in `FaireOrder` yet) but marks them as processed in `WillaphantProcessedMessage` to prevent re-review

### 6. Order Planning Manual Paste Workflow

**Decision:** Add a "Paste Willaphant Email" section to the Order Planning page with:
- A textarea for pasting the HTML or plain text email body
- A "Preview Order" button that calls `ParseAndPreviewEmailAsync` and displays extracted fields
- For each unmatched line, a SKU search/select control (reuse existing ProductVariant picker component)
- A "Confirm Import" button (enabled when all lines are matched) that calls `ImportParsedOrderAsync`

**Rationale:** Requirement 6 specifies a manual fallback when automatic polling is unavailable or an email was missed. The workflow mirrors the manual review queue UI (same SKU picker, same validation) but accepts raw email input instead of reading from the queue table. The same `ImportParsedOrderAsync` method handles both paths, ensuring consistent deduplication and SKU mapping storage.

**SKU Mapping Persistence:** When the Owner selects a ProductVariant for an unmatched line, the system stores a `WillaphantSkuMapping` record: `(WillaphantSku, VariantId, ConfirmedAtUtc, ConfirmedByUserId)`. Future automatic syncs and manual imports check these mappings before attempting catalog SKU lookups, reducing manual review frequency.

## Architecture

### Component Diagram

```mermaid
graph TB
    UI[Orders Page / Order Planning]
    HSvc[WillaphantOrderSyncHostedService]
    SyncSvc[WillaphantOrderSyncService]
    ImapClient[IWillaphantImapClient]
    Parser[WillaphantEmailParser]
    Matcher[CatalogSkuMatcher]
    Import[OrderImporter]
    DB[(Database)]
    Mailbox[(IMAP Mailbox)]
    
    UI -->|Manual Sync| SyncSvc
    UI -->|Paste Email| Parser
    UI -->|Confirm Import| Import
    HSvc -->|Scheduled Sync| SyncSvc
    SyncSvc -->|Poll Mailbox| ImapClient
    SyncSvc -->|Parse Email| Parser
    SyncSvc -->|Match SKUs| Matcher
    SyncSvc -->|Import Order| Import
    ImapClient -->|IMAP IDLE/FETCH| Mailbox
    Matcher -->|Query Variants| DB
    Import -->|Insert/Dedupe| DB
    SyncSvc -->|Update State| DB
    
    style UI fill:#e1f5ff
    style DB fill:#ffe1e1
    style Mailbox fill:#fff4e1
```

### Domain Model Changes

## Data Models

### Database Entities

#### New Entities

**WillaphantOrderSyncState** (singleton)
```csharp
public sealed class WillaphantOrderSyncState : Entity
{
    public DateTimeOffset? LastSuccessfulSyncUtc { get; set; }
    public DateTimeOffset? LastAttemptUtc { get; set; }
    public string? LastErrorMessage { get; set; }  // max 2000 chars
    public DateTimeOffset? LastErrorAtUtc { get; set; }
    public long? LastMailboxUidValidity { get; set; }  // IMAP UIDVALIDITY
}
```

**WillaphantProcessedMessage** (tracks UIDs to prevent reprocessing)
```csharp
public sealed class WillaphantProcessedMessage : Entity
{
    public long MailboxUidValidity { get; set; }
    public uint MessageUid { get; set; }
    public DateTimeOffset ProcessedAtUtc { get; set; }
    // Unique index on (MailboxUidValidity, MessageUid)
}
```

**UnparseableEmailReference** (unparseable emails that need manual paste)
```csharp
public sealed class UnparseableEmailReference : Entity
{
    public long MailboxUidValidity { get; set; }
    public uint MessageUid { get; set; }
    public string SubjectLine { get; set; } = string.Empty;  // max 500 chars
    public string FailureReason { get; set; } = string.Empty;
    public DateTimeOffset ReceivedAtUtc { get; set; }
    // Index on (MailboxUidValidity, MessageUid) for retry lookup
}
```

**WillaphantOrderReview** (manual review queue for parsed orders with unmatched SKUs)
```csharp
public sealed class WillaphantOrderReview : VersionedEntity
{
    public string OrderNumber { get; set; } = string.Empty;
    public DateOnly? OrderDate { get; set; }
    public DateOnly? ShipDate { get; set; }
    public string? RetailerName { get; set; }
    public string LineItemsJson { get; set; } = string.Empty;  // JSON array
    public string FailureReason { get; set; } = string.Empty;
    public DateTimeOffset ReceivedAtUtc { get; set; }
    // Unique index on OrderNumber
}
```

**No WillaphantSkuMapping needed** - Use existing `EntityMapping` table with:
- `Platform = "Willaphant"`
- `Account = ""` (Willaphant has no multi-account structure)
- `ExternalId = Willaphant SKU (normalized)`
- `OwnerType = "ProductVariant"`
- `InternalId = VariantId`

The existing `EntityMapping` infrastructure already supports confirmed SKU mappings for any platform, enforces uniqueness on (Platform, Account, ExternalId), and is used by catalog import workflows. Reusing this avoids creating a Willaphant-specific mapping table.

#### OrderSource Enum Extension

```csharp
public enum OrderSource
{
    Faire = 0,
    Etsy = 1,
    Willaphant = 2,  // NEW
}
```

No changes to `FaireOrder` or `FaireOrderLine` schemas are required. These entities already support multiple sources via the `Source` column and have a unique constraint on `(Source, OrderNumber)`.

**Source-Aware Filtering Verification:**
The existing codebase uses `Source == OrderSource.Faire` and `Source == OrderSource.Etsy` filters extensively:
- `FaireOrderSyncService` queries only `Source == OrderSource.Faire` when updating existing orders
- `EfFaireOrderCatalog` checks `Source == OrderSource.Etsy` for Etsy-specific remembered matches
- `EfShopifyOrderStore` filters `Source == OrderSource.Faire` when fetching orders for Shopify links
- `EfShopifyCommitmentContextStore` filters `Source == OrderSource.Faire` for Shopify-linked stock commitments

Adding `OrderSource.Willaphant` will NOT interfere with these filters. Each source is queried explicitly by value, ensuring:
- Willaphant orders are never updated by Faire sync service (filters by `Source == OrderSource.Faire`)
- Willaphant orders do not use Etsy-specific remembered match logic (filters by `Source == OrderSource.Etsy`)
- Willaphant orders are not included in Shopify-linked stock commitments (filters by `Source == OrderSource.Faire` with non-null `ShopifyOrderReference`)

**Unified Display and Planning:**
- `UnifiedOrders.FromImported()` already handles all non-Shopify orders via `FaireOrderApiClient.ListAsync()`, which returns orders with any `OrderSource` value
- Order Planning demand aggregation queries `FaireOrders` without source filtering, so Willaphant orders contribute demand naturally
- The `Marketplace` column in unified Orders will display "Willaphant" for `Source == OrderSource.Willaphant` using the existing `OrderSources.ChannelName()` utility (needs extension for Willaphant case)

### Data Flow

#### Automatic Sync Flow

```mermaid
sequenceDiagram
    participant HS as HostedService
    participant SS as SyncService
    participant IC as ImapClient
    participant Parser
    participant Matcher
    participant Import
    participant DB
    
    HS->>SS: RefreshScheduledAsync()
    activate SS
    SS->>SS: Acquire sync gate
    SS->>DB: Get LastMailboxUidValidity
    SS->>IC: Connect & Authenticate
    SS->>IC: Get current UIDVALIDITY
    alt UIDVALIDITY changed
        SS->>DB: Clear processed UIDs
        SS->>DB: Update LastMailboxUidValidity
    end
    SS->>IC: Fetch unread message UIDs
    SS->>DB: Filter out processed UIDs
    
    loop For each new UID
        SS->>IC: Fetch message body
        SS->>Parser: ParseEmailAsync(body)
        alt Parse success
            SS->>Matcher: MatchLinesToCatalogAsync(lines)
            alt All lines matched
                SS->>Import: ImportOrderAsync(order)
                alt Duplicate
                    Import-->>SS: Skipped
                else New order
                    Import->>DB: Insert FaireOrder + lines
                    Import-->>SS: Imported
                end
            else Unmatched/ambiguous
                SS->>DB: Insert WillaphantOrderReview
            end
        else Parse failure
            SS->>DB: Insert WillaphantOrderReview with error
        end
        SS->>DB: Insert WillaphantProcessedMessage(UID)
    end
    
    SS->>DB: Update WillaphantOrderSyncState (success)
    SS->>SS: Release sync gate
    deactivate SS
    SS-->>HS: RefreshResult(new, updated, skipped)
```

#### Manual Paste Flow

```mermaid
sequenceDiagram
    participant UI as Order Planning
    participant Parser
    participant Matcher
    participant Import
    participant DB
    
    UI->>UI: Owner pastes email
    UI->>Parser: ParseAndPreviewEmailAsync(body)
    Parser-->>UI: ParsedOrder (may have unmatched lines)
    UI->>UI: Display preview with SKU pickers
    UI->>UI: Owner selects SKUs for unmatched
    UI->>Import: ImportParsedOrderAsync(order, mappings)
    activate Import
    Import->>DB: Check existing order (dedupe)
    alt Duplicate found
        Import-->>UI: "Order WP-12345 already imported"
    else New order
        Import->>DB: Save WillaphantSkuMappings
        Import->>DB: Insert FaireOrder + lines (transaction)
        Import->>DB: Delete WillaphantOrderReview (if exists)
        Import-->>UI: Import success
    end
    deactivate Import
    UI->>UI: Redirect to unified Orders
```

## Components and Interfaces

The Willaphant email order integration introduces five core components:

1. **WillaphantOrderSyncService** - Coordinates email polling, parsing, matching, and import
2. **IWillaphantImapClient** - IMAP connection and message retrieval
3. **IWillaphantEmailParser** - HTML email parsing and order extraction
4. **ICatalogSkuMatcher** - SKU matching with catalog and confirmed mappings
5. **IOrderImporter** - Order insertion with deduplication and SKU mapping persistence

## Components

### 1. WillaphantOrderSyncService

**Responsibilities:**
- Poll IMAP mailbox for unread Willaphant notifications
- Coordinate email parsing, SKU matching, and order import
- Maintain sync state (last success, errors, UIDVALIDITY)
- Prevent concurrent syncs with semaphore
- Provide sync status for UI

**Key Methods:**

```csharp
public sealed class WillaphantOrderSyncService : IWillaphantOrderSync, IDisposable
{
    private readonly PenguinPlankDbContext _context;
    private readonly IWillaphantImapClient _imapClient;
    private readonly IWillaphantEmailParser _emailParser;
    private readonly ICatalogSkuMatcher _skuMatcher;
    private readonly IIdentifierGenerator _ids;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<WillaphantOrderSyncService> _logger;
    private readonly SemaphoreSlim _syncGate = new(1, 1);

    // Manual sync (Owner-only, enforced in application layer)
    public async Task<Result<WillaphantOrderRefreshResult>> RefreshAsync(
        ActorContext actor, CancellationToken cancellationToken);

    // Scheduled sync (no authorization)
    public async Task<Result<WillaphantOrderRefreshResult>> RefreshScheduledAsync(
        CancellationToken cancellationToken);

    // Sync status for UI
    public async Task<WillaphantOrderSyncStatus> GetSyncStatusAsync(
        CancellationToken cancellationToken);

    // Manual paste preview (no import)
    public async Task<Result<ParsedWillaphantOrder>> ParseAndPreviewEmailAsync(
        string emailBody, ActorContext actor, CancellationToken cancellationToken);

    // Confirm import from manual paste or review queue
    public async Task<Result<ImportOrderResult>> ImportParsedOrderAsync(
        ParsedWillaphantOrder order,
        Dictionary<int, Guid> linePositionToVariantId,  // line position -> selected VariantId
        ActorContext actor,
        CancellationToken cancellationToken);

    private async Task<Result<WillaphantOrderRefreshResult>> RefreshInternalAsync(
        CancellationToken cancellationToken);
    
    private async Task<List<WillaphantEmailMessage>> FetchNewMessagesAsync(
        CancellationToken cancellationToken);
    
    private async Task ProcessMessageBatchAsync(
        List<WillaphantEmailMessage> messages,
        WillaphantOrderRefreshResult result,
        CancellationToken cancellationToken);
    
    private async Task<bool> ProcessSingleMessageAsync(
        WillaphantEmailMessage message,
        WillaphantOrderRefreshResult result,
        CancellationToken cancellationToken);
}
```

**Sync Gate Behavior:**
- `RefreshAsync` and `RefreshScheduledAsync` acquire the gate with `WaitAsync(0)` (non-blocking)
- If the gate is already held, return `Result.Failure` with "Sync already running" message
- Release the gate in a `finally` block to ensure cleanup on exception
- `ParseAndPreviewEmailAsync` does NOT acquire the gate (read-only parsing)
- `ImportParsedOrderAsync` acquires the gate (database write transaction)

**Concurrency Scenarios:**
- Scheduled sync running + Owner clicks manual sync → Manual returns "already running" immediately
- Two Owners click manual sync simultaneously → Second returns "already running" immediately
- Owner pastes email while scheduled sync runs → Preview succeeds (no gate), import queues (waits for gate)
- Scheduled sync interval < sync duration → Next scheduled run queues behind current run (guaranteed by HostedService serial execution)

### 2. IWillaphantImapClient

**Responsibilities:**
- Establish IMAP connection with TLS
- Authenticate using stored credentials
- Fetch mailbox UIDVALIDITY
- Retrieve unread message UIDs matching Willaphant pattern
- Fetch message bodies by UID
- Handle connection failures and retries

**Interface:**

```csharp
public interface IWillaphantImapClient : IDisposable
{
    // Connect and authenticate
    Task<Result> ConnectAsync(CancellationToken cancellationToken);
    
    // Get current mailbox UIDVALIDITY (for cache invalidation)
    Task<Result<long>> GetUidValidityAsync(CancellationToken cancellationToken);
    
    // Fetch UIDs of unread messages matching Willaphant pattern
    // Filters by sender and subject regex
    Task<Result<IReadOnlyList<uint>>> FetchUnreadWillaphantUidsAsync(
        CancellationToken cancellationToken);
    
    // Fetch message body (HTML or plain text) by UID
    Task<Result<string>> FetchMessageBodyAsync(
        uint uid, CancellationToken cancellationToken);
    
    // Disconnect gracefully
    Task DisconnectAsync(CancellationToken cancellationToken);
}
```

**Implementation (MailKitWillaphantImapClient):**
- Uses MailKit library for IMAP operations
- Reads configuration from `WillaphantImapOptions`: server, port, username, password, folder (default "INBOX")
- Applies sender filter: `FROM "notifications@willaphant.com"` (configurable)
- Applies subject regex: `SUBJECT "New Order #WP-"` (configurable)
- Handles IMAP connection pooling (one connection per sync, disposed after batch)
- Logs IMAP errors without exposing credentials

**UID Validity Handling:**
- On `ConnectAsync`, fetches current UIDVALIDITY from the mailbox
- Compares with `WillaphantOrderSyncState.LastMailboxUidValidity`
- If UIDVALIDITY changed, the mailbox was reset (all UIDs are invalid)
- Clears all `WillaphantProcessedMessage` records for the old UIDVALIDITY
- Updates `LastMailboxUidValidity` to the new value
- Reprocesses all unread messages (they have new UIDs)

**Reconnect and Replay Safety:**
- Each sync creates a fresh IMAP connection (no persistent connection)
- If a sync fails mid-batch, processed UIDs are already marked in the database
- Next sync refetches all unread UIDs and filters out processed ones
- A message is never processed twice under the same UIDVALIDITY (UID is unique)
- A message may be reprocessed after a mailbox reset (UIDVALIDITY changed), but deduplication at the order level (by OrderNumber) prevents duplicate database inserts

### 3. WillaphantEmailParser

**Responsibilities:**
- Parse HTML-formatted Willaphant order notification emails
- Extract order number, dates, retailer name
- Extract line items (SKU, description, quantity, price)
- Validate required fields and return specific parse errors

**Interface:**

```csharp
public interface IWillaphantEmailParser
{
    Task<Result<ParsedWillaphantOrder>> ParseEmailAsync(
        string emailBody, CancellationToken cancellationToken);
}

public sealed record ParsedWillaphantOrder(
    string OrderNumber,
    DateOnly? OrderDate,
    DateOnly ShipDate,
    string? RetailerName,
    IReadOnlyList<ParsedLineItem> LineItems);

public sealed record ParsedLineItem(
    int Position,          // 1-indexed
    string? Sku,
    string Description,
    int Quantity,
    decimal UnitPrice);
```

**Parsing Strategy:**
- Use AngleSharp library to parse HTML DOM
- Locate order number via subject line regex or body element with known class/id
- Extract dates using multiple format patterns (MM/DD/YYYY, YYYY-MM-DD, etc.)
- Locate line-item table by known HTML structure (table class, header row text)
- Iterate table rows, extract cells by column position or header text
- Normalize SKU (trim, uppercase), description (trim), prices (parse decimal)

**Error Handling:**
- If order number cannot be extracted → Return `Result.Failure("Order number not found")`
- If ship date is missing or unparseable → Use order date + 7 days as fallback
- If a line item has no description → Use "Unknown Product"
- If quantity or price are unparseable → Return `Result.Failure("Line {Position}: Invalid quantity/price")`
- If no line items are found → Return `Result.Failure("No line items found")`

**Redacted Sample Email:**
The design includes a `willaphant-order-sample.html` file in `tests/TestData/` with a realistic HTML structure but anonymized data:

```html
<!DOCTYPE html>
<html>
<body>
  <h2>New Order #WP-12345</h2>
  <p><strong>Order Date:</strong> 12/01/2026</p>
  <p><strong>Ship By:</strong> 12/15/2026</p>
  <p><strong>Retailer:</strong> Sample Store LLC</p>
  <table class="order-items">
    <thead>
      <tr><th>SKU</th><th>Product</th><th>Qty</th><th>Price</th></tr>
    </thead>
    <tbody>
      <tr><td>PP-BOARD-01</td><td>Walnut Cutting Board 12x18</td><td>5</td><td>$45.00</td></tr>
      <tr><td>PP-SPOON-02</td><td>Cherry Serving Spoon</td><td>10</td><td>$18.00</td></tr>
      <tr><td></td><td>Custom Engraved Plaque</td><td>1</td><td>$125.00</td></tr>
    </tbody>
  </table>
</body>
</html>
```

### 4. CatalogSkuMatcher

**Responsibilities:**
- Match Willaphant SKUs to catalog ProductVariants
- Check confirmed SKU mappings first
- Perform exact SKU lookup in catalog
- Identify unmatched and ambiguous matches
- Return match results with specific line-level errors

**Interface:**

```csharp
public interface ICatalogSkuMatcher
{
    Task<MatchResult> MatchLinesToCatalogAsync(
        IReadOnlyList<ParsedLineItem> lines,
        CancellationToken cancellationToken);
}

public sealed record MatchResult(
    Dictionary<int, Guid> MatchedLines,        // Position -> VariantId
    Dictionary<int, string> UnmatchedReasons); // Position -> Reason (e.g., "SKU not found", "No SKU provided")
```

**Matching Algorithm:**

```csharp
public async Task<MatchResult> MatchLinesToCatalogAsync(
    IReadOnlyList<ParsedLineItem> lines,
    CancellationToken cancellationToken)
{
    var matched = new Dictionary<int, Guid>();
    var unmatched = new Dictionary<int, string>();
    
    // Load confirmed mappings from EntityMapping table
    string[] skus = lines.Select(l => l.Sku).OfType<string>().ToArray();
    Dictionary<string, Guid> confirmedMappings = await _context.EntityMappings
        .Where(m => m.Platform == "Willaphant" 
                 && m.OwnerType == "ProductVariant" 
                 && skus.Contains(m.ExternalId))
        .ToDictionaryAsync(m => m.ExternalId, m => m.InternalId, cancellationToken);
    
    // Load catalog variants
    Dictionary<string, List<Guid>> catalogVariants = await _context.ProductVariants
        .Where(v => skus.Contains(v.Sku))
        .GroupBy(v => v.Sku)
        .ToDictionaryAsync(g => g.Key, g => g.Select(v => v.Id).ToList(), cancellationToken);
    
    foreach (var line in lines)
    {
        if (string.IsNullOrWhiteSpace(line.Sku))
        {
            unmatched[line.Position] = "No SKU provided";
            continue;
        }
        
        string normalizedSku = line.Sku.Trim().ToUpperInvariant();
        
        // Check confirmed mappings first (EntityMapping)
        if (confirmedMappings.TryGetValue(normalizedSku, out Guid confirmedVariantId))
        {
            matched[line.Position] = confirmedVariantId;
            continue;
        }
        
        // Check catalog
        if (!catalogVariants.TryGetValue(normalizedSku, out List<Guid>? variantIds))
        {
            unmatched[line.Position] = $"SKU '{normalizedSku}' not found in catalog";
            continue;
        }
        
        if (variantIds.Count > 1)
        {
            unmatched[line.Position] = $"SKU '{normalizedSku}' matches {variantIds.Count} variants (ambiguous)";
            continue;
        }
        
        matched[line.Position] = variantIds[0];
    }
    
    return new MatchResult(matched, unmatched);
}
```

### 5. OrderImporter

**Responsibilities:**
- Deduplicate by (OrderSource, OrderNumber)
- Insert FaireOrder and FaireOrderLine records
- Save confirmed SKU mappings
- Delete corresponding WillaphantOrderReview entry (if exists)
- Execute all operations in a single database transaction

**Interface:**

```csharp
public interface IOrderImporter
{
    Task<Result<ImportOrderResult>> ImportOrderAsync(
        ParsedWillaphantOrder order,
        Dictionary<int, Guid> linePositionToVariantId,
        Dictionary<int, (string Sku, Guid VariantId)> newSkuMappings,
        ActorContext actor,
        CancellationToken cancellationToken);
}

public sealed record ImportOrderResult(
    Guid OrderId,
    bool WasNewOrder,  // false if duplicate
    int LineCount);
```

**Import Logic:**

```csharp
public async Task<Result<ImportOrderResult>> ImportOrderAsync(
    ParsedWillaphantOrder order,
    Dictionary<int, Guid> linePositionToVariantId,
    Dictionary<int, (string Sku, Guid VariantId)> newSkuMappings,
    ActorContext actor,
    CancellationToken cancellationToken)
{
    using var transaction = await _context.Database.BeginTransactionAsync(cancellationToken);
    
    try
    {
        // Check for duplicate
        FaireOrder? existing = await _context.FaireOrders
            .Where(o => o.Source == OrderSource.Willaphant && o.OrderNumber == order.OrderNumber)
            .SingleOrDefaultAsync(cancellationToken);
        
        if (existing is not null)
        {
            await transaction.CommitAsync(cancellationToken);
            return Result.Success(new ImportOrderResult(existing.Id, WasNewOrder: false, 0));
        }
        
        // Save new SKU mappings to EntityMapping table
        foreach (var (position, (sku, variantId)) in newSkuMappings)
        {
            string normalizedSku = sku.Trim().ToUpperInvariant();
            
            // Check if mapping already exists (may have been created by another concurrent import)
            bool exists = await _context.EntityMappings
                .AnyAsync(m => m.Platform == "Willaphant" 
                            && m.ExternalId == normalizedSku 
                            && m.OwnerType == "ProductVariant", 
                          cancellationToken);
            
            if (!exists)
            {
                var mapping = new EntityMapping
                {
                    Id = _ids.NewId(),
                    ConnectionId = Guid.Empty,  // No IntegrationConnection for email-based mappings
                    Platform = "Willaphant",
                    Account = "",  // Willaphant has no account structure
                    ExternalId = normalizedSku,
                    OwnerType = "ProductVariant",
                    InternalId = variantId,
                    CreatedAtUtc = _timeProvider.GetUtcNow(),
                    UpdatedAtUtc = _timeProvider.GetUtcNow()
                };
                _context.EntityMappings.Add(mapping);
            }
        }
        
        // Insert order
        DateTimeOffset now = _timeProvider.GetUtcNow();
        var faireOrder = new FaireOrder
        {
            Id = _ids.NewId(),
            Source = OrderSource.Willaphant,
            OrderNumber = order.OrderNumber,
            OrderDate = order.OrderDate ?? DateOnly.FromDateTime(now.UtcDateTime),
            ShipDate = order.ShipDate,
            RetailerName = order.RetailerName,
            RetailerNameSetManually = false,
            ShippedAtUtc = null,
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        };
        _context.FaireOrders.Add(faireOrder);
        
        // Insert lines
        foreach (var line in order.LineItems)
        {
            var faireOrderLine = new FaireOrderLine
            {
                Id = _ids.NewId(),
                FaireOrderId = faireOrder.Id,
                Position = line.Position,
                Sku = line.Sku?.Trim(),
                Description = line.Description,
                Quantity = line.Quantity,
                UnitPrice = line.UnitPrice,
                VariantId = linePositionToVariantId.GetValueOrDefault(line.Position),
                MatchVerifiedAtUtc = null,
                CreatedAtUtc = now,
                UpdatedAtUtc = now
            };
            _context.FaireOrderLines.Add(faireOrderLine);
        }
        
        // Delete from review queue (if present)
        WillaphantOrderReview? reviewItem = await _context.WillaphantOrderReviews
            .Where(r => r.OrderNumber == order.OrderNumber)
            .SingleOrDefaultAsync(cancellationToken);
        if (reviewItem is not null)
        {
            _context.WillaphantOrderReviews.Remove(reviewItem);
        }
        
        await _context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        
        return Result.Success(new ImportOrderResult(
            faireOrder.Id,
            WasNewOrder: true,
            order.LineItems.Count));
    }
    catch (DbUpdateException ex) when (ex.InnerException is SqlException sqlEx && sqlEx.Number == 2627)
    {
        // Unique constraint violation (race condition: another sync imported the same order)
        await transaction.RollbackAsync(cancellationToken);
        // Re-fetch the existing order to return its ID
        FaireOrder? existing = await _context.FaireOrders
            .Where(o => o.Source == OrderSource.Willaphant && o.OrderNumber == order.OrderNumber)
            .SingleAsync(cancellationToken);
        return Result.Success(new ImportOrderResult(existing.Id, WasNewOrder: false, 0));
    }
}
```

## User Interface

### Orders Page Enhancements

**Sync Button:**
Add a "Sync Willaphant" button alongside existing "Refresh Shopify" and "Sync Faire" buttons.

```razor
<button id="orders-sync-willaphant" type="button" 
        class="btn btn-primary btn-sm" 
        disabled="@_willaphantSyncInProgress" 
        @onclick="SyncWillaphantAsync">
    @(_willaphantSyncInProgress ? "Syncing..." : "Sync Willaphant")
</button>
```

**Sync Status Row:**
Add a Willaphant status row below the Shopify status row:

```razor
<div class="row align-items-center mb-2">
    <div class="col-auto">
        <span class="badge text-bg-secondary">Willaphant</span>
    </div>
    <div class="col">
        @if (_willaphantSyncStatus?.LastSuccessfulSyncUtc is DateTimeOffset lastSync)
        {
            <span class="text-muted small">Last synced: @FormatTimeAgo(lastSync)</span>
        }
        else
        {
            <span class="text-muted small">Never synced</span>
        }
        @if (_willaphantSyncStatus?.PendingReviewCount > 0)
        {
            <a href="willaphant-review" class="ms-2 small">
                @_willaphantSyncStatus.PendingReviewCount orders awaiting review
            </a>
        }
    </div>
    @if (_willaphantSyncStatus?.LastErrorMessage is not null)
    {
        <div class="col-12">
            <div class="alert alert-warning py-1 small mb-0 mt-1">
                <strong>Sync error:</strong> @_willaphantSyncStatus.LastErrorMessage
            </div>
        </div>
    }
</div>
```

**Unified Order List:**
No changes required. Willaphant orders are returned by `FaireOrderApiClient.ListAsync()` with `Source = OrderSource.Willaphant` and appear in the existing order table with `Marketplace = "Willaphant"`.

### Willaphant Review Queue Page

**New page:** `/willaphant-review` (Owner-only)

**Layout:**
- Header: "Willaphant Orders Awaiting Review"
- Count badge: "{count} orders"
- For each order in the queue:
  - Order number, retailer, ship date
  - Failure reason (highlighted)
  - Line items table with columns: Position, SKU, Description, Qty, Price, Catalog Match
  - For unmatched lines: SKU search/select dropdown (ProductVariant picker)
  - "Confirm Import" button (enabled when all lines have a VariantId)
  - "Discard" button to remove from queue

**Confirm Import Flow:**
1. Owner selects ProductVariants for unmatched lines
2. Click "Confirm Import"
3. Call `WillaphantOrderSyncService.ImportParsedOrderAsync()` with selected mappings
4. If successful: remove order from review queue, show success toast, redirect to unified Orders
5. If duplicate: show "Order already imported" message (no error)

### Order Planning Manual Paste

**Location:** Add a collapsible section at the top of the Order Planning page (above existing order list)

**UI:**
```razor
<div class="card mb-3">
    <div class="card-header">
        <button class="btn btn-link" type="button" @onclick="() => _showPasteSection = !_showPasteSection">
            Paste Willaphant Email
            <span class="badge text-bg-secondary">Manual Fallback</span>
        </button>
    </div>
    @if (_showPasteSection)
    {
        <div class="card-body">
            <textarea id="willaphant-email-paste" 
                      class="form-control font-monospace small" 
                      rows="10" 
                      placeholder="Paste the full Willaphant order notification email here (HTML or plain text)"
                      @bind="_pastedEmailBody"></textarea>
            <button class="btn btn-primary mt-2" @onclick="PreviewPastedEmailAsync">
                Preview Order
            </button>
            @if (_parsedOrder is not null)
            {
                <div class="mt-3">
                    <h5>Extracted Order: @_parsedOrder.OrderNumber</h5>
                    <p>Ship Date: @_parsedOrder.ShipDate, Retailer: @(_parsedOrder.RetailerName ?? "Unknown")</p>
                    <table class="table table-sm">
                        <thead>
                            <tr><th>Pos</th><th>SKU</th><th>Description</th><th>Qty</th><th>Price</th><th>Catalog Match</th></tr>
                        </thead>
                        <tbody>
                            @foreach (var line in _parsedOrder.LineItems)
                            {
                                <tr>
                                    <td>@line.Position</td>
                                    <td>@line.Sku</td>
                                    <td>@line.Description</td>
                                    <td>@line.Quantity</td>
                                    <td>@line.UnitPrice.ToString("C")</td>
                                    <td>
                                        @if (_matchResult.MatchedLines.ContainsKey(line.Position))
                                        {
                                            <span class="badge text-bg-success">Matched</span>
                                        }
                                        else
                                        {
                                            <ProductVariantPicker @bind-SelectedVariantId="_selectedVariants[line.Position]" />
                                            <span class="text-warning small">@_matchResult.UnmatchedReasons[line.Position]</span>
                                        }
                                    </td>
                                </tr>
                            }
                        </tbody>
                    </table>
                    <button class="btn btn-success" 
                            disabled="@(!AllLinesMatched)" 
                            @onclick="ConfirmManualImportAsync">
                        Confirm Import
                    </button>
                </div>
            }
        </div>
    }
</div>
```

**Flow:**
1. Owner pastes email body, clicks "Preview Order"
2. Call `WillaphantOrderSyncService.ParseAndPreviewEmailAsync()`
3. Display extracted order with match status for each line
4. Owner selects ProductVariants for unmatched lines
5. Click "Confirm Import" → call `ImportParsedOrderAsync()` with selected mappings
6. Redirect to unified Orders showing newly imported order

## Configuration and Credentials

### Credential Storage

**Location:** `%LOCALAPPDATA%\PenguinPlank\willaphant-mailbox.json`

**Format:**
```json
{
  "imapServer": "imap.gmail.com",
  "port": 993,
  "useSsl": true,
  "username": "wholesale@penguinplank.com",
  "password": "app-specific-password-here",
  "folder": "INBOX",
  "senderFilter": "notifications@willaphant.com",
  "subjectPattern": "^New Order #WP-"
}
```

**Security:**
- File permissions: Read-only to current user (Windows ACL set by PowerShell script)
- Password stored in plain text (acceptable for local dev; production would use Windows Credential Manager or Azure Key Vault)
- Password never logged, never exposed in API responses, never persisted in database

### PowerShell Setup Script

**File:** `scripts/Set-WillaphantMailbox.ps1`

```powershell
param(
    [Parameter(Mandatory=$true)]
    [string]$ImapServer,
    
    [Parameter(Mandatory=$true)]
    [int]$Port = 993,
    
    [Parameter(Mandatory=$true)]
    [string]$Username,
    
    [Parameter(Mandatory=$true)]
    [string]$Password,
    
    [string]$Folder = "INBOX",
    [string]$SenderFilter = "notifications@willaphant.com",
    [string]$SubjectPattern = "^New Order #WP-"
)

$credentialDir = "$env:LOCALAPPDATA\PenguinPlank"
$credentialPath = "$credentialDir\willaphant-mailbox.json"

if (!(Test-Path $credentialDir)) {
    New-Item -ItemType Directory -Path $credentialDir | Out-Null
}

$config = @{
    imapServer = $ImapServer
    port = $Port
    useSsl = $true
    username = $Username
    password = $Password
    folder = $Folder
    senderFilter = $SenderFilter
    subjectPattern = $SubjectPattern
} | ConvertTo-Json

Set-Content -Path $credentialPath -Value $config -Encoding UTF8

# Restrict file permissions (Windows)
$acl = Get-Acl $credentialPath
$acl.SetAccessRuleProtection($true, $false)
$rule = New-Object System.Security.AccessControl.FileSystemAccessRule(
    [System.Security.Principal.WindowsIdentity]::GetCurrent().Name,
    "FullControl",
    "Allow"
)
$acl.SetAccessRule($rule)
Set-Acl -Path $credentialPath -AclObject $acl

Write-Host "Willaphant mailbox credentials saved to $credentialPath" -ForegroundColor Green
Write-Host "Restart the API server to apply the new configuration." -ForegroundColor Yellow
```

**Usage:**
```powershell
.\scripts\Set-WillaphantMailbox.ps1 `
    -ImapServer "imap.gmail.com" `
    -Port 993 `
    -Username "wholesale@penguinplank.com" `
    -Password "app-specific-password-here"
```

### Application Configuration

**appsettings.json:**
```json
{
  "Willaphant": {
    "OrderSyncIntervalMinutes": 15,
    "OrderSyncStartDelaySeconds": 30,
    "MaxMessagesPerPoll": 50
  }
}
```

**WillaphantOptions.cs:**
```csharp
public sealed class WillaphantOptions
{
    public int OrderSyncIntervalMinutes { get; set; } = 15;
    public int OrderSyncStartDelaySeconds { get; set; } = 30;
    public int MaxMessagesPerPoll { get; set; } = 50;
}
```

**Service Registration (Program.cs):**
```csharp
builder.Services.Configure<WillaphantOptions>(builder.Configuration.GetSection("Willaphant"));
builder.Services.AddSingleton<IWillaphantImapClient, MailKitWillaphantImapClient>();
builder.Services.AddScoped<IWillaphantEmailParser, WillaphantEmailParser>();
builder.Services.AddScoped<ICatalogSkuMatcher, CatalogSkuMatcher>();
builder.Services.AddScoped<IOrderImporter, OrderImporter>();
builder.Services.AddScoped<IWillaphantOrderSync, WillaphantOrderSyncService>();
builder.Services.AddHostedService<WillaphantOrderSyncHostedService>();
```

**HostedService Activation:**
The `WillaphantOrderSyncHostedService` checks for credential file existence at startup. If the file is missing or malformed:
- Log warning: "Willaphant mailbox not configured; automatic sync is disabled"
- Skip polling (do not throw exception)
- Manual sync button shows "Email not configured" error when clicked

## Error Handling

### Connection Failures

**Scenario:** IMAP server unreachable, authentication failure, network timeout

**Handling:**
1. Catch `ImapException` or `SocketException` in `IWillaphantImapClient.ConnectAsync()`
2. Return `Result.Failure(ErrorCode.WillaphantSyncFailed, "IMAP connection failed: {exception.Message}")`
3. `WillaphantOrderSyncService` updates `WillaphantOrderSyncState`:
   - `LastAttemptUtc` = now
   - `LastErrorMessage` = error message (truncated to 2000 chars)
   - `LastErrorAtUtc` = now
   - `LastSuccessfulSyncUtc` unchanged
4. HostedService logs the error and continues (next scheduled poll retries)
5. Orders page sync status row displays the error message

**User Recovery:**
- Check IMAP credentials with `.\scripts\Set-WillaphantMailbox.ps1 -Username ... -Password ...`
- Verify IMAP server address and port
- Test connection manually with an IMAP client (Thunderbird, Outlook)
- Click "Sync Willaphant" button to retry immediately (or wait for next scheduled poll)

### Parse Failures

**Scenario:** Malformed email HTML, missing order number, unparseable dates/prices

**Handling:**
1. `WillaphantEmailParser.ParseEmailAsync()` returns `Result.Failure("Order number not found")` or specific parse error
2. `WillaphantOrderSyncService` inserts a `WillaphantOrderReview` record:
   - `OrderNumber` = extracted if possible, else "UNKNOWN-{MessageUid}"
   - `LineItemsJson` = empty or partial data
   - `FailureReason` = parse error message
   - `ReceivedAtUtc` = now
3. Mark message UID as processed (do not retry parse on next poll)
4. Continue processing remaining messages in the batch
5. Orders page sync status row shows link: "{count} orders awaiting review"

**User Recovery:**
- Navigate to `/willaphant-review`
- View the parse error message
- If order number is unknown: manually paste the email in Order Planning (bypass review queue)
- If order number is known but data is incomplete: view extracted fields, fill in missing data via manual entry (future enhancement: allow editing parsed fields in review queue)
- If email is fundamentally unparseable: discard from review queue, manually enter order in Order Planning

### SKU Match Failures

**Scenario:** Willaphant SKU not found in catalog, ambiguous matches, missing SKU

**Handling:**
1. `CatalogSkuMatcher.MatchLinesToCatalogAsync()` returns `MatchResult` with `UnmatchedReasons` dictionary
2. If any line is unmatched, `WillaphantOrderSyncService` routes entire order to review queue:
   - Insert `WillaphantOrderReview` with `LineItemsJson` containing all lines (matched and unmatched)
   - `FailureReason` = "SKU matching incomplete: Line 2: SKU 'ABC123' not found in catalog; Line 3: No SKU provided"
   - Mark message UID as processed
3. Continue processing remaining messages
4. Orders page shows link: "{count} orders awaiting review"

**User Recovery:**
- Navigate to `/willaphant-review`
- View unmatched lines with specific error reasons
- For each unmatched line, search catalog and select the correct ProductVariant
- Click "Confirm Import"
- System saves SKU mappings for future automatic imports
- Order moves from review queue to unified Orders

**Future Automatic Import:**
Next time an order arrives with the same SKU, `CatalogSkuMatcher` checks `WillaphantSkuMappings` first and finds the confirmed mapping, allowing automatic import without manual review.

### Database Constraint Violations

**Scenario:** Unique constraint on (OrderSource, OrderNumber) violated due to race condition

**Handling:**
1. `OrderImporter.ImportOrderAsync()` attempts insert in a transaction
2. If `DbUpdateException` with SQL error 2627 (unique constraint violation):
   - Rollback transaction
   - Re-fetch existing order from database to get its ID
   - Return `ImportOrderResult(existingOrder.Id, WasNewOrder: false, 0)`
3. Caller treats as duplicate (expected behavior, not an error)
4. Sync result increments `SkippedCount` instead of `NewCount`

**Scenarios:**
- Two Owners click "Sync Willaphant" simultaneously → Both polls fetch same unread messages → Second import catches constraint violation
- Scheduled sync runs while Owner confirms manual paste → Race condition → One import succeeds, other is treated as duplicate
- Owner pastes email that was just imported by automatic sync → Duplicate detection → "Order already imported" message

## Testing Strategy

### Unit Tests

**WillaphantEmailParser Tests:**
- Parse valid HTML sample → verify all fields extracted
- Parse HTML with missing order number → verify failure
- Parse HTML with unparseable dates → verify fallback logic
- Parse HTML with no line items → verify failure
- Parse HTML with missing SKU in one line → verify line marked as unmatched

**CatalogSkuMatcher Tests:**
- All SKUs match one variant each → verify all matched
- One SKU not found in catalog → verify unmatched reason
- One SKU matches multiple variants → verify ambiguous reason
- One line has no SKU → verify unmatched reason
- Confirmed mapping exists for SKU → verify matched via mapping (not catalog lookup)

**OrderImporter Tests:**
- Import new order → verify FaireOrder and FaireOrderLine inserted
- Import duplicate order → verify no insert, WasNewOrder=false
- Import with new SKU mappings → verify WillaphantSkuMappings inserted
- Import with existing review item → verify review item deleted

**WillaphantOrderSyncService Tests (with mocks):**
- Scheduled sync with valid emails → verify orders imported
- Manual sync while scheduled running → verify "already running" error
- IMAP connection failure → verify sync state updated with error
- Parse failure → verify order routed to review queue
- SKU match failure → verify order routed to review queue

### Integration Tests

**Email Parsing Integration:**
- Load redacted sample HTML from `tests/TestData/willaphant-order-sample.html`
- Parse and verify extracted fields match expected values
- Insert sample order into test database → verify unique constraint enforced

**Deduplication Integration:**
- Insert order via automatic sync (mocked IMAP)
- Paste same email in Order Planning → verify duplicate detected
- Confirm import from review queue → verify duplicate detected if order already imported

**Review Queue Integration:**
- Route order to review with unmatched SKU
- Confirm import with selected ProductVariant
- Verify order inserted in `FaireOrders`, review item deleted, SKU mapping saved

### Manual Verification Walkthrough

**Setup:**
1. Run `.\scripts\Set-WillaphantMailbox.ps1` with test credentials (personal Gmail with app-specific password)
2. Send test email to the mailbox with Willaphant HTML structure (use redacted sample)
3. Start API server: `dotnet run --project src\PenguinPlank.Api`
4. Open browser to `http://localhost:5156/orders`

**Automatic Import Verification:**
1. Wait 30 seconds for initial sync delay
2. Verify sync status row shows "Last synced: moments ago"
3. Verify new Willaphant order appears in unified order list with Marketplace="Willaphant"
4. Navigate to Order Planning → verify order contributes demand to variant quantities
5. Send second email with same order number → verify duplicate skipped (sync status shows 0 new orders)

**Manual Review Verification:**
1. Send email with unknown SKU (not in catalog)
2. Wait for sync → verify order routed to review queue
3. Navigate to `/willaphant-review` → verify order appears with "SKU not found" error
4. Select correct ProductVariant from dropdown
5. Click "Confirm Import" → verify order moves to unified Orders
6. Send another email with the same SKU → verify automatic import (confirmed mapping reused)

**Manual Paste Verification:**
1. Copy redacted sample HTML
2. Navigate to Order Planning → expand "Paste Willaphant Email" section
3. Paste HTML, click "Preview Order" → verify extracted fields displayed
4. If unmatched lines, select ProductVariants
5. Click "Confirm Import" → verify order appears in unified Orders
6. Paste same email again → verify "Order already imported" message

**Error Handling Verification:**
1. Stop API server, rename credential file
2. Start API server → verify log message "Willaphant mailbox not configured"
3. Click "Sync Willaphant" button → verify "Email not configured" error
4. Restore credential file, restart server → verify automatic sync resumes

## Rollout and Activation

### Draft PR Checklist

**Required for PR:**
- [ ] All migrations committed (WillaphantOrderSyncState, WillaphantProcessedMessage, WillaphantOrderReview, WillaphantSkuMapping)
- [ ] OrderSource enum extended with Willaphant=2
- [ ] WillaphantOrderSyncService implementation
- [ ] MailKitWillaphantImapClient implementation
- [ ] WillaphantEmailParser implementation
- [ ] CatalogSkuMatcher implementation
- [ ] OrderImporter implementation
- [ ] WillaphantOrderSyncHostedService implementation
- [ ] Orders page UI: Sync button, status row
- [ ] Willaphant review queue page
- [ ] Order Planning manual paste section
- [ ] Set-WillaphantMailbox.ps1 script
- [ ] Redacted sample email in tests/TestData/
- [ ] Unit tests (parser, matcher, importer)
- [ ] Integration tests (parsing, deduplication, review queue)
- [ ] Setup documentation (README or PR description)
- [ ] Verification walkthrough documentation

**Not Required for Initial PR:**
- Live mailbox credentials (Owner configures after merge)
- Real Willaphant emails (use redacted sample for testing)
- Automatic sync enabled (activation is opt-in)

### Activation Steps (Post-Merge)

1. **Configure mailbox:**
   ```powershell
   .\scripts\Set-WillaphantMailbox.ps1 `
       -ImapServer "imap.gmail.com" `
       -Port 993 `
       -Username "wholesale@penguinplank.com" `
       -Password "app-specific-password"
   ```

2. **Apply database migration:**
   ```powershell
   dotnet ef database update --project src\PenguinPlank.Infrastructure --startup-project src\PenguinPlank.Api
   ```

3. **Restart API server:**
   - Automatic sync starts after 30-second delay
   - Check logs for "Willaphant order sync completed" message

4. **Verify first sync:**
   - Open `/orders` in browser
   - Check sync status row for last sync time
   - Verify any pending orders appear in unified list or review queue

5. **Monitor for first week:**
   - Check sync status daily for errors
   - Review any orders in review queue
   - Confirm catalog SKU mappings for common products

### Disabling Sync (If Needed)

**Temporary disable:**
- Rename credential file: `Rename-Item "$env:LOCALAPPDATA\PenguinPlank\willaphant-mailbox.json" -NewName "willaphant-mailbox.json.disabled"`
- Restart API server → automatic sync skips polling, manual sync shows "Email not configured"

**Permanent disable:**
- Delete credential file
- Set `Willaphant:OrderSyncIntervalMinutes` to 0 in appsettings.json (disables HostedService entirely)

## Open Questions and Future Enhancements

### Open Questions for Implementation

1. **IMAP IDLE vs. Periodic Polling:** Should we use IMAP IDLE (push notifications) or stick with 15-minute polling? IDLE reduces latency but requires persistent connection. **Recommendation:** Start with 15-minute polling for consistency with Faire/Shopify; add IDLE as optional enhancement.

2. **Mailbox Folder:** Should we require a dedicated folder (e.g., "Willaphant Orders") or use INBOX with filtering? **Recommendation:** Default to INBOX, make folder configurable; provide setup instructions for creating Gmail filter to auto-label Willaphant emails.

3. **Email Format Variations:** Willaphant might change email HTML structure over time. Should we support multiple parser versions? **Recommendation:** Start with one parser for current format; log parse failures with email subject lines to detect format changes; add parser version selection as future enhancement.

4. **Retailer Name Extraction:** If retailer name is not in email, should we look it up via external Willaphant API? **Recommendation:** No, keep integration read-only; allow Owner to set retailer name manually in review queue or after import (reuse existing "Set Retailer Name" functionality from Faire orders).

### Future Enhancements

1. **Retry Failed Parse:**
   - Add "Re-parse Email" button in review queue
   - Owner can fix parser bugs, deploy new version, re-parse without needing original email

2. **Edit Parsed Data in Review Queue:**
   - Allow Owner to correct extracted dates, quantities, prices before confirming import
   - Useful when parser extracts wrong values due to email format variation

3. **Bulk SKU Mapping:**
   - Import CSV of Willaphant SKU → Catalog SKU mappings
   - Useful for large initial mapping or bulk catalog updates

4. **Email Forwarding Integration:**
   - Instead of polling mailbox, provide a webhook endpoint for email forwarding services (SendGrid Inbound Parse, Mailgun Routes)
   - Owner forwards Willaphant emails to `willaphant@orders.penguinplank.com` → system parses and imports immediately

5. **Multiple Email Accounts:**
   - Support multiple Willaphant accounts (different retailers)
   - Configure separate IMAP credentials per account
   - Tag orders with account identifier

6. **Historical Email Import:**
   - Provide "Import Historical Emails" button that processes all emails in a date range
   - Useful for initial setup or catching up after mailbox credential change

7. **Willaphant API Integration (Future):**
   - If Willaphant releases a seller API, replace email polling with API calls
   - Keep email parsing as fallback for API outages

## Correctness Properties

This feature does not introduce property-based tests. The behavior is deterministic (parse, match, insert) with clear examples and edge cases covered by unit and integration tests:

- **Example tests:** Valid email import, duplicate detection, manual paste
- **Edge case tests:** Missing order number, unparseable dates, ambiguous SKU match, constraint violation race
- **Integration tests:** End-to-end deduplication across all paths, review queue workflow, confirmed mapping reuse

The testing strategy focuses on observable behavior (order inserted, review item created, error message correct) using fixed redacted samples and controlled catalog data.

## Verification Approach

**Automated Checks:**
- Build succeeds with no warnings
- All unit tests pass (parser, matcher, importer, sync service with mocks)
- All integration tests pass (parsing sample, deduplication, review queue)
- Database migration applies cleanly
- Application starts without errors (credential file optional)

**Manual Walkthrough (using redacted sample):**

**1. Basic Import Verification:**
1. Configure test mailbox → Send redacted sample email → Verify automatic import
2. Send duplicate email → Verify skipped (not re-imported)
3. Remove credentials → Verify graceful degradation (sync disabled, button shows error)
4. Restore credentials → Verify automatic sync resumes

**2. Explicit Deduplication Walkthrough:**

This walkthrough verifies that an order with an unknown SKU queued for review, then pasted and confirmed in Order Planning, results in one order and counts demand once.

**Setup:**
- Start with clean database (no existing Willaphant orders)
- Redacted sample email has order number "WP-12345" with 3 line items
- Line 3 has SKU "PP-CUSTOM-01" that does not exist in catalog

**Step 1: Queue email with unknown SKU (automatic sync)**
1. Send redacted sample email to configured mailbox
2. Wait 30 seconds for automatic sync
3. **Verify:** Sync status shows "Last synced: moments ago"
4. **Verify:** `WillaphantOrderReview` table contains one record with `OrderNumber = "WP-12345"`
5. **Verify:** `FailureReason = "Line 3: SKU 'PP-CUSTOM-01' not found in catalog"`
6. **Verify:** `WillaphantProcessedMessage` table contains the email's MessageUid
7. **Verify:** `FaireOrders` table contains zero Willaphant orders (order not imported yet)
8. **Verify:** Orders page shows link "1 order awaiting review"

**Step 2: Paste same email into Order Planning**
1. Navigate to Order Planning page
2. Expand "Paste Willaphant Email" section
3. Copy redacted sample HTML and paste into textarea
4. Click "Preview Order"
5. **Verify:** Extracted order displays with OrderNumber "WP-12345"
6. **Verify:** Lines 1-2 show "Matched" badge (SKUs exist in catalog)
7. **Verify:** Line 3 shows SKU picker with error "SKU 'PP-CUSTOM-01' not found in catalog"

**Step 3: Resolve SKU and confirm import**
1. In Line 3 SKU picker, search for and select correct ProductVariant (e.g., "Custom Plaque")
2. Click "Confirm Import" button
3. **Verify:** Success message: "Order WP-12345 imported successfully"
4. **Verify:** Redirect to unified Orders page

**Step 4: Verify single order and demand**
1. **Verify:** `FaireOrders` table contains exactly one Willaphant order with `OrderNumber = "WP-12345"`
2. **Verify:** `FaireOrderLines` table contains exactly 3 lines for this order
3. **Verify:** Line 3 has `VariantId` set to the selected ProductVariant
4. **Verify:** `WillaphantOrderReview` table is now empty (review item was deleted)
5. **Verify:** `EntityMappings` table contains one mapping: `(Platform="Willaphant", ExternalId="PP-CUSTOM-01", InternalId=selected VariantId)`
6. Navigate to Orders page → **Verify:** One Willaphant order appears with Marketplace="Willaphant", OrderNumber="WP-12345"
7. Navigate to Order Planning → **Verify:** Selected variant's demand count includes this order's quantity exactly once

**Step 5: Attempt re-import (verify duplicate prevention)**
1. Navigate back to Order Planning "Paste Willaphant Email" section
2. Paste the same redacted sample email again
3. Click "Preview Order"
4. Click "Confirm Import"
5. **Verify:** Message displays: "Order WP-12345 is already imported"
6. **Verify:** No new order inserted in `FaireOrders`
7. **Verify:** Demand count in Order Planning unchanged

**Step 6: Automatic sync skips duplicate**
1. Send the same redacted sample email to mailbox again (simulating duplicate notification)
2. Wait for automatic sync
3. **Verify:** Sync status shows "0 new orders, 0 updated orders"
4. **Verify:** New MessageUid added to `WillaphantProcessedMessage` (email was processed)
5. **Verify:** Still only one Willaphant order in `FaireOrders`
6. **Verify:** Demand count unchanged

**Success Criteria:**
- Review queue contained order after automatic sync
- Manual paste detected order in review queue
- Import confirmation removed review item and created single order
- Confirmed SKU mapping was saved to EntityMappings
- Duplicate attempts (re-paste, re-sync) detected existing order
- Demand counted exactly once across all workflows

**Verification Documentation:**
Detailed walkthrough in PR description with screenshots showing:
- Orders page with Willaphant sync button and status row
- Unified order list with Willaphant order
- Review queue page with unmatched SKU
- Order Planning manual paste section
- Sync state after successful/failed sync

---

**Validates: Requirements 1.1-1.7, 2.1-2.7, 3.1-3.7, 4.1-4.8, 5.1-5.9, 6.1-6.8, 7.1-7.5, 8.1-8.6, 9.1-9.7, 10.1-10.6, 11.1-11.6, 12.1-12.7, 13.1-13.6, 14.1-14.6, 15.1-15.9, 16.1-16.6**
