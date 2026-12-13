# Requirements Document

## Introduction

The Social Content Planner MVP turns work already in Penguin Plank (an event, a product or variant, a workshop batch) into Facebook and Instagram post drafts, so the Owner does not start from a blank page. The app prepares captions and photos. The Owner schedules and publishes in Meta Business Suite by hand and records the result in the app.

### Scope change against the master spec

`Steering/Penguin-Plank-Kiro-Spec.md` R15 describes approved, API-driven publishing, and Phase G lists G1 (verify Meta API eligibility), G2 (drafts, immutable approval snapshots, schedule and approved-media delivery), G3 (platform publishing and reconciliation) and G4 (manual export fallback). On `main` (`d09298d`) none of G1 to G4 is built, and there is no Meta code.

This MVP pulls forward the **manual export fallback of G4** and a **small slice of G2** (drafts with linked media, captions, destination channel and related event or product). It deliberately does not build: Meta login or API access, approval snapshots, per-destination approval, scheduled delivery URLs, auto-publishing, a background scheduler, retry or reconciliation, analytics, comments or direct messages, ads, or Pinterest. Those stay in Phase G of the roadmap, and `docs/social-content-planner.md` records this.

### What was verified in the code

- There is no `Marketing` section in `Shell/NavigationCatalog.cs`; `Application/Marketing` holds only `ModulePlaceholder.cs`, and `Domain/Marketing` holds `ListingTask.cs`.
- `/api/v1/media` is `StaffOrOwner` for upload and download, so draft photos must not be ordinary `MediaAsset` rows. Staff could fetch them by id.
- Production attachments (`ProductionAttachmentService`, `LocalAttachmentFileStore`, `/api/v1/production-attachments`) are a precedent for a separate private store with Owner-only writes and manual antiforgery on multipart uploads.
- `ProductMedia`, `VariantMedia` and `EventMedia` join tables link `MediaAsset` photos to catalog records and events.
- Shopify sync is manual and has no freshness threshold. `IFulfillmentStockReader` returns `AvailableQuantity`, an unknown reason and `SyncedAtUtc` per variant. `IInventoryReader.GetAvailableQuantityAsync` returns the workshop quantity not held by allocations.
- `ChannelListing.Url` is the only stored storefront URL, and the dev data has none.
- `ProductionBatch` carries `SourceOrderChannel`, `SourceOrderId`, `SourceOrderNumber` and `EventId`, which are internal. `Event.BoothFee`, `ApplicationFee`, `Notes`, `InternalDescription`, `SetupNotes` and `LoadOutNotes` are internal.

## Glossary

- **Planner**: the Marketing, Content Planner feature as a whole.
- **Social_Draft**: one post idea for both channels: source, template, target date, two captions, ordered photos and a status per channel.
- **Channel**: Facebook or Instagram.
- **Source**: the Event, Product, Variant or Workshop Batch a Social_Draft was created from.
- **Template**: one of Market Announcement, Product Restock and Behind the Scenes.
- **Public_Facts**: the only values a Template may read: event name, date, hours and location; public product name and storefront URL; the workshop stage label; and the availability state of the chosen variant.
- **Availability_State**: Available, OutOfStock, Stale or Unknown, for one variant.
- **Sellable_Quantity**: the lower of the Shopify available quantity at the workshop and the workshop quantity not held by allocations.
- **Draft_Photo**: a photo chosen for a Social_Draft, either a Library_Photo or an Uploaded_Photo, with an order.
- **Library_Photo**: an existing `MediaAsset` image linked to the Source's event, product or variant.
- **Uploaded_Photo**: a photo uploaded for a Social_Draft and stored privately.
- **Channel_Status**: Draft, Scheduled or Published, set by hand for one Channel.
- **Business_Suite_Link**: a link to Meta Business Suite's post composer.
- **Facts_Snapshot**: the Public_Facts saved with a Social_Draft when it was created or last refreshed.

## Requirements

### Requirement 1: Owner-only access

**User Story:** As the Owner, I want the planner reachable only by me, so that unfinished posts and photos stay private.

#### Acceptance Criteria

1. THE Web_Client SHALL show a Marketing section with a Content Planner page in the sidebar for the Owner only.
2. THE Penguin_Plank_Api SHALL require the Owner role on every Social_Draft endpoint, including photo upload, photo content, photo download and the zip download, and SHALL answer an anonymous caller with 401 and a Staff caller with 403.
3. THE Web_Client SHALL show "Create social draft" on the Event, Product, Variant and Workshop details pages for the Owner only.
4. THE Penguin_Plank_Api SHALL NOT serve a Draft_Photo through any Staff-accessible route, including `/api/v1/media`.
5. THE Planner SHALL NOT change what Staff can see or do anywhere else in the app.

### Requirement 2: Draft list

**User Story:** As the Owner, I want a simple list of my drafts, so that I can see what is waiting.

#### Acceptance Criteria

1. THE Content Planner page SHALL list Social_Drafts with the Source label, the Source type, the Template name, the target date, and a Facebook status badge and an Instagram status badge.
2. THE list SHALL be sorted by target date (earliest first, no date last) and then by most recently updated, and SHALL be paged.
3. THE list SHALL offer a status filter: All, Needs action (at least one Channel is Draft) and Done (both Channels Published).
4. WHEN no draft exists, THE list SHALL explain that drafts are created from an event, product, variant or workshop batch.
5. THE list SHALL NOT be a calendar grid.

### Requirement 3: Create a draft from a source

**User Story:** As the Owner, I want to create a draft from something I am already looking at, so that I do not retype it.

#### Acceptance Criteria

1. THE Event, Product, Variant and Workshop details pages SHALL each offer "Create social draft" for the Owner.
2. THE create page SHALL show the three Templates compatible with the Source: Market Announcement for an Event; Product Restock and Behind the Scenes for a Product, Variant or Workshop Batch.
3. WHERE the Source is a Product and the Template is Product Restock, THE create page SHALL require the Owner to choose one of the product's active variants.
4. THE Social_Draft SHALL save a reference to the Source (type and id), the chosen variant when there is one, the Template, and the Source's public label.
5. WHEN the Source no longer exists, THE Penguin_Plank_Api SHALL refuse the create with a not-found problem.
6. THE Social_Draft SHALL start with Facebook and Instagram both Draft and with the target date set to the event's local start date for an Event Source, otherwise empty.

### Requirement 4: Deterministic templates and public facts only

**User Story:** As the Owner, I want predictable captions built only from public details, so that nothing private is ever posted.

#### Acceptance Criteria

1. THE Planner SHALL build captions with fixed text templates and no AI or random text; the same Public_Facts and Template SHALL always give the same two captions.
2. THE Planner SHALL read only these values from a Source: event name, event start and end date and time with the event's timezone, event venue and address; public product name (the product's `Name`) and the storefront URL (the variant's Shopify `ChannelListing.Url`, or the product's when only that exists); the current stage name of a Workshop Batch; and the Availability_State.
3. THE Planner SHALL NOT read, copy or save wholesale buyer or retailer names, customer details, order channels, ids or numbers, costs, prices, internal notes or descriptions, fees, application status, packing slips, CNC files, SOPs or production attachments, quantities, or SKUs into a Social_Draft, its Facts_Snapshot, a caption, a photo list or any export.
4. THE Facebook and Instagram captions SHALL be separate texts, each filled from the same template but shaped for the Channel (Instagram adds a short hashtag line and puts the storefront link on a "link in bio" line when a URL is known; Facebook puts the URL inline).
5. WHERE a value is missing (for example no venue or no storefront URL), THE Template SHALL leave that sentence out and SHALL NOT print an empty placeholder.
6. THE Web_Client SHALL NOT auto-attach any file from a Source to a Social_Draft.

### Requirement 5: Restock wording follows fresh sellable stock

**User Story:** As the Owner, I do not want to announce "back in stock" when it is not true.

#### Acceptance Criteria

1. THE Planner SHALL work out the Availability_State of the chosen variant as follows: Unknown when Shopify's quantity is unknown (not linked, not synced or no record); Stale when the last sync is older than the stock freshness limit; OutOfStock when the Sellable_Quantity is zero; otherwise Available.
2. THE Planner SHALL use the lower of the Shopify available quantity at the workshop and the workshop quantity not held by allocations as the Sellable_Quantity, and SHALL NOT use raw on-hand or committed quantities.
3. THE stock freshness limit SHALL be a validated configuration value, default 24 hours, between 1 and 168 hours.
4. WHEN the Template is Product Restock and the Availability_State is Available, THE Template SHALL use "back in stock" wording without any quantity.
5. WHEN the Template is Product Restock and the Availability_State is OutOfStock, Stale or Unknown, THE Template SHALL write a product spotlight instead, SHALL NOT say "back in stock", "restocked" or "available now", and THE draft SHALL show a warning that names the state and why the spotlight was used.
6. THE create page SHALL show the Availability_State and its warning before the draft is created.

### Requirement 6: Photos

**User Story:** As the Owner, I want to attach photos from the library or my phone, in the order I choose, so that the post is ready to upload.

#### Acceptance Criteria

1. THE Social_Draft SHALL hold one ordered set of up to 10 Draft_Photos shared by both Channels.
2. THE editor SHALL list the eligible Library_Photos for the Source and let the Owner add them. A Library_Photo is eligible when it is a JPEG, PNG or WebP image linked through `EventMedia`, `ProductMedia` or `VariantMedia` to the Source's event, or to the Source's product or variant (for a Workshop Batch, the batch's variant and its product).
3. THE editor SHALL let the Owner upload JPEG, PNG or WebP photos from the device (including a phone camera or photo library), several at once, and SHALL reject other types and files over the image size limit with a clear message.
4. THE Penguin_Plank_Api SHALL validate every upload with the existing allowlist, magic-byte and size rules, and SHALL store it under a random key that is never derived from the client file name.
5. THE editor SHALL let the Owner move a photo earlier or later with buttons and remove a photo. Removing a Draft_Photo SHALL NOT delete a Library_Photo's `MediaAsset`.
6. THE order SHALL be saved by the Penguin_Plank_Api so that it persists after the draft is closed and reopened.
7. THE Planner SHALL keep Uploaded_Photos private: no public URL, no listing in the media library, and no access without the Owner role.

### Requirement 7: Captions and editing

**User Story:** As the Owner, I want to edit each caption on its own and keep my edits, so that the post sounds like me.

#### Acceptance Criteria

1. THE editor SHALL show a separate editable caption for Facebook and for Instagram, each with a character counter and a note when the Instagram caption passes 2,200 characters or 30 hashtags.
2. THE Social_Draft SHALL save both captions and the target date when the field loses focus, when the Owner presses Save, and before the Owner leaves the page, and SHALL show "Saved" or an error.
3. THE Planner SHALL fill template text only when the draft is created or when the Owner chooses "Refresh from current details" and confirms that both captions will be replaced.
4. THE Planner SHALL NOT change a caption in any other situation, including when the draft is reopened, when source details change, and when a photo or a status changes.
5. THE editor SHALL refuse to save over a newer version of the draft and SHALL offer to reload, as the rest of the app does.

### Requirement 8: Per-channel status, recorded by hand

**User Story:** As the Owner, I want to record what I did in Meta Business Suite, so that I know what is still to post.

#### Acceptance Criteria

1. THE Social_Draft SHALL track Draft, Scheduled or Published separately for Facebook and for Instagram.
2. THE Owner SHALL record a Channel_Status by hand, with an optional live post URL.
3. THE Penguin_Plank_Api SHALL accept a post URL only when it is an absolute https URL of at most 2,048 characters, and SHALL reject it otherwise.
4. THE Planner SHALL show a recorded post URL as a link that opens in a new tab without sending the referrer.
5. WHEN a Channel_Status changes, THE other Channel's status, both captions and the photos SHALL stay unchanged.
6. THE Planner SHALL NOT change a Channel_Status automatically, and SHALL record when it was last changed.

### Requirement 9: Copy, download and open Meta Business Suite

**User Story:** As the Owner on my phone, I want one tap to copy a caption and get my photos in order, so that posting takes a minute.

#### Acceptance Criteria

1. THE editor SHALL offer "Copy caption" for each Channel that copies that Channel's current caption text to the clipboard and confirms it, and SHALL fall back to selecting the text when the clipboard is unavailable.
2. THE editor SHALL offer a download of each photo and a "Download all in order" zip. Downloaded file names SHALL start with the photo's position ("01", "02") and SHALL NOT include the client's original file name or any caption.
3. THE editor SHALL offer "Open Meta Business Suite", a link to `https://business.facebook.com/latest/composer` that opens in a new tab.
4. WHEN the Owner copies a caption or downloads photos, THE Planner SHALL NOT change either Channel_Status.

### Requirement 10: Warn when details change, without rewriting

**User Story:** As the Owner, I want to be told when what I drafted is out of date, so that I do not post wrong details.

#### Acceptance Criteria

1. WHEN a Social_Draft is opened, THE Planner SHALL compare its Facts_Snapshot with the current Public_Facts and SHALL list each difference as a warning: the event name, date, hours or location changed; the product name or storefront URL changed; the workshop stage changed; the Availability_State changed; and the Source no longer exists.
2. WHEN the Owner copies a caption or downloads photos, THE Planner SHALL check again and SHALL show any warning next to the result.
3. THE warnings SHALL NOT rewrite a caption.
4. WHEN the Owner chooses "Refresh from current details", THE Planner SHALL replace the Facts_Snapshot and clear the warnings.

### Requirement 11: Responsive and accessible

**User Story:** As the Owner on a phone, I want the flow to work in a narrow window.

#### Acceptance Criteria

1. THE list, create page and editor SHALL work at 390 px wide with no sideways scrolling, in one column, with touch targets of at least 44 px.
2. THE editor SHALL announce Saved, Copied, status and error results through a polite live region and SHALL NOT use colour alone for a status.
3. THE Web_Client SHALL use only existing theme classes and the shared `StatusBadge` for statuses.

### Requirement 12: Verification and documentation

**User Story:** As the Owner, I want proof it works, and a clear record of what was and was not built.

#### Acceptance Criteria

1. THE change SHALL include unit tests for the templates, the availability policy, the warning comparison, the status and URL rules, the photo order rules and the filename rule, including the allowlist sentinel test in Requirement 4.
2. THE change SHALL include integration tests against real SQL Server for the migration, the stores, and the Source reads, and acceptance tests for the Owner-only rule on every route.
3. THE change SHALL include a browser test of create, edit, copy and download in a 390 px viewport, and the event and wholesale-batch scenarios from the acceptance checks.
4. THE change SHALL document the scope change, the configuration, the migration and the manual verification steps in `docs/social-content-planner.md` and in the pull request.
5. THE change SHALL keep the format check, the warnings-as-errors build and every existing test passing, and any pre-existing failure SHALL be reported separately, not fixed in this change.
