# Requirements Document

## Introduction

This document specifies the Willaphant email order integration for Penguin Plank. Willaphant is a wholesale marketplace without a supported seller API. Order notifications arrive by email, and must be parsed, matched to catalog items, and imported into the existing order management workflow.

The integration adds Willaphant as a fourth order source alongside Shopify (API), Faire (API), and Etsy (manual PDF). It follows the established 15-minute automatic sync pattern with an owner-only manual sync action, reuses existing SKU mappings and order planning workflows, and maintains read-only access to both Willaphant and the email source.

## Glossary

| Term | Definition |
|---|---|
| **Willaphant** | A wholesale marketplace platform that sends order notifications via email but provides no API for sellers to programmatically retrieve orders. |
| **Order notification email** | An email sent by Willaphant to the seller containing order details including order number, retailer, line items (SKU, description, quantity, price), and ship date. |
| **Email polling** | The periodic retrieval of unread emails from a designated mailbox or folder to check for new Willaphant order notifications. |
| **Automatic import** | The process of parsing an order notification email, matching all line items to known catalog SKUs unambiguously, and inserting the order into the database without human review. |
| **Manual review** | The workflow where an order notification that failed automatic import (due to parsing errors, unmatched SKUs, or ambiguous matches) is presented to the Owner for SKU mapping before import. |
| **Manual fallback** | The Order Planning workflow where the Owner pastes a Willaphant notification email directly, previews the parsed order, resolves unmatched items, and confirms import. |
| **Deduplication** | The process of ensuring that the same order (identified by OrderSource and external order number) is imported exactly once, regardless of whether it arrives via automatic sync, manual pasted email, or retry. |
| **Sync state** | A singleton database entity tracking the last successful sync time, last attempt time, and any errors, displayed to the Owner for monitoring. |
| **Restricted mailbox** | An email mailbox or folder dedicated to receiving Willaphant order notifications, isolated from other business email to minimize parsing errors and security exposure. |
| **SKU mapping** | The association between a Willaphant product SKU (from the order notification) and a catalog ProductVariant in the Penguin Plank database. |
| **Ambiguous match** | A situation where a Willaphant SKU matches multiple catalog ProductVariants, or no variants match, requiring Owner review. |
| **Confirmed mapping** | A SKU mapping that the Owner has explicitly approved, stored for reuse in future orders to avoid repeated manual review. |
| **Retained order data** | The normalized order and line-item fields extracted from the email: order number, date, ship date, retailer name, and line items (SKU, description, quantity, price). |
| **Raw email body** | The original HTML or plain text content of the notification email, explicitly excluded from database storage for security and storage efficiency. |

## Requirements

### Requirement 1: Email Polling and Retrieval

**User Story:** As an Owner, I want the system to automatically check a designated email mailbox every 15 minutes for new Willaphant order notifications so that orders are imported without manual intervention.

#### Acceptance Criteria

1.1 THE system SHALL poll a configured email mailbox or folder every 15 minutes for unread emails matching Willaphant order notification patterns.

1.2 WHEN polling the mailbox, THE system SHALL use IMAP protocol with read-only access to retrieve unread message metadata and content.

1.3 THE system SHALL identify Willaphant order notifications by sender address (e.g., notifications@willaphant.com) AND subject pattern (e.g., "New Order #WP-12345").

1.4 WHEN a matching email is found, THE system SHALL mark the email as read to prevent reprocessing in subsequent polls.

1.5 IF the email connection fails (network error, authentication failure, or mailbox unavailable), THE system SHALL record the failure in the sync state with a descriptive error message and retry on the next scheduled poll.

1.6 THE system SHALL process up to 50 unread Willaphant notifications per polling cycle to handle catch-up after downtime.

1.7 THE system SHALL NOT delete, move, or modify emails beyond marking them as read.

### Requirement 2: Email Parsing and Order Extraction

**User Story:** As an Owner, I want the system to parse Willaphant order notification emails and extract all order and line-item details so that I don't have to manually re-enter data.

#### Acceptance Criteria

2.1 THE system SHALL parse HTML-formatted Willaphant order notification emails to extract structured order data.

2.2 THE system SHALL extract the external order number from the email subject or body in the format "WP-" followed by digits (e.g., "WP-12345").

2.3 THE system SHALL extract the order date, ship date, and retailer name from the email body where present.

2.4 THE system SHALL extract each line item with fields: SKU (if present), product description, quantity, and unit price.

2.5 IF a required field (order number, ship date, or at least one line item) cannot be extracted, THE system SHALL fail the automatic import and route the order to manual review with a specific parsing error message.

2.6 THE system SHALL normalize extracted dates to DateOnly format in UTC, and prices to decimal with two decimal places.

2.7 THE system SHALL preserve the original line-item ordering (1-indexed position) from the email.

### Requirement 3: SKU Matching and Catalog Mapping

**User Story:** As an Owner, I want the system to automatically match Willaphant SKUs to my catalog items using existing mappings so that orders are imported without manual review when possible.

#### Acceptance Criteria

3.1 WHEN a line item has a SKU, THE system SHALL attempt to match it to a ProductVariant by exact SKU match (case-insensitive).

3.2 IF a SKU matches exactly one ProductVariant, THE system SHALL record that VariantId for the line and consider the line matched.

3.3 IF a SKU matches zero ProductVariants OR more than one ProductVariant, THE system SHALL mark the line as unmatched and route the order to manual review.

3.4 IF a line item has no SKU, THE system SHALL mark the line as unmatched and route the order to manual review.

3.5 THE system SHALL check confirmed SKU mappings (previously saved by the Owner during manual review) before attempting catalog SKU matches.

3.6 WHEN all line items in an order are matched unambiguously, THE system SHALL proceed with automatic import.

3.7 WHEN any line item in an order is unmatched or ambiguous, THE system SHALL route the entire order to manual review and NOT import it automatically.

### Requirement 4: Automatic Order Import

**User Story:** As an Owner, I want orders with all line items matched to import automatically so that I can focus only on orders requiring attention.

#### Acceptance Criteria

4.1 WHEN an order is successfully parsed AND all line items are matched unambiguously, THE system SHALL insert the order into the database with OrderSource='Willaphant'.

4.2 THE system SHALL deduplicate by OrderSource and OrderNumber: IF an order with the same Source and OrderNumber already exists, THE system SHALL skip insertion and count it as 0 new orders.

4.3 THE system SHALL insert a FaireOrder record with fields: Source, OrderNumber, OrderDate, ShipDate, RetailerName (if extracted), and ShippedAtUtc=null (open order).

4.4 THE system SHALL insert a FaireOrderLine record for each line item with fields: Position, Sku, Description, Quantity, UnitPrice, and VariantId (from matching).

4.5 THE system SHALL generate new GUIDs for FaireOrder.Id and each FaireOrderLine.Id using the configured IIdentifierGenerator.

4.6 THE system SHALL set CreatedAtUtc and UpdatedAtUtc timestamps to the current UTC time from TimeProvider.

4.7 THE system SHALL commit the order and all line items in a single database transaction.

4.8 AFTER a successful import, THE system SHALL increment the "new orders" counter for the sync result.

### Requirement 5: Manual Review Workflow

**User Story:** As an Owner, I want orders that failed automatic import to appear in a review queue so that I can resolve SKU mismatches and complete the import.

#### Acceptance Criteria

5.1 WHEN an order fails automatic import (parsing error, unmatched SKU, or ambiguous match), THE system SHALL store the parsed order data in a temporary review queue table.

5.2 THE system SHALL record the reason for manual review (e.g., "Line 2: SKU 'ABC123' not found in catalog" or "Line 3: No SKU provided").

5.3 THE system SHALL provide an Owner-only "Review Willaphant Orders" page listing all orders pending manual review.

5.4 WHEN viewing an order in manual review, THE system SHALL display the order number, retailer, ship date, and all line items with their extracted data.

5.5 FOR each unmatched line item, THE system SHALL provide a SKU search and selection control to choose the correct ProductVariant from the catalog.

5.6 WHEN the Owner selects a ProductVariant for an unmatched line, THE system SHALL save that mapping as a confirmed SKU mapping for future use.

5.7 WHEN the Owner has resolved all unmatched lines, THE system SHALL enable a "Confirm Import" button.

5.8 WHEN the Owner clicks "Confirm Import", THE system SHALL insert the order using the same logic as automatic import (Requirement 4) and remove it from the review queue.

5.9 THE system SHALL allow the Owner to discard an order from the review queue without importing it.

### Requirement 6: Manual Fallback in Order Planning

**User Story:** As an Owner, I want to paste a Willaphant notification email directly into Order Planning, preview the extracted order, and confirm import so that I have a manual fallback if the automated polling is unavailable.

#### Acceptance Criteria

6.1 THE Order Planning page SHALL provide a "Paste Willaphant Email" button or input area.

6.2 WHEN the Owner pastes an email (HTML or plain text), THE system SHALL parse it using the same extraction logic as automatic polling (Requirement 2).

6.3 THE system SHALL display a preview of the extracted order with all fields: order number, dates, retailer, and line items.

6.4 THE system SHALL show SKU match status for each line item (matched, unmatched, or ambiguous).

6.5 FOR unmatched line items, THE system SHALL provide the same SKU selection control as the manual review workflow (Requirement 5).

6.6 WHEN the Owner has resolved all unmatched lines, THE system SHALL enable a "Confirm Import" button.

6.7 WHEN the Owner clicks "Confirm Import", THE system SHALL deduplicate by OrderSource and OrderNumber before inserting: IF the order already exists, THE system SHALL show a message "Order WP-12345 is already imported" and NOT insert a duplicate.

6.8 WHEN the Owner confirms a manually pasted order, THE system SHALL save any confirmed SKU mappings for future automatic imports.

### Requirement 7: Deduplication Across All Import Paths

**User Story:** As an Owner, I want the system to prevent duplicate orders so that pasting an email, automatic sync, and retries all count the same order only once.

#### Acceptance Criteria

7.1 THE system SHALL enforce a unique constraint on (OrderSource, OrderNumber) in the FaireOrder table.

7.2 WHEN inserting a new order via automatic import, manual review confirmation, or manual paste, THE system SHALL check for an existing order with the same Source and OrderNumber.

7.3 IF a duplicate order is detected, THE system SHALL skip the insert, increment the "skipped" counter (not "new"), and continue processing remaining orders without error.

7.4 THE system SHALL treat orders in the manual review queue as not-yet-imported: a later automatic sync or manual paste SHALL detect the existing database record and skip it.

7.5 THE system SHALL NOT update an existing order's dates, retailer, or line items on duplicate detection (first import wins).

### Requirement 8: Unified Order Display

**User Story:** As an Owner, I want Willaphant orders to appear in the unified Orders screen alongside Shopify, Faire, and Etsy orders so that I have a single view of all outstanding orders.

#### Acceptance Criteria

8.1 THE unified Orders page SHALL include Willaphant orders by calling the existing FaireOrderApiClient.ListAsync() which already returns orders with OrderSource='Willaphant'.

8.2 THE system SHALL display Willaphant orders with Marketplace="Willaphant" in the unified order list.

8.3 THE system SHALL apply existing filters (Overdue, Due Today, Needs Attention) to Willaphant orders using the same logic as Faire and Etsy orders.

8.4 THE system SHALL allow searching Willaphant orders by order number, retailer name, SKU, and product description.

8.5 THE system SHALL calculate demand from Willaphant line items in Order Planning using the same aggregation logic as other marketplace orders.

8.6 THE system SHALL preserve existing Shopify order links, Faire links, and Etsy links: Willaphant orders SHALL have no Shopify link (similar to Etsy).

### Requirement 9: Manual Sync Action

**User Story:** As an Owner, I want a "Sync Willaphant" button on the Orders page so that I can manually trigger email polling when I know a new order has arrived.

#### Acceptance Criteria

9.1 THE Orders page SHALL display a "Sync Willaphant" button alongside the existing "Refresh Shopify" and "Sync Faire" buttons.

9.2 THE button SHALL be visible only to Owners (wrapped in OwnerOnly component).

9.3 WHEN the Owner clicks "Sync Willaphant", THE system SHALL immediately poll the configured mailbox and process all unread Willaphant notifications.

9.4 WHILE the sync is running, THE button SHALL be disabled and display "Syncing..." text.

9.5 WHEN the sync completes successfully, THE system SHALL reload the Orders page to show newly imported orders.

9.6 IF the sync fails, THE system SHALL display an error alert with the failure reason (e.g., "Willaphant orders could not be synced. Email authentication failed.").

9.7 THE system SHALL use a semaphore to prevent concurrent syncs: IF a sync is already running, THE system SHALL return an error message "A Willaphant sync is already running. Wait for it to complete."

### Requirement 10: Automatic Scheduled Sync

**User Story:** As an Owner, I want the system to check for new Willaphant orders every 15 minutes so that orders are imported promptly without manual intervention.

#### Acceptance Criteria

10.1 THE system SHALL run a background HostedService that polls the configured Willaphant mailbox every 15 minutes.

10.2 THE HostedService SHALL start automatically when the API server starts and run continuously until the server stops.

10.3 THE HostedService SHALL use the same polling and import logic as the manual sync action (Requirements 1-4).

10.4 THE HostedService SHALL record each sync attempt in the WillaphantOrderSyncState entity with LastAttemptUtc, LastSuccessfulSyncUtc, and LastErrorMessage.

10.5 IF the HostedService encounters an error, THE system SHALL log the error, update the sync state, and continue running (the next scheduled poll will retry).

10.6 THE system SHALL NOT send email notifications or alerts on sync failures (errors are displayed in the Orders page sync status row).

### Requirement 11: Sync Status Display

**User Story:** As an Owner, I want to see when Willaphant orders were last synced and any errors so that I know the integration is working.

#### Acceptance Criteria

11.1 THE Orders page SHALL display a sync status row for Willaphant similar to the existing Shopify status row.

11.2 THE status row SHALL show "Last synced: [time ago]" when LastSuccessfulSyncUtc is set (e.g., "Last synced: 5 minutes ago").

11.3 THE status row SHALL show "Never synced" when LastSuccessfulSyncUtc is null.

11.4 IF LastErrorMessage is set, THE status row SHALL display the error with a warning icon and style.

11.5 THE status row SHALL include a link to the manual review queue showing the count of orders pending review (e.g., "3 orders awaiting review").

11.6 THE system SHALL retrieve sync status by calling WillaphantOrderSyncService.GetSyncStatusAsync() and display it without requiring a full order reload.

### Requirement 12: Configuration and Credentials

**User Story:** As an Owner, I want to configure the Willaphant email connection securely so that my mailbox credentials are not exposed in code or logs.

#### Acceptance Criteria

12.1 THE system SHALL read Willaphant email configuration from a secure credential store (similar to Faire API key storage pattern).

12.2 THE system SHALL provide a PowerShell script `Set-WillaphantMailbox.ps1` to configure mailbox settings: IMAP server, port, username, and password.

12.3 THE script SHALL store credentials in the user's local AppData folder (e.g., `C:\Users\{User}\AppData\Local\PenguinPlank\willaphant-mailbox.json`) with restricted file permissions.

12.4 THE system SHALL read configuration from the credential file at startup and use it for all email polling operations.

12.5 IF the credential file is missing or malformed, THE system SHALL log an error and skip email polling (manual sync button shows "Email not configured" error).

12.6 THE system SHALL NOT log, persist, or expose mailbox passwords in database, application logs, or API responses.

12.7 THE credential file SHALL include fields: ImapServer, Port, Username, Password, Folder (optional, defaults to "INBOX").

### Requirement 13: Data Retention and Privacy

**User Story:** As a system administrator, I want email bodies excluded from the database so that sensitive customer data and mailbox content are not stored unnecessarily.

#### Acceptance Criteria

13.1 THE system SHALL extract and store only the normalized order fields: OrderNumber, OrderDate, ShipDate, RetailerName, and line items (Sku, Description, Quantity, UnitPrice).

13.2 THE system SHALL NOT persist the raw email body (HTML or plain text) in the database.

13.3 THE system SHALL NOT persist email headers, sender address, or subject line beyond what is needed for identifying Willaphant notifications during polling.

13.4 THE system SHALL NOT log full email bodies or customer-identifiable information from emails in application logs.

13.5 THE system SHALL store only the minimal processing metadata: sync state (last sync time, error messages) and SKU mapping confirmations.

13.6 THE manual review queue table SHALL store only the parsed order data, not the original email content.

### Requirement 14: Error Handling and Recovery

**User Story:** As an Owner, I want the system to handle email connection failures, parsing errors, and partial failures gracefully so that one bad email doesn't block subsequent orders.

#### Acceptance Criteria

14.1 IF email connection fails (authentication error, network timeout, or server unavailable), THE system SHALL record the error in WillaphantOrderSyncState and continue to the next scheduled poll.

14.2 IF an email cannot be parsed (malformed HTML, missing required fields), THE system SHALL log the parsing error, skip that email, and continue processing remaining emails in the same batch.

14.3 IF a database insert fails (constraint violation, deadlock), THE system SHALL log the error, skip that order, and continue processing remaining orders in the same batch.

14.4 THE system SHALL commit successful order imports even when subsequent orders in the same batch fail.

14.5 IF the mailbox contains non-Willaphant emails, THE system SHALL ignore them and NOT log errors for each non-matching email (only count processed Willaphant notifications).

14.6 THE system SHALL provide a retry mechanism: orders in the manual review queue can be re-parsed and re-imported after the Owner fixes catalog SKU data.

### Requirement 15: Integration Testing and Verification

**User Story:** As a developer, I want automated tests using redacted sample emails so that I can verify parsing, matching, and import logic without live email access.

#### Acceptance Criteria

15.1 THE system SHALL include at least one redacted sample Willaphant order notification email for testing (HTML format).

15.2 THE sample SHALL contain realistic but anonymized data: order number, dates, retailer name, and 3-5 line items with SKUs and descriptions.

15.3 THE test suite SHALL verify that the sample email is parsed correctly and all fields are extracted.

15.4 THE test suite SHALL verify automatic import when all SKUs match catalog variants.

15.5 THE test suite SHALL verify manual review routing when SKUs are unmatched.

15.6 THE test suite SHALL verify deduplication: importing the same order twice results in one database record.

15.7 THE test suite SHALL verify that manual paste in Order Planning produces the same result as automatic sync.

15.8 THE test suite SHALL verify error handling: malformed email, missing order number, and unparseable dates.

15.9 THE test suite SHALL NOT require live mailbox access or real credentials to run.

### Requirement 16: Rollout and Activation

**User Story:** As an Owner, I want to activate Willaphant email polling only when I'm ready so that the integration doesn't start processing emails until I've configured the mailbox and reviewed the setup.

#### Acceptance Criteria

16.1 THE automatic sync HostedService SHALL start only when the credential file exists and contains valid configuration.

16.2 THE Orders page "Sync Willaphant" button SHALL show "Email not configured" error when clicked if credentials are missing.

16.3 THE system SHALL provide setup documentation in the PR describing how to configure the mailbox, test with a sample email, and verify automatic import.

16.4 THE system SHALL leave live mailbox activation for rollout: the Owner SHALL explicitly run `Set-WillaphantMailbox.ps1` after merging the PR.

16.5 THE system SHALL log a startup message indicating whether Willaphant sync is enabled or disabled based on credential availability.

16.6 THE system SHALL allow disabling automatic sync by renaming or deleting the credential file without code changes.
