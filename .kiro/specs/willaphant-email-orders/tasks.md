# Implementation Plan: Willaphant Email Order Integration

## Overview

This implementation adds Willaphant as a fourth order source, using email polling as the inbound channel. Orders arrive via HTML notification emails, are parsed and matched to catalog SKUs, and flow through automatic import or manual review. The integration reuses the existing `FaireOrder` entity and `EntityMapping` table, follows the established 15-minute sync pattern, and provides a manual paste fallback in Order Planning.

**Implementation proceeds in two milestones:**

### Milestone 1: Manual Import
Implement paste, preview, SKU resolution, and confirm in Order Planning using a redacted example of an actual Willaphant email. Reuse EntityMapping and the shared FaireOrder model. Verify that the imported order appears in Orders and contributes demand once, and that pasting the same email again reuses the existing order.

### Milestone 2: Mailbox Sync  
Add read-only IMAP polling, review/retry flows, owner-only Sync Willaphant action, and sync status. Reuse manual importer's deduplication. Validate mailbox/UIDVALIDITY/UID before retry to prevent retrieving different messages. Verify that manual confirmation of a queued order closes its review item.

## Tasks

## Milestone 1: Manual Import

### Foundation

- [x] 1.1 Add `Willaphant = 2` to `OrderSource` enum  
  _Requirements: 1.1, 8.1_

- [x] 1.2 Add `OrderSources.ChannelName()` case for `OrderSource.Willaphant` returning "Willaphant"  
  _Requirements: 8.2_

- [x] 1.3 Create redacted Willaphant email sample `willaphant-order-sample.html` in `tests/TestData/` based on actual notification  
  _Requirements: 15.1-15.2_

### Email Parsing

- [x] 2.1 Create `ParsedWillaphantOrder` and `ParsedLineItem` record types  
  _Requirements: 2.1-2.4_

- [x] 2.2 Create `IWillaphantEmailParser` interface with `ParseEmailAsync(string emailBody, CancellationToken)`  
  _Requirements: 2.1_

- [x] 2.3 Implement `WillaphantEmailParser` using AngleSharp for HTML parsing  
  _Requirements: 2.1-2.7_

- [x] 2.4 Extract order number from subject or body using regex matching actual Willaphant format  
  _Requirements: 2.2, 2.5_

- [x] 2.5 Extract dates (order date, ship date) with multiple format support and fallback logic  
  _Requirements: 2.3, 2.6_

- [x] 2.6 Extract line items from HTML table (position, SKU, description, quantity, price)  
  _Requirements: 2.4, 2.6-2.7_

- [x] 2.7 Return specific parse errors for missing required fields  
  _Requirements: 2.5, 14.2_

### SKU Matching

- [x] 3.1 Create `MatchResult` record with `MatchedLines` and `UnmatchedReasons` dictionaries  
  _Requirements: 3.1-3.4_

- [x] 3.2 Create `ICatalogSkuMatcher` interface with `MatchLinesToCatalogAsync`  
  _Requirements: 3.1_

- [x] 3.3 Implement `CatalogSkuMatcher` querying `EntityMappings` where `Platform="Willaphant"` and `OwnerType="ProductVariant"`  
  _Requirements: 3.5, 15.5_

- [x] 3.4 Query `ProductVariants` for exact SKU matches (case-insensitive) when no EntityMapping exists  
  _Requirements: 3.1-3.2_

- [x] 3.5 Identify unmatched (zero matches) and ambiguous (multiple matches) SKUs with line-specific error messages  
  _Requirements: 3.3-3.4, 5.2_

### Order Import and Deduplication

- [x] 4.1 Create `ImportOrderResult` record with `OrderId`, `WasNewOrder`, `LineCount`  
  _Requirements: 4.8, 7.3_

- [x] 4.2 Create `IOrderImporter` interface with `ImportOrderAsync`  
  _Requirements: 4.1_

- [x] 4.3 Implement `OrderImporter` with duplicate detection by `(Source=Willaphant, OrderNumber)`  
  _Requirements: 4.2, 7.1-7.3_

- [x] 4.4 Insert `FaireOrder` with `Source=Willaphant`, normalized dates, `ShippedAtUtc=null`  
  _Requirements: 4.3, 4.6_

- [x] 4.5 Insert `FaireOrderLine` records with Position, Sku, Description, Quantity, UnitPrice, VariantId  
  _Requirements: 4.4, 4.7_

- [x] 4.6 Save new SKU mappings to `EntityMappings` with `Platform="Willaphant"`, `Account=""`, `ExternalId=normalizedSku`, `OwnerType="ProductVariant"`  
  _Requirements: 3.5, 6.8, 15.5_

- [x] 4.7 Handle unique constraint violations as duplicate detection (return `WasNewOrder=false` without error)  
  _Requirements: 7.3, 14.3_

### Order Planning Manual Paste UI

- [x] 5.1 Add collapsible "Paste Willaphant Email" section at top of Order Planning page  
  _Requirements: 6.1_

- [x] 5.2 Provide textarea for pasting HTML or plain text email body with "Preview Order" button  
  _Requirements: 6.2_

- [x] 5.3 Create application service method `ParseWillaphantEmailAsync` calling parser  
  _Requirements: 6.3_

- [x] 5.4 Display extracted order: number, dates, retailer, line items with match status badges  
  _Requirements: 6.3-6.4_

- [x] 5.5 For unmatched lines, provide ProductVariant picker (reuse existing picker component)  
  _Requirements: 6.5_

- [x] 5.6 Enable "Confirm Import" button when all lines have VariantId (matched or manually selected)  
  _Requirements: 6.6_

- [x] 5.7 Create application service method `ImportWillaphantOrderAsync` calling OrderImporter with selected SKU mappings  
  _Requirements: 6.6-6.8_

- [x] 5.8 Show "Order WP-{number} is already imported" message if duplicate detected (`WasNewOrder=false`)  
  _Requirements: 6.7_

- [x] 5.9 Show success message and refresh Orders list after successful import  
  _Requirements: 6.7_

### Milestone 1 Verification

- [~] 6.1 Manual walkthrough: Paste redacted sample, preview extracted order, verify SKU matches for lines 1-2  
  _Requirements: 15.3_

- [~] 6.2 Manual walkthrough: Select ProductVariant for unmatched line 3, confirm import  
  _Requirements: 15.4_

- [~] 6.3 Manual walkthrough: Verify order appears in Orders page with Marketplace="Willaphant"  
  _Requirements: 8.1-8.2_

- [~] 6.4 Manual walkthrough: Verify order contributes demand in Order Planning exactly once  
  _Requirements: 8.5_

- [~] 6.5 Manual walkthrough: Paste same email again, verify "already imported" message, verify demand unchanged  
  _Requirements: 15.6, 7.1-7.3_

- [~] 6.6 Manual walkthrough: Verify EntityMapping created with Platform="Willaphant" for confirmed SKU  
  _Requirements: 15.5_

- [x] 6.7 Build verification: Run `dotnet build -warnaserror`, verify success  
  _Requirements: 15.9_

## Milestone 2: Mailbox Sync

### IMAP Infrastructure

- [~] 7.1 Create `WillaphantImapOptions` class with server, port, credentials, folder, sender filter, subject pattern  
  _Requirements: 12.1-12.7_

- [~] 7.2 Create `IWillaphantImapClient` interface with `ConnectAsync`, `GetUidValidityAsync`, `FetchUnreadWillaphantUidsAsync`, `FetchMessageBodyAsync`, `DisconnectAsync`  
  _Requirements: 1.1-1.3, 12.6_

- [~] 7.3 Implement `MailKitWillaphantImapClient` using MailKit library for IMAP operations  
  _Requirements: 1.2-1.3, 1.5, 14.1_

- [~] 7.4 Implement UIDVALIDITY change detection: compare with stored value, clear processed UIDs if changed  
  _Requirements: 1.1, 7.2_

- [~] 7.5 Add connection error handling with descriptive messages (never log credentials)  
  _Requirements: 1.5, 12.6, 14.1_

### Database Entities for Sync

- [~] 8.1 Create `WillaphantOrderSyncState` entity (singleton) with sync timestamps, error message, UIDVALIDITY  
  _Requirements: 10.4, 11.1-11.4_

- [~] 8.2 Create `WillaphantProcessedMessage` entity with MailboxUidValidity, MessageUid, ProcessedAtUtc; unique index on (MailboxUidValidity, MessageUid)  
  _Requirements: 1.1, 7.2_

- [~] 8.3 Create `UnparseableEmailReference` entity with MailboxUidValidity, MessageUid, SubjectLine, FailureReason, ReceivedAtUtc  
  _Requirements: 2.5, 14.2_

- [~] 8.4 Create `WillaphantOrderReview` entity with OrderNumber, dates, RetailerName, LineItemsJson, FailureReason, ReceivedAtUtc; unique index on OrderNumber  
  _Requirements: 5.1-5.2, 7.4_

- [~] 8.5 Create database migration `AddWillaphantSync` with all four entities  
  _Requirements: 15.9_

### Sync Service

- [~] 9.1 Create `WillaphantOrderRefreshResult` record with NewOrders, UpdatedOrders, SkippedOrders counts  
  _Requirements: 9.5, 10.4_

- [~] 9.2 Create `WillaphantOrderSyncStatus` record with last sync times and error message  
  _Requirements: 11.1-11.4_

- [~] 9.3 Create `IWillaphantOrderSync` interface with `RefreshAsync`, `RefreshScheduledAsync`, `GetSyncStatusAsync`, `GetReviewQueueAsync`, `RetryUnparseableAsync`, `ConfirmReviewItemAsync`, `DiscardReviewItemAsync`  
  _Requirements: 9.1, 10.1, 11.6, 5.3, 14.6_

- [~] 9.4 Implement `WillaphantOrderSyncService` with SemaphoreSlim for concurrency control  
  _Requirements: 9.7, 10.1_

- [~] 9.5 Implement `RefreshAsync` with Owner authorization check  
  _Requirements: 9.1-9.3_

- [~] 9.6 Implement `RefreshScheduledAsync` (no authorization, for HostedService)  
  _Requirements: 10.1-10.3_

- [~] 9.7 Implement sync gate: non-blocking acquire, return "already running" error if held  
  _Requirements: 9.7_

- [~] 9.8 Connect to IMAP, fetch current UIDVALIDITY, compare with stored value, clear processed UIDs if changed  
  _Requirements: 1.1-1.3, 2.1_

- [~] 9.9 Fetch unread message UIDs matching Willaphant sender/subject pattern  
  _Requirements: 1.3_

- [~] 9.10 Filter out already-processed UIDs from `WillaphantProcessedMessage` for current UIDVALIDITY  
  _Requirements: 1.1, 7.2_

- [~] 9.11 Process each message: parse, match SKUs, import or queue for review  
  _Requirements: 2.1-2.7, 3.1-3.7, 4.1-4.8_

- [~] 9.12 For unparseable emails (order number not found), insert `UnparseableEmailReference` with MessageUid and subject  
  _Requirements: 2.5, 13.2, 14.2_

- [~] 9.13 For parsed orders with unmatched SKUs, insert `WillaphantOrderReview` with order data JSON and line-level errors  
  _Requirements: 5.1-5.3, 14.2_

- [~] 9.14 Mark message UID as processed in `WillaphantProcessedMessage` only after outcome (import, review, or unparseable) is committed  
  _Requirements: 7.2, 14.2_

- [~] 9.15 Update `WillaphantOrderSyncState` on success (LastSuccessfulSyncUtc, clear error) and failure (LastErrorMessage, LastErrorAtUtc)  
  _Requirements: 10.4, 11.1-11.4, 14.1_

- [~] 9.16 Implement `GetSyncStatusAsync` returning last sync times, error message, and review queue count  
  _Requirements: 11.6_

- [~] 9.17 Implement `RetryUnparseableAsync` validating mailbox/UIDVALIDITY/UID match before refetching message  
  _Requirements: 14.6_

- [~] 9.18 Implement `ConfirmReviewItemAsync` calling OrderImporter and deleting review item in same transaction  
  _Requirements: 5.8, 7.4_

- [~] 9.19 Implement `DiscardReviewItemAsync` removing review item without import  
  _Requirements: 5.9_

### Hosted Service

- [~] 10.1 Create `WillaphantOrderSyncHostedService` background service  
  _Requirements: 10.1-10.2_

- [~] 10.2 Read `WillaphantOptions` from configuration (interval minutes, start delay seconds, max messages per poll)  
  _Requirements: 10.1, 16.2_

- [~] 10.3 Check credential file existence at startup (`%LOCALAPPDATA%\PenguinPlank\willaphant-mailbox.json`), log warning and disable sync if missing  
  _Requirements: 16.1-16.2, 16.5_

- [~] 10.4 Run scheduled polling loop with configurable interval (default 15 minutes)  
  _Requirements: 10.1_

- [~] 10.5 Create service scope per poll, resolve `IWillaphantOrderSync`, call `RefreshScheduledAsync`  
  _Requirements: 10.3_

- [~] 10.6 Log sync results (new, updated, skipped counts) and errors, continue on failure (retry at next interval)  
  _Requirements: 10.5-10.6, 14.1_

- [~] 10.7 Register services in Program.cs: ImapClient, EmailParser, SkuMatcher, OrderImporter, SyncService, HostedService  
  _Requirements: 10.1_

### Configuration and Credentials

- [~] 11.1 Create `Set-WillaphantMailbox.ps1` PowerShell script in `scripts/`  
  _Requirements: 12.2-12.3_

- [~] 11.2 Script parameters: ImapServer, Port, Username, Password, Folder (default "INBOX"), SenderFilter, SubjectPattern  
  _Requirements: 12.2, 12.7_

- [~] 11.3 Save credentials JSON to `%LOCALAPPDATA%\PenguinPlank\willaphant-mailbox.json`  
  _Requirements: 12.3_

- [~] 11.4 Set Windows file permissions: read-only to current user (ACL)  
  _Requirements: 12.3_

- [~] 11.5 Add `Willaphant` configuration section to appsettings.json with OrderSyncIntervalMinutes, OrderSyncStartDelaySeconds, MaxMessagesPerPoll  
  _Requirements: 10.1, 16.2_

### Orders Page UI Integration

- [~] 12.1 Add "Sync Willaphant" button to Orders page alongside Shopify and Faire buttons  
  _Requirements: 9.1-9.2_

- [~] 12.2 Wire button to call sync service `RefreshAsync` (requires Owner authorization)  
  _Requirements: 9.3_

- [~] 12.3 Show "Syncing..." text and disable button while `_willaphantSyncInProgress` flag is true  
  _Requirements: 9.4_

- [~] 12.4 Display error alert if sync fails (`_willaphantSyncError` state)  
  _Requirements: 9.6_

- [~] 12.5 Reload Orders page after successful sync  
  _Requirements: 9.5_

- [~] 12.6 Add Willaphant sync status row below Shopify status row  
  _Requirements: 11.1-11.4_

- [~] 12.7 Display "Last synced: X minutes ago" or "Never synced" based on LastSuccessfulSyncUtc  
  _Requirements: 11.2-11.3_

- [~] 12.8 Display sync error message with warning styling if LastErrorMessage is set  
  _Requirements: 11.4_

- [~] 12.9 Show link to review queue with count: "{count} orders awaiting review"  
  _Requirements: 11.5_

### Review Queue Page UI

- [x] 13.1 Create `/willaphant-review` page (Owner-only) listing orders from `WillaphantOrderReview` and `UnparseableEmailReference`  
  _Requirements: 5.3_

- [x] 13.2 For each review item: display order number, retailer, ship date, failure reason  
  _Requirements: 5.4_

- [x] 13.3 Display line items table with Position, SKU, Description, Qty, Price, Catalog Match status  
  _Requirements: 5.4_

- [x] 13.4 For unmatched lines, provide ProductVariant picker (reuse existing component)  
  _Requirements: 5.5_

- [x] 13.5 Enable "Confirm Import" button when all lines have VariantId  
  _Requirements: 5.7_

- [x] 13.6 Wire "Confirm Import" to call `ConfirmReviewItemAsync` with selected SKU mappings  
  _Requirements: 5.6, 5.8_

- [x] 13.7 Show success message and redirect to Orders page after import  
  _Requirements: 5.8_

- [x] 13.8 Provide "Discard" button calling `DiscardReviewItemAsync`  
  _Requirements: 5.9_

- [x] 13.9 For unparseable emails: display subject line and "Retry" button  
  _Requirements: 14.6_

- [x] 13.10 Wire "Retry" to call `RetryUnparseableAsync`, handle "Message no longer available" gracefully  
  _Requirements: 14.6_

### Milestone 2 Verification

- [~] 14.1 Configure test mailbox credentials using `Set-WillaphantMailbox.ps1`  
  _Requirements: 16.3_

- [~] 14.2 Manual walkthrough Step 1: Send redacted sample email to mailbox, wait for automatic sync  
  _Requirements: 15.7_

- [~] 14.3 Manual walkthrough Step 2: Verify order queued in review (line 3 unmatched SKU)  
  _Requirements: 15.7_

- [~] 14.4 Manual walkthrough Step 3: Paste same email in Order Planning, preview, resolve SKU, confirm import  
  _Requirements: 15.7_

- [~] 14.5 Manual walkthrough Step 4: Verify single order in `FaireOrders`, review item deleted, EntityMapping saved  
  _Requirements: 15.7_

- [~] 14.6 Manual walkthrough Step 5: Paste email again, verify "already imported" message  
  _Requirements: 15.7_

- [~] 14.7 Manual walkthrough Step 6: Send same email to mailbox, verify sync skips duplicate (0 new orders)  
  _Requirements: 15.7_

- [~] 14.8 Test unparseable email: Send malformed email, verify logged in `UnparseableEmailReference`, verify "Retry" button in review UI  
  _Requirements: 14.2, 14.6_

- [~] 14.9 Test UIDVALIDITY change: Clear mailbox (simulates reset), verify processed UIDs cleared, messages reprocessed safely  
  _Requirements: 1.1_

- [~] 14.10 Test sync error handling: Stop IMAP server, verify connection error logged in sync state, verify UI shows error  
  _Requirements: 14.1_

- [~] 14.11 Build verification: Run `dotnet build -warnaserror`, verify success  
  _Requirements: 15.9_

- [~] 14.12 Integration test verification: Run existing test suite, verify no regressions  
  _Requirements: 15.9_

### Documentation

- [~] 15.1 Add setup instructions to PR description: credential configuration, migration steps  
  _Requirements: 16.3_

- [~] 15.2 Document explicit deduplication walkthrough results (Steps 1-6 with database query screenshots)  
  _Requirements: 15.7, 16.3_

- [~] 15.3 Document unparseable email handling and manual paste fallback  
  _Requirements: 14.2, 16.3_

- [~] 15.4 Document UIDVALIDITY change handling and safe message retry  
  _Requirements: 1.1, 16.3_

- [~] 15.5 Add migration instructions for rollout (database update, credential setup, server restart)  
  _Requirements: 16.1-16.6_

## Task Dependency Graph

```json
{
  "waves": [
    { "id": 0, "tasks": ["1.1", "1.2", "1.3", "2.1"] },
    { "id": 1, "tasks": ["2.2", "3.1", "4.1"] },
    { "id": 2, "tasks": ["2.3", "2.4", "2.5", "2.6", "2.7", "3.2", "4.2"] },
    { "id": 3, "tasks": ["3.3", "3.4", "3.5", "4.3", "4.4", "4.5", "4.6", "4.7"] },
    { "id": 4, "tasks": ["5.1", "5.2", "5.3", "5.4", "5.5"] },
    { "id": 5, "tasks": ["5.6", "5.7", "5.8", "5.9"] },
    { "id": 6, "tasks": ["6.1", "6.2", "6.3", "6.4", "6.5", "6.6", "6.7"] },
    { "id": 7, "tasks": ["7.1", "8.1", "8.2", "8.3", "8.4", "9.1", "9.2", "9.3", "11.1", "11.2"] },
    { "id": 8, "tasks": ["7.2", "7.3", "7.4", "7.5", "8.5", "9.4", "11.3", "11.4", "11.5"] },
    { "id": 9, "tasks": ["9.5", "9.6", "9.7", "9.8", "9.9", "9.10", "9.11", "9.12", "9.13", "9.14", "9.15", "9.16", "9.17", "9.18", "9.19", "10.1", "10.2", "10.3", "10.4", "10.5", "10.6"] },
    { "id": 10, "tasks": ["10.7", "12.1", "12.2", "12.3", "12.4", "12.5", "12.6", "12.7", "12.8", "12.9", "13.1", "13.2", "13.3", "13.4", "13.5", "13.6", "13.7", "13.8", "13.9", "13.10"] },
    { "id": 11, "tasks": ["14.1", "14.2", "14.3", "14.4", "14.5", "14.6", "14.7", "14.8", "14.9", "14.10", "14.11", "14.12"] },
    { "id": 12, "tasks": ["15.1", "15.2", "15.3", "15.4", "15.5"] }
  ]
}
```


## Notes

**Reused Infrastructure:**
- `FaireOrder` and `FaireOrderLine` entities support Willaphant via `OrderSource.Willaphant` enum value
- `EntityMapping` table handles Willaphant SKU confirmations (Platform="Willaphant", Account="")
- Existing `UnifiedOrders` aggregation and Order Planning demand calculations work without modification

**Testing Strategy:**
- Unit tests use mocked dependencies (ImapClient, Parser, Matcher)
- Integration tests use redacted sample HTML and in-memory or test database
- No live mailbox access required for automated tests
- Manual walkthrough with real IMAP connection is documented for verification

**Rollout:**
- Credential configuration is opt-in via PowerShell script after PR merge
- Automatic sync starts only when credential file exists
- Orders page shows "Email not configured" if credentials missing

**Future Enhancements:**
- IMAP IDLE for push notifications (reduces latency from 15 minutes to seconds)
- Email forwarding webhook as alternative to polling
- Willaphant API integration if/when available
