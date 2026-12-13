# Design Document

## Overview

A new Marketing feature in the existing layers. Pure rules live in `PenguinPlank.Domain.Marketing`. The use cases and boundaries live in `PenguinPlank.Application.Marketing`. EF stores, readers and the private photo store live in `PenguinPlank.Infrastructure.Marketing`. Owner-only endpoints live in `PenguinPlank.Api`. Contracts, a typed API client and Blazor pages live in `PenguinPlank.Contracts`, `Web/Api` and `Web/Pages/Marketing`.

Three decisions carry the safety rules:

1. **A closed set of public facts.** Templates take one record, `SocialPublicFacts`, and nothing else. The Infrastructure source reader builds it with explicit projections of allowlisted columns. No entity, order, buyer, cost or note ever reaches the Domain or Application layers, so a leak is not possible by construction. A sentinel integration test proves it end to end.
2. **Private photos on a separate path.** Uploaded photos use their own private file store and Owner-only endpoints, modelled on production attachments. They are never `MediaAsset` rows, so `/api/v1/media` cannot return them. Library photos are only referenced by id, and their bytes are streamed through the Owner-only draft routes.
3. **Captions are never rewritten implicitly.** Only create and an explicit, confirmed "Refresh from current details" fill template text. Opening, copying, downloading and status changes never touch a caption. Staleness is shown as warnings by comparing a saved `Facts_Snapshot` with the current facts.

## Architecture

```mermaid
flowchart LR
    subgraph Web
        L[ContentPlannerList] --> C[SocialDraftCreate]
        C --> E[SocialDraftEditor]
        EV[Event / Product / Variant / Workshop pages] -->|Create social draft| C
    end
    subgraph Api["PenguinPlank.Api (OwnerOnly)"]
        SE["/api/v1/social-drafts ..."]
    end
    subgraph App["Application.Marketing"]
        SV[SocialDraftService]
        AV[SocialAvailabilityService]
    end
    subgraph Dom["Domain.Marketing (pure)"]
        TB[SocialCaptionBuilder]
        AP[SocialAvailabilityPolicy]
        WC[SocialFactsComparer]
        SP[SocialStatusPolicy / SocialPhotoOrderPolicy / SocialPhotoFileName]
    end
    subgraph Infra["Infrastructure.Marketing"]
        SR[EfSocialSourceReader]
        LP[EfSocialLibraryPhotoReader]
        DS[EfSocialDraftStore]
        PS[LocalSocialPhotoStore]
    end
    E --> SE --> SV
    SV --> TB & AP & WC & SP
    SV --> SR & LP & DS & PS & AV
    AV --> FS[IFulfillmentStockReader] & IR[IInventoryReader]
```

## Components and Interfaces

### Domain (pure, unit tested)

| Type | Detail |
|---|---|
| `SocialSourceType`, `SocialTemplate`, `SocialChannel`, `SocialChannelStatus`, `AvailabilityState` | Enums. Stored as strings. |
| `SocialPublicFacts` | Sealed record, the **closed allowlist**: `EventName`, `EventStartLocal` (`DateTime?`), `EventEndLocal`, `EventTimezone`, `EventVenue`, `EventAddress`, `ProductName`, `StorefrontUrl`, `StageLabel`, `Availability` (`AvailabilityState?`). Nothing else may be added without a spec change. A unit test pins the exact property names. |
| `SocialCaptionBuilder.Build(SocialTemplate, SocialPublicFacts, SocialChannel)` | Deterministic text. Wording below. Returns the caption. Skips any sentence whose value is missing. |
| `SocialAvailabilityPolicy.Evaluate(int? shopifyAvailable, bool unknownReason, DateTimeOffset? syncedAtUtc, int? localUnallocated, DateTimeOffset now, TimeSpan freshnessLimit)` | Unknown when Shopify's quantity is unknown or `localUnallocated` is unknown; Stale when `now - syncedAtUtc > freshnessLimit` (or no sync time); OutOfStock when `min(shopify, local)` is zero or below; otherwise Available. Checked in that order. Also returns a one-sentence reason used in the warning. |
| `SocialFactsComparer.Compare(SocialPublicFacts snapshot, SocialPublicFacts current, bool sourceExists)` | Returns an ordered list of `SocialWarning(Code, Message)` for: SourceMissing, EventNameChanged, EventDateChanged, EventHoursChanged, EventLocationChanged, ProductNameChanged, StorefrontUrlChanged, StageChanged, AvailabilityChanged. Event comparisons use the local start and end values and timezone. |
| `SocialStatusPolicy` | `Validate(SocialChannelStatus status, string? postUrl)`: the URL must be absolute https, at most 2,048 characters, and is cleared when the status is Draft. `Normalize` trims. |
| `SocialPhotoOrderPolicy` | `Add(count, max)`, `Move(order, id, direction)`, `Reorder(currentIds, requestedIds)` (the request must be a permutation of the current ids), `Resequence(count)`. `MaxPhotos = 10`. |
| `SocialPhotoFileName.For(int position, string sourceLabel, string mimeType)` | "01-cherry-cutting-board.jpg": two-digit position, a slug of the public source label (letters, digits, hyphens, at most 40 characters, "post" when empty), and an extension from the MIME type (jpg, png, webp). Never the client file name. |
| `SocialDraft` and `SocialDraftPhoto` entities | See Data Models. |

### Caption wording (fixed templates)

Date and time use the event's own timezone, `CultureInfo.InvariantCulture`, with formats `ddd, MMM d` and `h:mm tt`. A same-day event reads "Sat, Dec 12 · 10:00 AM – 4:00 PM"; a multi-day event reads "Sat, Dec 12, 10:00 AM – Sun, Dec 13, 4:00 PM". Location is `Venue, Address`, or whichever exists.

| Template | Facebook | Instagram |
|---|---|---|
| Market Announcement | `We'll be at {EventName}!` / `{date and hours}` / `{location}` / `Come say hi and see what's new on the table.` | the same four lines, then `#handmade #woodworking #shoplocal #craftmarket` |
| Product Restock, Available | `Back in stock: {ProductName}.` / `Made by hand in our workshop.` / `Shop it here: {StorefrontUrl}` | `Back in stock: {ProductName}.` / `Made by hand in our workshop.` / `Link in bio to shop.` (only when a URL is known) / `#handmade #woodworking #shoplocal` |
| Product Restock, not Available (spotlight) | `Spotlight: {ProductName}.` / `Made by hand in our workshop.` / `Take a look: {StorefrontUrl}` | `Spotlight: {ProductName}.` / `Made by hand in our workshop.` / `Link in bio to see more.` / `#handmade #woodworking #shoplocal` |
| Behind the Scenes | `A peek behind the scenes: {ProductName} is in the {StageLabel} stage in the workshop.` (without a stage: `A peek behind the scenes: we're working on {ProductName} in the workshop.`) | the same line, then `#behindthescenes #handmade #woodworking` |

The words "back in stock", "restocked" and "available now" appear only in the Available restock template. A unit test asserts that for every non-Available state.

### Application

| Item | Detail |
|---|---|
| `SocialPlannerOptions` | `StockFreshnessHours` (default 24, validated 1 to 168), registered from `IOptions` at the composition root; Application takes the plain object. |
| `ISocialSourceReader` | `ReadAsync(SocialSourceType, Guid sourceId, Guid? variantId, ct)` returns `Result<SocialSourceInfo>`: `SocialPublicFacts` without availability, the public source label, the default target date, and the variant to evaluate (the batch's variant, the chosen variant, or null). Failure NotFound. Implementation is Infrastructure. |
| `ISocialLibraryPhotoReader` | `ListEligibleAsync(sourceType, sourceId, variantId, ct)` returns `(MediaAssetId, Caption?, MimeType, SizeBytes)`; `OpenAsync(mediaAssetId, ct)` streams the bytes through the existing `IFileStore` and returns metadata. |
| `ISocialPhotoStore` | `SaveAsync(upload, ct)` validates (image allowlist, magic bytes, size from business settings) and stores under a random key; `OpenAsync(key)`; `DeleteAsync(key)`. Own folder `social-photos` under `FileStore:RootPath`. |
| `ISocialDraftStore` | Persistence of drafts and photo rows: list (filter and paging), get with photos, insert, update with `expectedVersion`, status update, photo add / remove / reorder (transactional). No `IQueryable` leaves the store. |
| `SocialAvailabilityService` | `EvaluateAsync(variantId, ct)` reads `IFulfillmentStockReader` (Shopify available, unknown reason, `SyncedAtUtc`) and `IInventoryReader.GetAvailableQuantityAsync` (workshop minus allocations), then calls `SocialAvailabilityPolicy` with `TimeProvider` and the options. |
| `SocialDraftService` | Use cases, all requiring `Role.Owner` and returning `Result`: `PreviewAsync`, `CreateAsync` (idempotent), `ListAsync`, `GetAsync` (with warnings), `GetWarningsAsync`, `UpdateAsync` (captions and target date, `expectedVersion`), `SetChannelStatusAsync`, `RefreshAsync` (replaces both captions and the snapshot), `ListLibraryPhotosAsync`, `AddLibraryPhotoAsync`, `UploadPhotosAsync` (idempotent per file), `ReorderPhotosAsync`, `RemovePhotoAsync`, `OpenPhotoAsync`, `OpenAllPhotosAsync`. A new draft's Facts_Snapshot is serialized from `SocialPublicFacts` only. |

### API (all `OwnerOnly`, under `/api/v1/social-drafts`)

| Route | Notes |
|---|---|
| `GET /` | List, query `status` (all, needs-action, done), paging. |
| `GET /preview` | Query `sourceType`, `sourceId`, `variantId`, `template`; returns captions, availability state and warnings. No data is stored. |
| `POST /` | Create. Needs `Idempotency-Key` and the CSRF token. |
| `GET /{id}` | Draft, photos, and warnings. Sets `ETag`. |
| `GET /{id}/warnings` | Warnings only, for the check before copy or download. |
| `PUT /{id}` | Captions and target date, `If-Match`. |
| `POST /{id}/refresh` | Replace captions and snapshot, `If-Match`. |
| `PUT /{id}/channels/{facebook\|instagram}/status` | Status and optional post URL, `If-Match`. |
| `GET /{id}/library-photos` | Eligible Library_Photos. |
| `POST /{id}/photos/library` | `{ mediaAssetId }`. |
| `POST /{id}/photos` | Multipart, one or more image files; antiforgery checked by hand like production attachments; costly rate limit. |
| `PUT /{id}/photos/order` | `{ photoIds: [...] }`, must be a permutation. |
| `DELETE /{id}/photos/{photoId}` | Removes the row; deletes an Uploaded_Photo's file. |
| `GET /{id}/photos/{photoId}/content` | Inline image for the editor, or `?download=true` for an ordered file name. |
| `GET /{id}/photos.zip` | All photos in order, stored (no compression), streamed. |

Photo responses set `Cache-Control: private, no-store`, `X-Content-Type-Options: nosniff` and `Content-Disposition` with the ordered file name. Photo operations do not change the draft row's version, so a caption save never fails because a photo moved.

### Web

| Item | Detail |
|---|---|
| Navigation | A "Marketing" section (Owner only) after Sales, with one tab "Content Planner" at `marketing/content-planner`. `NavigationCatalog` match routes include `marketing`. |
| Pages | `ContentPlannerList` (`/marketing/content-planner`), `SocialDraftCreate` (`/marketing/content-planner/new?sourceType=&sourceId=&variantId=`), `SocialDraftEditor` (`/marketing/content-planner/{id}`), each wrapped in `OwnerOnly`. |
| Components | `DraftPhotoSet` (library picker, `InputFile multiple accept="image/jpeg,image/png,image/webp"`, move earlier or later, remove, download), `ChannelCard` (caption, counter, Copy caption, status buttons, post URL), `DraftWarnings`. |
| `ISocialDeviceTools` | `CopyTextAsync`, `SaveBytesAsync` over `IJSRuntime`; two functions added to `wwwroot/js/file-saver.js` (`copyText` with a textarea-select fallback, `saveBytes`). Faked in tests. |
| Entry points | An Owner-only "Create social draft" link on the event details page, the product and variant edit pages, and the workshop details panel (the selected batch). |
| Saving | Caption inputs save on blur and via a Save button; the editor also saves pending edits before navigating away (`NavigationManager.RegisterLocationChangingHandler`). Status shown in a polite live region. |

### Configuration

`SocialPlanner:StockFreshnessHours` (default 24). No new secrets. The Business Suite URL is a constant in the Web project.

## Data Models

Migration `AddSocialDrafts` (additive only, no data change):

| Table `SocialDrafts` | Type |
|---|---|
| `Id` | uniqueidentifier PK |
| `SourceType` | nvarchar(16), check in (Event, Product, Variant, Batch) |
| `SourceId` | uniqueidentifier |
| `VariantId` | uniqueidentifier null (no FK; the variant is evaluated, not owned) |
| `Template` | nvarchar(32), check in (MarketAnnouncement, ProductRestock, BehindTheScenes) |
| `SourceLabel` | nvarchar(200) (public label) |
| `TargetDate` | date null |
| `FacebookCaption`, `InstagramCaption` | nvarchar(max) |
| `FacebookStatus`, `InstagramStatus` | nvarchar(16), check in (Draft, Scheduled, Published) |
| `FacebookPostUrl`, `InstagramPostUrl` | nvarchar(2048) null |
| `FacebookStatusChangedAtUtc`, `InstagramStatusChangedAtUtc` | datetimeoffset null |
| `FactsSnapshot` | nvarchar(max) (JSON of `SocialPublicFacts`) |
| `CreatedAtUtc`, `UpdatedAtUtc`, `RowVersion` | as other aggregates |

| Table `SocialDraftPhotos` | Type |
|---|---|
| `Id` | uniqueidentifier PK |
| `SocialDraftId` | FK to SocialDrafts (restrict) |
| `SortOrder` | int |
| `MediaAssetId` | FK to MediaAssets (restrict), null for an upload |
| `StorageKey` | nvarchar(200) null, set for an upload |
| `MimeType`, `SizeBytes`, `Checksum` | for uploads (and copied for library photos) |
| check | exactly one of `MediaAssetId` and `StorageKey` is set |

Indexes: `SocialDrafts (TargetDate, UpdatedAtUtc)`, `SocialDrafts (SourceType, SourceId)`, `SocialDraftPhotos (SocialDraftId, SortOrder)` (not unique, so reordering is one transaction without temporary values). Mind the model-wide restrict-delete convention and the audit interceptor.

## Error Handling

| Situation | Behavior |
|---|---|
| Staff or anonymous | 403 or 401 on every route; the page shows the existing forbidden state. |
| Source missing at create | 404 problem. For an open draft: the SourceMissing warning, no failure. |
| Stale ETag | 412 and the existing stale-edit prompt to reload. |
| Upload type, signature or size rejected | 400 with the existing upload messages, nothing stored. |
| More than 10 photos | 400 "A draft can hold at most 10 photos." |
| Reorder set differs from current | 400 with "The photos changed. Reload the draft." (the codebase has no Conflict error code, and adding one is a cross-cutting change); the editor reloads on this failure. |
| Bad post URL | 400 naming the rule. |
| Shopify or stock read fails | The draft still creates; availability is Unknown, with the spotlight wording and a warning. |
| Clipboard unavailable | The page selects the caption text and says "Press Ctrl+C or long-press to copy." |

## Testing Strategy

- **Unit (xUnit, CsCheck where useful):** caption text for every template and channel with and without each optional fact, the forbidden-words rule for non-Available states, availability for fresh, committed-to-zero, allocated-to-zero, stale and unknown, the facts comparer for each change, status and URL rules, photo order, file name rule, and a pin of the `SocialPublicFacts` property names.
- **Integration (real SQL Server, `AcceptanceApiFactory`):** migration and constraints; the source reader for an event, product, variant and a **wholesale batch seeded with sentinel buyer, order, cost and note text**, asserting the sentinel never appears in the draft row, the snapshot, the captions, a photo response or the zip; the library photo reader; the availability cases against real sync snapshots and allocations; the auth matrix (anonymous 401, Staff 403, Owner 200) on every route including photo content and zip; Staff cannot fetch a draft photo through `/api/v1/media`.
- **Component (bUnit):** list, create (templates per source, variant requirement, availability warning), editor (independent captions, autosave, photo reorder, copy and download calling the device tools fake, status buttons leave the other channel unchanged, warnings on open and on copy, refresh confirm).
- **Browser (Playwright, 390 px):** the event scenario (two photos, edit captions, reload, order persists, Facebook Scheduled, Instagram Draft), the wholesale batch scenario, Staff blocked, and copy and download in a narrow viewport.
- **Manual:** steps in `docs/social-content-planner.md`.
