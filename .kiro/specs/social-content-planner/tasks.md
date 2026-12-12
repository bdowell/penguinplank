# Implementation Plan: Social Content Planner MVP

## Overview

Domain rules first, then persistence and the application layer in parallel, then the infrastructure readers and stores, the API, the Blazor client and the create-draft entry points, then browser tests, and finally documentation, the full verification run and the pull request. Each task owns its own files so independent tasks can run side by side.

Conventions:

- Follow `C:\Users\Bret\.kiro\steering\coding-standards.md` (pure functions for rules, constructor injection, `TimeProvider`, Owner actor passed explicitly, typed results, real SQL Server for relational behavior).
- New `.cs` files use CRLF line endings and UTF-8 without a BOM. `.razor` and `.css` files use CRLF.
- Do not touch the Mobile project. Do not fix unrelated failures in this change; report them.
- Templates may read only `SocialPublicFacts` (requirement 4). Never add a field to it without changing the spec.

## Tasks

- [x] 1. Domain: facts, templates, policies and entities
  - Create in `src/PenguinPlank.Domain/Marketing`: the enums, `SocialPublicFacts`, `SocialCaptionBuilder`, `SocialAvailabilityPolicy`, `SocialFactsComparer` with `SocialWarning`, `SocialStatusPolicy`, `SocialPhotoOrderPolicy`, `SocialPhotoFileName`, and the `SocialDraft` and `SocialDraftPhoto` entities, exactly as in the design.
  - Add unit tests in `tests/UnitTests/Marketing`: every template and channel with and without each optional fact, the exact caption text from the design table, the forbidden-words rule for non-Available states, availability for fresh, committed to zero, allocated to zero, stale and unknown (and the check order), each comparer warning, status and URL validation, photo order rules, the file name rule, and a test that pins the property names of `SocialPublicFacts`.
  - _Requirements: 4.1, 4.2, 4.3, 4.4, 4.5, 5.1, 5.2, 5.3, 5.4, 5.5, 6.1, 8.1, 8.3, 9.2, 10.1, 12.1_

- [~] 2. Persistence: EF configuration and migration
  - Add the DbContext sets, the entity configurations, the check constraints and indexes, and the migration `AddSocialDrafts` (additive only). Follow the model-wide restrict-delete convention and the audit interceptor.
  - Add schema integration tests against real SQL Server (constraints reject a bad status, a bad source type, a photo with both or neither of `MediaAssetId` and `StorageKey`), and run `dotnet ef migrations has-pending-model-changes`.
  - _Requirements: 6.1, 8.1, 12.2_

- [~] 3. Application and contracts: boundaries, service and options
  - Create the Application boundaries (`ISocialSourceReader`, `ISocialLibraryPhotoReader`, `ISocialPhotoStore`, `ISocialDraftStore`), `SocialPlannerOptions` with validation, `SocialAvailabilityService`, and `SocialDraftService` with every use case in the design, each requiring the Owner role. Create the request and response contracts in `PenguinPlank.Contracts/Marketing`.
  - Add unit tests with hand-written fakes: Owner-only on every use case, create fills captions and a snapshot only from facts, update never touches the captions on any other action, refresh replaces both captions and the snapshot, status changes leave the other channel and the captions unchanged, copy and download paths do not change status, warnings on get, the stale-version result, the photo limit and permutation rules, availability service rules with a fixed clock, and the failure fallback to Unknown.
  - _Requirements: 1.2, 3.4, 3.5, 5.1, 5.2, 5.3, 7.2, 7.3, 7.4, 7.5, 8.2, 8.5, 8.6, 9.4, 10.1, 10.2, 10.3, 10.4, 12.1_

- [~] 4. Infrastructure: source reader, library photo reader, draft store and photo store
  - Implement `EfSocialSourceReader` with explicit projections of the allowlisted columns only (event: name, local start and end, timezone, venue, address; product: name; variant: its Shopify `ChannelListing.Url` or the product's; batch: its variant, the product name and the current stage label of the open line with the most units, ties by stage order). Implement `EfSocialLibraryPhotoReader` (JPEG, PNG and WebP `MediaAsset` images linked by `EventMedia`, `ProductMedia` and `VariantMedia` as in requirement 6.2), `EfSocialDraftStore`, and `LocalSocialPhotoStore` (own `social-photos` folder, validated with the existing upload policy, random keys, never listed in the media library).
  - Add integration tests against real SQL Server: each source type reads only the allowed fields; a wholesale batch seeded with sentinel buyer, retailer, order id and number, cost, notes and attachment names yields facts that contain none of them; eligible-photo rules; draft store round trips including photo order, concurrency and transactional reorder; photo store validation and cleanup.
  - _Requirements: 4.2, 4.3, 4.6, 6.2, 6.4, 6.5, 6.6, 6.7, 12.2_

- [~] 5. API: Owner-only endpoints and composition
  - Add `SocialDraftEndpoints` for every route in the design under `OwnerOnly`, register everything in the composition root, bind `SocialPlannerOptions` from `SocialPlanner` configuration, add idempotency and CSRF handling like production attachments, the photo response headers, and the streamed zip.
  - Add acceptance tests (real SQL Server): the auth matrix on every route (anonymous 401, Staff 403, Owner success), including photo content, download and zip; a Staff request to `/api/v1/media/{id}/content` for a draft photo's key or id finds nothing; create from an event; the restock cases with real sync snapshots, an allocation and a stale snapshot; the sentinel test through the API on the draft, the warnings, the photo routes and the zip; and the status and URL rules.
  - _Requirements: 1.2, 1.4, 1.5, 3.1, 3.2, 3.3, 5.6, 6.7, 8.3, 9.2, 12.2_

- [~] 6. Web foundation: API client, device tools and navigation
  - Add `ISocialDraftApiClient` and its implementation (multipart upload, byte download, ETag handling like the other clients), `ISocialDeviceTools` with `copyText` and `saveBytes` in `wwwroot/js/file-saver.js`, the Owner-only Marketing section in `NavigationCatalog`, DI registration, and the test doubles.
  - Add unit tests: client requests and headers, the navigation entry for Owner and absent for Staff, and the existing navigation tests updated.
  - _Requirements: 1.1, 9.1, 9.3, 11.3_

- [~] 7. Web pages: planner list, create page and editor
  - Build `ContentPlannerList`, `SocialDraftCreate`, `SocialDraftEditor`, `DraftPhotoSet`, `ChannelCard` and `DraftWarnings` per the design: the list with status filter, paging and `StatusBadge`s; the create page with compatible templates, the variant choice for a product restock and the availability warning; the editor with independent captions and counters, autosave on blur, Save, save before leaving, photo picker, upload, move and remove, copy and ordered downloads, the zip, the Business Suite link, per-channel status buttons with an optional post URL, warnings on open and re-checked on copy and download, and "Refresh from current details" with a confirmation.
  - Add bUnit tests for every behavior in requirements 2, 3, 5.6, 6, 7, 8, 9, 10 and 11.2, including that copy and download leave statuses unchanged and that a status change leaves the other channel unchanged.
  - _Requirements: 2.1, 2.2, 2.3, 2.4, 2.5, 3.2, 3.3, 5.6, 6.2, 6.3, 6.5, 7.1, 7.2, 7.3, 7.4, 7.5, 8.2, 8.3, 8.4, 8.5, 9.1, 9.2, 9.3, 9.4, 10.1, 10.2, 11.1, 11.2_

- [~] 8. Web entry points: Create social draft links
  - Add an Owner-only "Create social draft" link to the event details page, the product edit and variant edit pages, and the workshop details panel for the selected batch, each linking to the create page with the source type and ids. Hidden for Staff.
  - Add bUnit tests for each page for Owner and Staff.
  - _Requirements: 1.3, 3.1, 12.1_

- [~] 9. Browser tests for the acceptance scenarios
  - Add Playwright tests: the event scenario in a 390 px viewport (create, add two photos, edit the two captions separately, reload, check text and photo order, record Facebook Scheduled and check Instagram stays Draft, copy and download leave statuses unchanged); the wholesale batch scenario (behind the scenes draft with no buyer, order, cost, notes or internal attachment text anywhere on the page or in the export, and the Staff user blocked at the page, the API and the media route); and the restock wording for fresh, zero and stale or unknown stock. Check no horizontal scroll at 390 px.
  - _Requirements: 1.2, 5.4, 5.5, 6.6, 7.2, 8.1, 8.5, 9.4, 11.1, 12.3_

- [~] 10. Documentation, full verification and pull request
  - Write `docs/social-content-planner.md` (what it does and does not do, the scope change against R15 and G4, the configuration, the migration summary, manual verification steps, and the known limitations). Add a dated note under Phase G in `Steering/Penguin-Plank-Kiro-Spec.md` that the manual export fallback and a slice of drafts were delivered early and that G1 to G3 stay open, without checking any G item.
  - Run the format check, the warnings-as-errors build, and the whole UnitTests, IntegrationTests and BrowserTests projects. Report any pre-existing failure separately and do not fix unrelated CI issues. Push the branch and open a pull request with the migration summary, tests run and manual verification steps. Do not merge it.
  - _Requirements: 12.4, 12.5_

## Notes

- All ten tasks are required. There are no optional tasks.
- Tasks 2 and 3 can run together after task 1. Tasks 4 and 6 follow. Tasks 5, 7 and 8 follow those. Task 9 needs 5, 7 and 8.
- Task 4's batch stage label rule (the open line with the most units, ties by stage order) is a design decision to confirm in review.

## Task Dependency Graph

```json
{
  "waves": [
    { "id": 0, "tasks": ["1"] },
    { "id": 1, "tasks": ["2", "3"] },
    { "id": 2, "tasks": ["4", "6"] },
    { "id": 3, "tasks": ["5", "7", "8"] },
    { "id": 4, "tasks": ["9"] },
    { "id": 5, "tasks": ["10"] }
  ]
}
```
