# Social content planner (Marketing, Content Planner)

The planner turns an event, product, variant or workshop batch into Facebook and Instagram post drafts. The app prepares captions and photos. The Owner schedules and publishes in Meta Business Suite by hand, then records the result in the app. The planner is Owner-only.

## What it does

- Creates a draft from the "Create social draft" button on the Event, Product, Variant and Workshop details pages (Owner only).
- Fills two separate captions (Facebook, Instagram) from fixed text templates: Market Announcement (events), Product Restock and Behind the Scenes (products, variants, batches). No AI or random text.
- Reads only public facts: event name, dates, hours, venue and address; public product name and storefront URL; the batch's stage label; and the availability state of the chosen variant.
- Holds up to 10 ordered photos per draft, shared by both channels. Photos come from the library (JPEG, PNG or WebP images already linked to the event, product or variant) or are uploaded from the device (JPEG, PNG or WebP only).
- Tracks Draft, Scheduled or Published per channel, set by hand, with an optional https post URL.
- Offers Copy caption, per-photo download, "Download all in order" (zip, files named `01`, `02`, and so on) and a link to `https://business.facebook.com/latest/composer`. None of these change a status.
- Compares the saved facts with the current facts when a draft is opened and lists differences as warnings. It never rewrites a caption. "Refresh from current details" replaces both captions after confirmation.
- Saves with optimistic concurrency (ETag and If-Match).

## What it does not do

No Meta login or API access, approval snapshots, per-destination approval, scheduled delivery URLs, publishing, background scheduler, retry or reconciliation, analytics, comments or direct messages, ads, Pinterest, or calendar grid. There is no draft delete.

## Scope change against the master spec

`Steering/Penguin-Plank-Kiro-Spec.md` R15 describes approved, API-driven publishing, and Phase G lists G1 to G4. This feature pulls forward the manual export fallback of G4 and a slice of G2 (drafts with linked media, captions, destination channel and related event or product). G1 (Meta API eligibility), G3 (platform publishing and reconciliation), the approval-snapshot, schedule and approved-media-delivery parts of G2, and the approval-invalidation and token-expiry tests of G4 stay open. No Phase G item is checked. Direct publishing remains on the roadmap.

## Restock wording and availability

The availability state of the chosen variant is:

| State | When |
| --- | --- |
| Unknown | Shopify quantity is unknown (not linked, not synced, no record) |
| Stale | The last Shopify stock sync is older than `StockFreshnessHours` |
| OutOfStock | Sellable quantity is zero |
| Available | Otherwise |

Sellable quantity is the lower of the Shopify available quantity at the workshop and the workshop quantity not held by allocations. Only Available allows "back in stock" wording, and it never prints a quantity. For the other states the Product Restock template writes a product spotlight and the draft shows a warning that names the state.

The workshop stage label rule: a batch's public label is the name of its current stage; internal order channel, ids and numbers, buyer or retailer names, costs, prices, notes, fees, SKUs, attachments and quantities are never read.

## Configuration

```json
"SocialPlanner": { "StockFreshnessHours": 24 }
```

`SocialPlanner:StockFreshnessHours` is the longest age of a Shopify stock sync that still counts as fresh. Default 24, allowed 1 to 168. A value outside the range fails options validation.

Photos use the existing `FileStore` settings. They are stored under `<FileStore:RootPath>/social-photos` with random keys that are never derived from the client file name. Image size limit is `FileStore:ImageMaxBytes` (default 20 MB). An oversize upload is rejected with 413.

## API

All routes are under `/api/v1/social-drafts` and require the Owner role (401 anonymous, 403 Staff).

| Route | Purpose |
| --- | --- |
| `GET /` | List drafts (status filter, paging) |
| `GET /preview` | Captions, availability and warnings a create would give |
| `POST /` | Create (Idempotency-Key required) |
| `GET /{id}`, `GET /{id}/warnings` | Read, re-check warnings |
| `PUT /{id}`, `POST /{id}/refresh` | Save captions and date, refresh (If-Match) |
| `PUT /{id}/channels/{channel}/status` | Record a channel status (If-Match) |
| `GET /{id}/library-photos`, `POST /{id}/photos/library` | List and add library photos |
| `POST /{id}/photos`, `PUT /{id}/photos/order`, `DELETE /{id}/photos/{photoId}` | Upload, reorder, remove |
| `GET /{id}/photos/{photoId}/content`, `GET /{id}/photos.zip` | Download |

Uploaded draft photos are not `MediaAsset` rows and cannot be reached through `/api/v1/media`. Library photos added to a draft are ordinary `MediaAsset` rows, so Staff can still reach them through `/api/v1/media`, as before. Removing a library photo from a draft does not delete the `MediaAsset`.

## Migration

Migration `AddSocialDrafts` creates the tables `SocialDrafts` and `SocialDraftPhotos`. It is additive. It is not applied to the dev database by this change. Back up the database first, then apply it with `deploy\Apply-Migrations.ps1` (see `docs/runbook-deployment-backup-restore.md`).

## Manual verification

1. Sign in as Owner. Confirm Marketing, Content Planner appears in the sidebar. Sign in as Staff and confirm it does not, and that `/api/v1/social-drafts` answers 403.
2. Open an event, choose "Create social draft", pick Market Announcement, create. Check both captions contain only the event name, date, hours and location.
3. Edit the Facebook caption, leave the field, confirm "Saved". Reload and confirm the edit persists.
4. Upload two JPEG photos from a phone or computer, move one earlier, reload, confirm the order persists. Try a PDF and confirm it is rejected.
5. Copy the Instagram caption, confirm "Copied". Download all in order and confirm files are named `01…`, `02…`. Confirm neither action changed a status.
6. Mark Facebook Scheduled with an https post URL. Confirm Instagram stays Draft. Try an `http://` URL and confirm it is rejected.
7. Change the event's venue, reopen the draft, confirm a warning appears and the caption is unchanged. Choose Refresh from current details and confirm the warning clears.
8. Create a Product Restock draft for a variant with no recent Shopify sync and confirm a spotlight caption and a warning, not "back in stock".
9. At 390 px wide, confirm the list, create page and editor have no sideways scrolling.

## Known limitations

- Dev data has no media or storefront listings, so library photos and storefront URLs cannot be seen there without adding some.
- Drafts cannot be deleted.
- Only JPEG, PNG and WebP photos are accepted. Video is not supported.
- Statuses are recorded by hand. The app does not know whether a post was really published.
