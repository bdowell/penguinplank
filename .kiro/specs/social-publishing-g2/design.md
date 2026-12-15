# Design Document

## Dependency on G1

G1's findings and decision record (`docs/meta-publishing-eligibility.md`) are authored on branch `docs/g1-meta-publishing-eligibility` (PR #58), which has not merged. This G2 design is authored on `docs/g2-social-publishing-spec`, based on that G1 branch, and depends on it: G1 (PR #58) must merge before the G2 branch merges. Every G1 citation in this design (F1 to F6, I1 to I10, Q1 to Q14) reflects the state of the unmerged G1 branch at the time this design was written and may change if G1's own review changes a finding before it merges.

## Overview

G2 adds Owner-approved direct publishing preparation behind the merged Social Content Planner. The planner keeps producing drafts and manual exports. G2 adds a second path: the Owner approves a draft per platform, the system freezes an immutable snapshot, prepares media, schedules the post on the server and publishes through a narrow Meta boundary.

The whole feature is built and tested against fakes. Nothing in G2's implementation tasks calls Meta. The real Meta adapters are a small set of separate, Owner-gated tasks at the end of the plan.

Code is C# on .NET 10 in the existing layers, in a `Publishing` sub-namespace of Marketing: `PenguinPlank.Domain.Marketing.Publishing`, `PenguinPlank.Application.Marketing.Publishing`, `PenguinPlank.Infrastructure.Marketing.Publishing` (EF stores, token vault, media, fail-closed and real Meta adapters), Owner-only endpoints in `PenguinPlank.Api`, contracts in `PenguinPlank.Contracts`, a typed client and Blazor screens in `PenguinPlank.Web`.

### Hard constraints

- **Disabled by default.** `SocialPublishing:PublishingEnabled` and `SocialPublishing:LiveModeApproved` default to false. No code changes the Meta app mode. Enabling needs explicit Owner approval, recorded in the audit log.
- **No live call in G2 tasks.** No Meta call, test post, upload or scheduling occurs in an implementation task without a separate Owner authorization. The default composition root registers adapters that fail closed with no network access.
- **Everything behind interfaces with fakes.** Every Meta, clock, token, file and image operation is a narrow Application interface with an in-memory fake.
- **Owner-only server-side.** Every route requires the Owner role, except the single time-limited media delivery route, which is an unguessable-token route with its own rules.

### Key decisions

| # | Decision | Rationale | Alternative and when to revisit |
|---|---|---|---|
| D1 | Instagram route: Instagram API with Facebook Login (host `graph.facebook.com`), retained as PROVISIONAL by Owner decision 3 (2026-12-13) and isolated in a `MetaRoutePolicy` object. It is not finalized until Page discovery and the publishing-token requirements are resolved by Owner-authorized evidence. | G1 decision record. One Meta app, one login, serves both platforms, and the Page link was observed. | Instagram Login route (refreshable tokens, no Page link). A second `MetaRoutePolicy` implementation switches it with no Domain or Application change. Final choice after Page discovery and the token-type test (Req 6.10, 22.1). |
| D2 | MVP content type is a single photo only, held in a `PublishContentType` enum with one enabled value. | Req 24. Reels, carousels, video and Stories stay future features. | Add enum values and gates per content type, each after an Owner-approved controlled test. |
| D3 | Scheduling is application-side for both platforms in G2 and G3 (Owner decision 5, 2026-12-13). | One path, one cancel and edit behavior, the approved snapshot is the only thing sent, and Meta documents no native Instagram scheduling. Facebook native scheduling needs a second reconciliation read (scheduled posts) and was not verified in development mode. | Native Facebook scheduling is a future enhancement with its own specification. G2 has no scheduled-time parameter, no optional seam and no scheduled-posts read in `IFacebookGateway`. Costs: the post depends on the app running at the slot, mitigated by the single Late_Start_Tolerance and Held jobs. |
| D4 | Facebook media is uploaded as file bytes by the application (no public URL). Instagram media uses a time-limited public Delivery_URL. | The Page photos endpoint accepts a file attachment. Instagram has no local image upload (G1). Public exposure is limited to Instagram. | If a controlled upload shows Facebook rejects an attachment or requires a URL, Facebook can use the same Delivery_URL (Req 11 already supports it). |
| D5 | Token store: application-layer encrypted storage in a `MetaConnections` row. Ciphertext comes from ASP.NET Core Data Protection with a dedicated purpose string (`"PenguinPlank.SocialPublishing.MetaTokens.v1"`). The key ring is persisted to a protected directory outside the database and outside source control (for example `D:\PenguinPlank\keys\social-publishing`, parallel to the existing `FileStore:RootPath` convention), with a stable Data Protection application name. The key ring is protected with `ProtectKeysWithCertificate` using a DEDICATED Windows certificate for Data Protection (Owner decision 1, 2026-12-13); the HTTPS/TLS certificate is never reused. Private-key access is restricted to the application service identity and authorized recovery administrators. Previous certificates stay configured through `UnprotectKeysWithAnyCertificate` so older keys remain readable after the certificate itself is rotated. Recovery needs BOTH the encrypted key-ring files AND the certificate with its private key. Hidden behind `ITokenVault`. | The app already registers Data Protection (`ServiceCollectionExtensions.AddDataProtection()` for Identity tokens); this adds a second, dedicated key ring built through its own `DataProtectionProvider`, so rotating or revoking Meta-token keys cannot affect login tokens. A certificate travels with a PFX export to a rebuilt host and needs no domain or machine identity. Ciphertext in the database with the key held elsewhere meets Req 4.1 to 4.4. A database backup alone does not reveal tokens, and a key-ring copy alone cannot decrypt anything. | See "Key protection mechanism" below: DPAPI and DPAPI-NG were considered and rejected. Environment variables or a host secret store would fit behind `ITokenVault` unchanged, but the Owner has decided on certificate protection. |
| D6 | Page token acquisition uses the configured Page ID and an ordered strategy list. The production route never depends on `me/accounts`. | G1 open item: `me/accounts` returned empty. Req 6. | If the investigation finds a confirmed cause, the strategy order is reordered by configuration. |
| D7 | Duplicate prevention is a state machine plus a database claim with a lease that expires. An uncertain publish becomes `PublishingOutcomeUnknown`, never `Failed`. The remote ID is stored in its own committed write before anything else, and the attempt record is written before the content-creating call, so a crash after the call still leaves a durable trace of the attempt. | G1 "Duplicate-post risk on retry". Meta documents no idempotency key. This design treats "Meta published successfully but the application timed out before confirmation" as the central risk: every uncertain outcome becomes `PublishingOutcomeUnknown` and is never auto-retried as a content-creating call (Req 17.2, 17.3, 17.10). | None. This is the safe default. |
| D8 | New `ErrorCode` members are appended after the existing `OrderItemInProduction = 31` (not renumbered): see the error code table below. | The existing codes do not express these distinct business failures with distinct recovery actions. Appending is additive and preserves every existing numeric value. The ProblemDetails mapping and a pinning regression test for existing values are updated in the same task. | Reuse `Validation` with a message prefix. Rejected because callers could not branch on it in tests, and recovery differs per failure. |
| D9 | Immutability of approval snapshots and append-only audit rows is enforced twice: no update method in code, and SQL triggers that reject UPDATE and DELETE on the protected columns (the repo already uses ledger triggers). | Req 12.3, 18.3. | None. |
| D10 | Scheduling resolves an Owner-entered local date/time plus the `Scheduling_Zone` IANA id to a UTC instant using `TimeZoneInfo`, the same pattern `LocalDateConverter.ToStoredInstant` already uses (`src/PenguinPlank.Domain/Common/LocalDateConverter.cs`), which defines `BusinessTimeZoneId = "America/Los_Angeles"` and already resolves spring-forward and fall-back per `TimeZoneInfo` rules for Event and Market scheduling. | Reusing a tested converter keeps one DST policy in the codebase, and .NET 10's `TimeZoneInfo` reads OS/ICU tzdata, so Windows production and Linux CI resolve the same IANA id the same way. | A dedicated `SocialPublishing:SchedulingZone` option (default `America/Los_Angeles`) is bound separately from `BusinessTimeZoneId`, because a future multi-channel Owner could want a different scheduling zone than the storefront's business zone even though both default to the same value today. |
| D11 | Image processing uses SkiaSharp behind `IImageTransformer`, added only in the Owner-gated task 3.2 after the license, version, native-dependency and CI-compatibility check in that task passes. | Owner decision: SkiaSharp selected. MIT license, actively maintained, documented native-asset auto-inclusion for Windows, explicit Linux packages available for CI. See "Image processing package gate" below. | No image library (would force rejecting every non-ready source); a Windows-only imaging API (unsuitable because CI runs on `ubuntu-latest`); a different cross-platform library (not evaluated because SkiaSharp is the Owner's selection). |
| D12 | Publication eligibility and Instagram container preparation eligibility are two separate pure policies. Neither platform publishes before `PlannedAtUtc`. An Instagram container may be created inside its lead window, and the job then stays `Scheduled` until the planned instant. | Correction A. The earlier design claimed the job at `planned - lead window` and ran it, so a single "due" test could start Facebook early. Two policies and two scheduler queries remove that coupling. The Publisher re-checks eligibility itself immediately before the publishing call. | None. This is a safety rule. |
| D13 | `PostIntent` (Announcement, HappeningNow, Recap) is chosen by the Owner at approval time and lives in the `ApprovalSnapshot`, not on `SocialDraft`. It applies only when `SocialDraft.SourceType` is `Event`. Intent windows (Owner decision 10, 2026-12-13): Announcement is valid strictly before the event start (start exclusive); HappeningNow is valid from the event start inclusive until the event end exclusive; Recap is valid at or after the event end (inclusive) with no upper limit. A missing event end uses the next local midnight in the event's timezone as the exclusive end. The window is checked on the planned time at approval and on the actual time immediately before publication, so a correctly scheduled post may be approved days ahead. Product Restock stays availability based. | Correction B. Keeping intent in the snapshot leaves the merged planner schema and templates untouched and makes an intent change a new approval. Existing `SocialFactsComparer` and `SocialPublicFacts` already detect event detail changes, so invalidation reuses them. | Add an intent column to `SocialDraft` later if the Owner wants to set intent while editing the draft. That is a planner schema change and is not in G2. |
| D14 | Out-of-range images are never changed automatically. The Owner chooses crop (with preview), padding (with a selected background colour) or a replacement photograph, with nothing pre-selected, and confirms the final preview. A `PreparedImage` is stored only after confirmation and is bound into the snapshot by its checksum. An aspect-preserving downscale and the JPEG re-encode are normalization, not composition changes, and the confirmed preview is the FINAL publication image: its bytes and SHA-256 are verified against the snapshot before publish (Owner decision 12). | Owner decisions 6 and 12. Silent cropping or letterboxing changes the composition without the Owner seeing it. Preparation is deterministic, so the server can re-render the confirmed preview and compare checksums. | A default suggestion could be added only by a new Owner decision. |
| D15 | Retention: redacted audit history is kept indefinitely. `PreparedImage` bytes are deleted by a purge job 30 days (configurable) after terminal publication or cancellation, only when no retained dependency references the image. The `PreparedImage` row is never deleted; it gets a nullable `PurgedAtUtc`. `PublishEvidence` stores checksum, dimensions, size, MIME type (`image/jpeg` only in the MVP) and the publication identifier, with the remote container and post identifiers kept on the `PublishAttempts` rows, and has no foreign key to `PreparedImages`. | Owner decision 4. Evidence must outlive the file. A soft purged-at state with restrict-delete relationships means no cascade can remove evidence, and the reference check runs again immediately before each delete. | Hard-delete purged rows later only if an Owner decision says so; evidence would still survive. |
| D16 | Lease takeover never repeats a potentially successful publication. Each claim increments a `FencingToken`; every outcome write is conditional on the token and attempt id. A lease that expires while a publish call is outstanding or unknown turns the attempt into `PublishingOutcomeUnknown` and sends it to the Reconciler. | Correction E. A timeout-based lease cannot tell a dead worker from a slow one, and a slow worker may already have published. | A longer lease reduces takeovers but cannot remove the case. |
| D17 | One option, `SocialPublishing:LateStartToleranceMinutes` (default 30, 0 to 360), governs both late start and missed-post recovery. Stale-content checks take precedence over it. | Owner decision 2. Both rules answer "how late is too late to publish automatically". Splitting them would create two numbers that could contradict each other, and no reason to split was found. | Split only if experience shows a stuck publish retry needs a different tolerance from a missed slot. |

## Architecture

```mermaid
flowchart LR
    subgraph Web
        ED[SocialDraftEditor approval panel] --> PC[PublishingApiClient]
        CN[Meta connection page] --> PC
        HS[Publishing history] --> PC
    end
    subgraph Api["PenguinPlank.Api (OwnerOnly)"]
        PE["/api/v1/social-publishing/..."]
        MD["/media-delivery/{token} (public, token-gated)"]
        HOST[PublishSchedulerHostedService]
    end
    subgraph App["Application.Marketing.Publishing"]
        CS[ConnectionService]
        TM[TokenMonitorService]
        PD[PageDiscoveryService]
        DG[DiagnosticService]
        AS[ApprovalService]
        PUB[PublisherService]
        REC[ReconcilerService]
        MS[MediaPreparationService]
        MDS[MediaDeliveryService]
        SCH[SchedulerService]
    end
    subgraph Dom["Domain.Marketing.Publishing (pure)"]
        GP[PublishingGatePolicy]
        INV[ApprovalInvalidationPolicy]
        SM[PublishStatusMachine]
        RT[PublishRetryPolicy]
        RM[ReconciliationMatcher]
        IP[InstagramImagePolicy / FacebookImagePolicy]
        TE[TokenExpiryPolicy]
        SW[ScheduleWindowPolicy]
        QP[PublishQuotaPolicy]
        HS2[ApprovalContentHasher]
    end
    subgraph Ports["Application ports (fakes in tests)"]
        MG[IMetaConnectGateway / IMetaTokenInspector / IMetaPageGateway]
        FG[IFacebookGateway]
        IG[IInstagramGateway]
        TV[ITokenVault]
        IM[IImageTransformer]
        ST[Approval, Job, Audit, PreparedImage stores]
    end
    subgraph Infra["Infrastructure.Marketing.Publishing"]
        FC[FailClosed adapters - default]
        RA[Real Meta adapters - Owner-gated]
        EF[Ef stores + SQL triggers]
        DP[DataProtectionTokenVault]
        IMG[Image transformer adapter]
    end
    PC --> PE --> CS & AS & DG & PUB & TM
    HOST --> SCH --> PUB
    MD --> MDS
    CS & TM & PD & DG & AS & PUB & REC & MS & MDS --> Dom
    CS & PD & DG & PUB & REC --> MG & FG & IG & TV
    AS & MS --> IM & ST
    Ports -.implemented by.-> Infra
```

The hosted scheduler follows the repo's existing pattern (`IntegrationWorkerHostedService`, `ImportPreviewRetentionHostedService`): a singleton `BackgroundService` creates a scope per tick and resolves a scoped use case. This is the documented exception to coding-standards section 2, limited to the composition root. All decisions live in `SchedulerService` and Domain policies.

## Components and Interfaces

### Domain (pure, unit and property tested)

| Type | Behavior |
|---|---|
| `PublishingPlatform` (Facebook, Instagram), `PublishContentType` (SinglePhoto), `ApprovalState` (Pending, Approved, Invalidated, Withdrawn), `PublishStatus` (Scheduled, Preparing, Publishing, Published, Failed, PublishingOutcomeUnknown, Held, Cancelled), `ConnectionState` (NotConnected, Active, NeedsRenewal, NeedsAttention) | Enums stored as strings. |
| `PublishingGatePolicy.Evaluate(PublishingFlags flags, bool diagnosticRequested)` | Returns `Allowed` or a denial naming the option. Publishing is allowed only when `PublishingEnabled` is true. Contains no Meta app mode logic. |
| `PostIntent` (Announcement, HappeningNow, Recap) and `PostIntentMapper` | Pure. `Applies(SocialSourceType)` is true only for `Event`. `Suggest(EventInstants, now)` returns a suggestion shown to the Owner (`now < start`: Announcement; `start <= now < endBoundary`: HappeningNow; `now >= endBoundary`: Recap) and is never recorded as chosen. `EventInstants` is the pair (`StartUtc`, `EndBoundaryUtc`), where the end boundary is exclusive and, when the event has no end time, is the next local midnight in the event's timezone (Owner decision 10). It reads the planner's existing `SocialSourceType` and `SocialTemplate` and adds no template. |
| `ApprovalContent` (record) | Platform, caption, `PreparedImageRef` (id and SHA-256), planned time (UTC), source type and id, `PostIntent?`, acknowledged warning codes, and the confirmed `ImageRemediation` (kind, parameters, confirmed-at). |
| `ApprovalContentHasher.Hash(ApprovalContent)` | Deterministic SHA-256 over a canonical, length-prefixed encoding. Equal content gives equal hash. Any single field change gives a different hash. |
| `ApprovalSnapshot` | `ApprovalContent` + `ContentHash` + approval metadata. No mutator. Constructed only by `ApprovalSnapshot.Create`, which computes the hash. |
| `InvalidationFingerprint` (record) | The values of the draft and facts that the approval depends on: the platform's caption, ordered photo ids with checksums, planned date, channel, the `SocialPublicFacts` saved at approval (the closed allowlist, REUSED unchanged), source-exists flag. |
| `ApprovalInvalidationPolicy.Evaluate(ApprovalState state, InvalidationFingerprint approved, InvalidationFingerprint current)` | Returns `Valid` or `Invalidated(trigger)` where trigger is one of CaptionEdited, PhotosChanged, PlannedDateChanged, ChannelChanged, AvailabilityChanged, EventDetailsChanged, ProductDetailsChanged, StageChanged, SourceMissing. The fact-based triggers are derived by calling the existing `SocialFactsComparer.Compare` and mapping its `SocialWarningCode` values (EventNameChanged, EventDateChanged, EventHoursChanged including timezone, EventLocationChanged to EventDetailsChanged; ProductNameChanged and StorefrontUrlChanged to ProductDetailsChanged; StageChanged; AvailabilityChanged; SourceMissing). No comparison logic is duplicated. A state of Invalidated, Withdrawn or a published job is returned unchanged. Pure. |
| `PublishStatusMachine.Apply(PublishStatus current, PublishEvent evt)` | Returns a typed `PublishTransitionResult`: an allowed transition that carries the new status, or a rejection that names the illegal (status, event) pair. The allowed transition table is below. Any other pair returns the typed rejection. No additional shared `ErrorCode` is introduced for an illegal transition. |
| `PublishRetryPolicy.Decide(PublishingPlatform platform, IReadOnlyList<PublishAttemptRecord> attempts, AttemptOutcome last, RetryLimits limits)` (the list must hold ONE job's and ONE destination's attempts of `platform`, include the latest attempt with its outcome recorded, and `last` must equal that outcome; a mixed or empty history throws `ArgumentException`) | Returns `RetryDecision`: `RetryPreparation(backoff step)`, `RetryPublication(backoff step)`, `HoldRetriesExhausted`, `Reconcile`, `GiveUp`, `AlreadyPublished`. `RetryLimits(maxPreparationAttempts, maxPublicationAttempts)` holds two independent budgets (each at least 1). The history has three kinds of attempt: a **preparation** attempt (`PublishCallStartedAtUtc` null: container creation, image fetch, any failure before a publish call was sent; no post can exist), a **publication** attempt (`PublishCallStartedAtUtc` set), and the single automatic **repeat** that `RepeatAttemptPolicy` authorises after a confirmed `ReconciledNoMatch`. A confirmed failure (`TransientFailure`, or `RateLimited` only when the response proves the call was refused) decides: for a preparation attempt `RetryPreparation` while the count of preparation attempts is below `maxPreparationAttempts`, otherwise `HoldRetriesExhausted`; for a publication attempt `RetryPublication` only while no attempt in the history has `ReconciledNoMatch` (the repeat is unspent) and the count of publication attempts is below `maxPublicationAttempts`, otherwise `HoldRetriesExhausted`. Once `ReconciledNoMatch` exists, the policy never decides another automatic publication attempt: a later confirmed refusal or rate limit decides `HoldRetriesExhausted`, a later uncertain outcome decides `Reconcile` (and `RepeatAttemptPolicy` then returns `OwnerResolutionRequired`). Any outcome where Meta may have accepted the call (`Pending`, `TimeoutAfterSend`, `ConnectionLostAfterSend`, `OutcomeUnknown`, or an undefined value) always decides `Reconcile`. No retry is decided when any attempt in the history has an unresolved uncertain outcome or a returned remote post ID (a returned Instagram container ID is not a post and does not block); both cases decide `Reconcile`, so a later confirmed failure cannot clear an earlier uncertainty. `PlatformRejected` and `InvalidToken` decide `GiveUp`; a success decides `AlreadyPublished`. `RateLimited` counts as a confirmed refusal only when the response proves the call was refused; the gateway classifies any ambiguous response as `OutcomeUnknown`. |
| `PublishRetryPolicy.ToEvent(PublishStatus current, RetryDecision decision)` | The only mapping from a decision to a machine event, so the Application cannot pick the wrong one. From `Preparing`: `RetryPreparation` to `PreparationRetry`, `HoldRetriesExhausted` to `PreparationRetriesExhausted`, `GiveUp` to `PermanentFailure`. From `Publishing`: `RetryPublication` to `PublicationRefusedRetry`, `HoldRetriesExhausted` to `PublicationRetriesExhausted`, `GiveUp` to `PermanentFailure`, `Reconcile` to `Uncertain`. Any other combination, `AlreadyPublished` and every other status (including `PublishingOutcomeUnknown`) return null: no event applies. An undefined kind throws. `PublishStatusMachine.ImpliedHoldReason(event)` returns `RetriesExhausted` for the two exhausted events. |
| `AttemptHistoryScope.EnsureSingleScope(PublishingPlatform platform, IReadOnlyList<PublishAttemptRecord> attempts)` | Throws `ArgumentException` when an attempt is null, belongs to another platform, or the list mixes `JobId` or `Destination` values. `PublishRetryPolicy`, `RepeatAttemptPolicy` and `ReconciliationMatcher` call it first and fail closed instead of filtering. `PublishAttemptRecord` carries `JobId` (not `Guid.Empty`) and `Destination` (the Page or Instagram account id, not blank), both validated, including through `with`. `AttemptTakeoverPolicy` takes a single attempt and needs no list. |
| `ReconciliationMatcher.Match(ApprovalSnapshot, IReadOnlyList<PublishAttemptRecord> attempts, IReadOnlyList<RemotePost>, TimeSpan window)` | Uses every attempt of the list, which must belong to one job and one destination of the snapshot's platform (a mixed list throws `ArgumentException`). Returns `Matched(remoteId, url)`, `NoMatch` or `Ambiguous`. `NoMatch` means the read proves no post of the job exists; everything else that is not a single match is `Ambiguous`. A stored remote post ID of any attempt decides first: exactly one distinct stored ID that is in the list is `Matched`; a stored ID that is missing from the list, or more than one distinct stored ID, is `Ambiguous` (the platform said it created a post, so its absence from a read is not proof). Without a stored ID, posts are compared by caption hash inside the union of the windows around each attempt's publish call start (attempt start when none): a readable caption that differs, or a post outside every window, is ignored; a post inside a window whose caption is null or blank cannot be compared and makes the result `Ambiguous`; two candidates are `Ambiguous`; exactly one candidate and no unreadable post is `Matched`. No attempt of the platform is `Ambiguous`. |
| `RepeatAttemptPolicy.Decide(PublishingPlatform, IReadOnlyList<PublishAttemptRecord> attempts)` | Gates `ReconcileNoMatch` (Requirement 17.6). The list must belong to one job and one destination of the platform (a mixed list throws `ArgumentException`). Returns `RepeatAllowed` only when no attempt has outcome `ReconciledNoMatch`; otherwise `OwnerResolutionRequired`, and the job stays `PublishingOutcomeUnknown` with the existing `ReconciliationRequired` result (no new error code). After an allowed repeat the caller records `ReconciledNoMatch` on the reconciled attempt. The repeat is the only automatic publication attempt after a no-match: `PublishRetryPolicy` never restores it through a later refusal. |
| `InstagramImagePolicy.Check(ImageFacts facts, InstagramImageLimits limits)` | Checks format (standard JPEG, not MPO or JPS), size at most 8 MB, width 320 to 1440 and aspect ratio 4:5 to 1.91:1. Returns the list of violated limits. The numbers are values of `InstagramImageLimits`, bound from options with the G1 defaults. |
| `ImageRemediationPolicy` | `OfferChoices(ImageFacts, limits)` returns exactly Crop, Pad and Replace for an out-of-range image, none flagged as selected, and returns no choice for an in-range image. `PlanCrop(ImageFacts, CropBox, limits)` and `PlanPad(ImageFacts, BackgroundColor, limits)` validate Owner-supplied parameters and return a `TransformPlan` whose output satisfies `Check`, or a rejection naming the violated limit. There is no method that picks parameters for the Owner. An aspect-preserving downscale to the allowed width is part of every plan and does not change composition. |
| `FacebookImagePolicy.Check(ImageFacts, FacebookImageLimits)` | Applies the configured limits. Each limit is nullable; a null limit is "unverified" and the result carries `Unverified` notes. |
| `TokenExpiryPolicy.Evaluate(DateTimeOffset? expiresAtUtc, bool lastValidityKnownInvalid, DateTimeOffset now, TimeSpan warningWindow, TimeSpan renewalWindow)` | Returns a `TokenExpiryStatus` that carries a `TokenExpiryState` (`Active`, `ActiveWarning`, `RenewalWindow`, `Expired`, `InvalidatedByMeta`, `ExpiryUnknown`), the implied `ConnectionState` (`Active` or `NeedsRenewal`), the expiry and the whole days left. **Two separate windows (Owner approved).** The warning window decides when the Owner is warned; the renewal window decides when the connection stops being publishable. **Ordering:** both windows must be non-negative (`ArgumentOutOfRangeException`) and `renewalWindow` must not exceed `warningWindow` (`ArgumentException`). **Defaults:** the warning window is the existing option `TokenWarningDays` (default 7, range 1 to 30). The options type has no renewal-window setting yet; the proposed default is 1 day, equal to the smallest Meta token warning threshold of the G3 specification (decision D5, warnings at 30, 7 and 1 day), and it stays a proposal until the options task sets it. **Effect on publishing eligibility:** remaining time within the warning window (but longer than the renewal window) keeps the connection `Active` and publishable, with a visible warning that names the expiry date. Remaining time within the renewal window, an expiry that has been reached (the expiry instant itself is expired), or a token Meta reported invalid sets `NeedsRenewal`: the connection is not publishable and every unpublished job for that platform is Held with `HoldReason.ConnectionNeedsRenewal`. An unknown expiry is `Active` unless Meta reported the token invalid. G1 documents about 60 days for a long-lived user token, and no stated expiry for a Page token derived from one. Meta data-access expiry is a separate input that is not used for this decision. |
| `PublicationEligibilityPolicy.Evaluate(DateTimeOffset plannedUtc, DateTimeOffset now)` | Returns `Eligible` only when `now >= plannedUtc` (the planned instant is inclusive; one second before is not eligible), for both platforms. Pure. It knows nothing about containers or leads. |
| `ContainerPreparationPolicy.Evaluate(PublishingPlatform platform, DateTimeOffset plannedUtc, DateTimeOffset now, TimeSpan leadWindow)` | Instagram only: `Eligible` when `plannedUtc - leadWindow <= now < plannedUtc` (window start inclusive, the planned instant exclusive) and `plannedUtc - now` is at most 24 hours; always `NotApplicable` for Facebook. A result of `Eligible` never implies publication eligibility. Pure. |
| `ScheduleWindowPolicy.IsLate(now, plannedUtc, tolerance)` | True when `now - plannedUtc` is strictly greater than the single `LateStartToleranceMinutes` value (a delay exactly equal to the tolerance is not late; one second beyond it is). It is the only lateness rule; there is no second grace value. |
| `PublishQuotaPolicy.Evaluate(int quotaUsage, int quotaTotal, DateTimeOffset resetsAtUtc)` | Returns `Available(remaining)` or `Exhausted(resetsAtUtc)`. No constant 50 or 100. |
| `DeliveryUrlPolicy` | `ExpiresAt(issuedAt, window)`, `IsServable(link, now)`. |
| `PublishingRedactor` | Extends the behavior of `SyncErrorRedactor`: removes `access_token`, `input_token`, `fb_exchange_token`, `client_secret` and `code` query values, bearer values, strings starting `EAA` or `IG` followed by 20 or more characters, and any long opaque string; strips URLs down to scheme and host. Pure. |
| `ApprovalReadiness.Check(...)` | Pure pre-approval check: one chosen photo, caption non-empty and within platform caption length, planned time at least the lead time ahead, every current warning acknowledged, the final prepared image confirmed by the Owner, a `PostIntent` chosen when the source is an event, and a planned time inside the Intent window (an Announcement planned at or after event start, a HappeningNow post planned before event start or at or after the end boundary, or a Recap planned before the end boundary, is a violation; boundaries as in the intent table below). A correctly scheduled post may be approved any time ahead. Returns a list of violations. |
| `StaleContentPolicy.Evaluate(ApprovalSnapshot, EventInstants?, DateTimeOffset now, TimeSpan availabilityStalenessWindow, StaleCheckPoint checkPoint)` | Returns `Fresh` or `Stale(rule)`. `StaleCheckPoint` is `ContainerCreation` or `PublishCall`. Expiry rules apply at both check points: `AnnouncementEventStarted` when intent is Announcement and `now >= StartUtc`; `HappeningNowEventEnded` when intent is HappeningNow and `now >= EndBoundaryUtc`; `AvailabilityAged` when the availability snapshot is older than the window. Not-yet-valid rules apply only at `PublishCall`: `HappeningNowNotStarted` when intent is HappeningNow and `now < StartUtc`; `RecapEventNotEnded` when intent is Recap and `now < EndBoundaryUtc`. A Recap after its end boundary and a snapshot with no intent are never stale because of event times. All boundary comparisons are as written (start inclusive, end boundary exclusive for HappeningNow; Recap inclusive at the end boundary). Pure. |
| `SchedulingZoneResolver` | Resolves an Owner-entered local date and time plus the zone id to UTC, rejecting a spring-forward gap and requiring an explicit first or second occurrence for a fall-back overlap, using the `TimeZoneInfo` approach of `LocalDateConverter.ToStoredInstant`. |
| `AttemptTakeoverPolicy.Decide(PublishAttemptRecord attempt, DateTimeOffset leaseExpiresUtc, DateTimeOffset now)` | Returns `LeaseHeld`, `ReRunSafe` (no publish call was started; at most a container creation was outstanding) or `OutcomeUnknown` (a Facebook photo post or an Instagram container publish was started and has no recorded outcome). Never returns a result that permits a second publish call for an `OutcomeUnknown` attempt. Pure. |
| `FencingPolicy.Accept(long currentFencingToken, Guid currentAttemptId, long presentedToken, Guid presentedAttemptId)` | An outcome write is accepted only if the presented fencing token and attempt id exactly equal the job's current values AND all four values are initialised (fencing token greater than 0, attempt id not `Guid.Empty`, on both sides). Matching uninitialised values never authorise an outcome write. Used by the store's conditional update and by the unit tests. |
| `PreparedImagePurgePolicy.Evaluate(PreparedImageFacts image, IReadOnlyList<ImageReference> references, DateTimeOffset now, TimeSpan retention)` | Returns `Purgeable` or `Retained(reason)`. Purgeable only when the image is not already purged, every referencing job is terminal (Published or Cancelled; a Failed job is non-terminal until the Owner cancels or resolves it), the latest terminal time plus retention is at or before `now`, and no reference is a Pending approval, an Approved approval with no associated job, an active job, a retry, a `PublishingOutcomeUnknown` job, an unexpired delivery link or another retained dependency. The lifecycle invariant it enforces: an image is retained while any of (a) a referencing approval is Pending, (b) a referencing approval is Approved and has no associated job, (c) a job is non-terminal (Failed and `PublishingOutcomeUnknown` count as non-terminal), (d) a retry is active, (e) a delivery link is unexpired, (f) a terminal job is still within retention. Invalidated and Withdrawn approvals do not block; an Approved approval WITH a job is governed by its job. An approval reference is built with `ImageReference.ForApproval(ApprovalState state, bool hasAssociatedJob)`, and the fail-closed case reports `PurgeRetentionReason.ApprovedWithoutJob` (value 9). `ApprovalService.ApproveAsync` creates the approval, the `PublishEvidence` row and the held-or-scheduled job in ONE transaction, so an Approved approval always has a job; the policy still fails closed if that invariant is ever violated. G2-B and G2-D must prove the invariant with a database constraint or a transaction test against real SQL Server (Requirement 28.12). Pure. |
| `PublishEvidence(approvalId, platform, remotePublicationId, imageSha256, imageWidth, imageHeight, imageSizeBytes, mimeType, approvedContentHash, publishedAtUtc)` (record) | As implemented in `PublishEvidence.cs`: approval id, platform, remote publication id, image SHA-256 (lower-case hex), width, height, size in bytes, image MIME type, approved content hash (lower-case hex), published-at (UTC). The MIME type is recorded, and in the MVP the only accepted value is `image/jpeg` (compared case-insensitively, stored in lower case); any other value is rejected with `ArgumentException`, so it cannot be recorded. The remote container id and the post URL are NOT duplicated in the evidence: the container id and the remote post id are retained on the `PublishAttempts` rows (`RemoteContainerId`, `RemotePostId`). The post URL is stored as the platform returned it in the nullable `PublishJobs.RemotePostUrl`, never assumed reconstructible from `RemotePostId` and the platform, and kept independently of prepared-image retention (Owner decision D1, 2026-12-14). No reference to the prepared-image record. |

#### Publish status transition table

| From | Event | To |
|---|---|---|
| Held | Resume (Owner confirmed, connection Active, planned time not passed) | Scheduled |
| Held | Cancel (Owner cancels a held job, for example after RetriesExhausted or a missed planned time; makes the job terminal so retention can start) | Cancelled |
| Scheduled | ClaimForPreparation (Instagram only, inside the container preparation window, before the planned instant) | Preparing |
| Scheduled | ClaimForPublish (planned instant reached, within the late-start tolerance) | Preparing |
| Scheduled | Hold (connection NeedsRenewal, quota, disabled flag, MissedPost, StaleContent, ImageChecksumMismatch) | Held |
| Scheduled | Cancel | Cancelled |
| Preparing | ContainerReady (Instagram container id committed; the claim is released) | Scheduled |
| Preparing | PublishStarted (planned instant reached; the publishing call is about to be sent) | Publishing |
| Preparing | LeaseExpiredReRunSafe (no publish call was started) | Scheduled |
| Publishing | LeaseExpiredOutcomeUnknown (a publish call was started and has no recorded outcome) | PublishingOutcomeUnknown |
| Preparing | PermanentFailure | Failed |
| Preparing | Hold | Held |
| Preparing | Invalidated | Held |
| Publishing | RemoteIdConfirmed | Published |
| Publishing | PermanentFailure | Failed |
| Publishing | Uncertain (timeout or error after possible acceptance; every ambiguous response) | PublishingOutcomeUnknown |
| Preparing | PreparationRetry (a pre-send attempt failed with a confirmed failure and `PublishRetryPolicy` decided `RetryPreparation`) | Scheduled |
| Preparing | PreparationRetriesExhausted (`HoldRetriesExhausted` for a pre-send failure; hold reason `RetriesExhausted`) | Held |
| Publishing | PublicationRefusedRetry (a sent call was confirmed refused and `PublishRetryPolicy` decided `RetryPublication`; never from `PublishingOutcomeUnknown`) | Scheduled |
| Publishing | PublicationRetriesExhausted (`HoldRetriesExhausted` for a confirmed refusal: publication budget spent, or the repeat is already spent; hold reason `RetriesExhausted`) | Held |
| PublishingOutcomeUnknown | ReconcileMatched | Published |
| PublishingOutcomeUnknown | ReconcileNoMatch (read succeeded and `RepeatAttemptPolicy` returned `RepeatAllowed`, so at most once per job and destination) | Scheduled (the one repeat attempt) |
| PublishingOutcomeUnknown | OwnerResolvedPublished | Published |
| PublishingOutcomeUnknown | OwnerResolvedNotPublished | Cancelled |
| Failed | OwnerRetry (new attempt; the Application allows it only when the job and destination history is clean, see "Application-layer obligations carried from G2-A3") | Scheduled |
| Failed | Cancel | Cancelled |
| Published, Cancelled | any | rejected |

An illegal (status, event) pair returns a typed `PublishTransitionResult` rejection that names the pair; no additional shared `ErrorCode` is introduced for it. The status machine has no clock. `PublishStarted` is applied only after `PublicationEligibilityPolicy` returns `Eligible`, and `ClaimForPreparation` only after `ContainerPreparationPolicy` returns `Eligible`; the Publisher and Scheduler make those checks with `TimeProvider`, and the Publisher repeats the publication check itself immediately before the call. Hold reasons `MissedPost`, `StaleContent` and `ImageChecksumMismatch` are values of `HoldReason`, not new statuses. `HoldReason` is the single publishing hold-reason enum, created in task 1.20 at `src/PenguinPlank.Domain/Marketing/Publishing/HoldReason.cs` (members `PublishingDisabled`, `ConnectionNeedsRenewal`, `QuotaExhausted`, `QuotaReadFailed`, `MissedPost`, `StaleContent`, `ImageChecksumMismatch`, `ApprovalInvalidated`, `OwnerDisconnected` and `RetriesExhausted`, with pinned numeric values); no other task defines it. `RetriesExhausted` cites Requirements 17.10 and 17.22 to 17.28. It is reached only through `PreparationRetriesExhausted` (from Preparing) or `PublicationRetriesExhausted` (from Publishing); `PublishStatusMachine.ImpliedHoldReason` returns it for both events, and the generic `Hold` event is not used for it. A Held job never resumes automatically: the Owner decides, and the machine's only exit from Held is the Owner's `Resume`. The numeric values of `PublishEvent` are pinned and the four new events (`PreparationRetry` 18, `PublicationRefusedRetry` 19, `PreparationRetriesExhausted` 20, `PublicationRetriesExhausted` 21) are appended after `OwnerRetry` 17. Lease expiry is never a substitute for an ordinary known failure, and no retry event applies to `PublishingOutcomeUnknown`: the only exits from it are `ReconcileMatched`, `ReconcileNoMatch` (gated by `RepeatAttemptPolicy`) and the two Owner resolutions. The Web client displays `MissedPost` as "Needs Owner decision: missed".

`Invalidated` is an `ApprovalState`, not a `PublishStatus`. An invalidated approval holds its job, and the job cannot leave Held until a new approval replaces it, at which point the old job is Cancelled.

### Application (use cases and ports)

Every use case takes an `ActorContext` and returns `Result` or `Result<T>`. Every I/O method takes a `CancellationToken`.

| Item | Detail |
|---|---|
| `SocialPublishingOptions` | `PublishingEnabled` (false), `LiveModeApproved` (false), `DiagnosticEnabled` (false), `FacebookPageId`, `GraphApiVersion` (default `v27.0`, matches G1), `RoutePolicy` (FacebookLogin), `TokenWarningDays` (7, range 1 to 30; the warning window; no renewal-window option exists yet, the proposed default is 1 day and it must not exceed the warning window), `MinimumLeadMinutes` (15, 10 to 1440), `ContainerLeadMinutes` (15, 5 to 360), `LateStartToleranceMinutes` (30, 0 to 360; the single value for late start AND missed-post recovery), `SchedulingZone` (`America/Los_Angeles`, validated IANA id), `DeliveryWindowMinutes` (120, 10 to 1440), `MaxAttempts` (3, 1 to 10), `Backoff` (reuses `RetryBackoffOptions`), `InstagramLimits` (G1 defaults), `FacebookLimits` (nullable, unverified), `LeaseMinutes` (10, 2 to 60; the claim lease), `SchedulerPollSeconds` (30, 5 to 300), `PreparedImageRetentionDays` (30, 1 to 3650), `PreparedImagePurgeIntervalHours` (24, 1 to 168), and the nested `DataProtection` section: `CertificateThumbprint`, `CertificateStoreLocation` (`LocalMachine`), `CertificateStoreName` (`My`), `PreviousCertificateThumbprints` (list), `CertificateExpiryWarningDays` (a list, default `[60, 30, 7]`, each value 1 to 365 and distinct; one warning per threshold), `KeyRingPath`, `ApplicationName`. The top-level `UnresolvedFailureAttentionDays` (7, 1 to 90) is the age after which an uncancelled, unresolved Failed job is surfaced for Owner attention. The availability staleness window is not a new option: it is the planner's existing `SocialPlanner:StockFreshnessHours`. `Validate()` returns `Result`; the composition root fails startup on failure. Secrets are not options: the app ID and app secret come from `ISecretSource` (see below). |
| `ISecretSource` | `GetAppSecretAsync(ct)`, `GetAppIdAsync(ct)`. The implementation reads host-protected configuration. Never an options property that is bound from `appsettings` committed to Git. |
| `MetaRoutePolicy` | Host, permission names (MVP set), token type, renewal approach. `FacebookLoginRoutePolicy` is provisional; `InstagramLoginRoutePolicy` is a candidate. |
| `IMetaConnectGateway` | `BuildAuthorizationUrl(state, redirectUri, scopes)`, `ExchangeCodeAsync(code, redirectUri, ct)`, `ExchangeForLongLivedAsync(shortLived, ct)`, `RefreshAsync(token, ct)` (Instagram Login route only). Returns `Result<TokenGrant>` where `TokenGrant` has the token value (never logged), type, expiry, granted scopes. |
| `IMetaTokenInspector` | `InspectAsync(token, ct)` returns `TokenFacts`: type, validity, expiry, data-access expiry, scopes, granular scope target counts. `GetGrantedPermissionsAsync(token, ct)`. |
| `IMetaPageGateway` | `LookupPageAsync(pageId, token, ct)`, `ListAccountsAsync(token, ct)`, `ListBusinessPagesAsync(businessId, token, ct)` (owned and client), `GetPageTokenAsync(pageId, token, ct)`, `GetPageTasksAsync(pageId, pageToken, ct)`, `GetLinkedInstagramAccountAsync(pageId, token, ct)`. Returns facts only, never raw responses. |
| `IFacebookGateway` | `PublishPhotoAsync(pageId, pageToken, FacebookPhotoRequest(bytes, caption), ct)` returns `PublishReceipt` (remote post id, url) or a typed `PlatformFailure`. `ListRecentPostsAsync` for reconciliation. There is no scheduled-time parameter and no scheduled-posts read: native Facebook scheduling is a future enhancement with its own spec. |
| `IInstagramGateway` | `GetPublishingLimitAsync`, `CreateContainerAsync(igUserId, token, imageUrl, caption, ct)`, `GetContainerStatusAsync`, `PublishContainerAsync`, `ListRecentMediaAsync`. |
| `PlatformFailure` | `Kind` (Transient, RateLimited, InvalidToken, PermissionMissing, ContentRejected, AuthorizationRequired, Uncertain), `Message` (already redacted), `RetryAfter`. A gateway returns `Uncertain` for a timeout or any failure after the request was sent. |
| `ITokenVault` | `ProtectAsync(SecretToken, ct)` returns `VaultResult<ProtectedToken>` (opaque ciphertext that `IMetaConnectionStore` persists), `UnprotectAsync(ProtectedToken, ct)` returns `VaultResult<SecretToken>`, `InitialiseAsync(ct)` (explicit first-time setup, Owner decision D7: refused with `AlreadyInitialised` when an installation exists, including one whose keys are missing or unreadable; an initialisation marker alone never permits replacing a missing key ring) and `CheckHealthAsync(ct)` (probes without returning plaintext, reports the certificate expiry date and a `VaultStatus`: `NotInitialised`, `Healthy`, `KeysMissing`, `KeysUnreadable`, `CertificateMissing`, `PrivateKeyMissing`, `CertificateMismatch`, `CiphertextUnreadable`, `AlreadyInitialised`, `KeyRingLocationInvalid`). `SecretToken.ToString()` is `[redacted]`, its debugger display is `[redacted]` and JSON serialization throws. Every failure is a typed status, never plaintext and never an unhandled exception. The key ring directory is configurable and lies outside the FileStore root, source control, deployment directories and media backups (D8). It is backed by a dedicated certificate-protected Data Protection provider. |
| `IImageTransformer` | `ReadFacts(bytes)`, `Transform(bytes, TransformPlan)` returns JPEG bytes. Pure byte in, byte out. `TransformPlan` always comes from an Owner choice (crop box or pad colour) plus the aspect-preserving downscale. The adapter library is chosen in its task (see Testing Strategy), after a licence and dependency check, because the repo has no image library today. |
| `IPublishingApprovalStore`, `IPublishJobStore`, `IPreparedImageStore`, `IPreparedImagePurgeStore`, `IPublishEvidenceStore`, `IDeliveryLinkStore`, `IPublishAuditLog`, `IMetaConnectionStore` | Persistence ports in `Application/Marketing/Publishing` (EF-backed in G2-B3, in-memory fakes in tests; `docs/social-publishing-persistence.md` section 12 lists every operation). `IPublishingApprovalStore.ApproveAsync(NewApproval)` creates the approval as Pending, then the job and the evidence row, then moves the approval to Approved, all in one atomic operation (Owner decision D3); there is no operation that deletes or reassigns a job. `IPublishJobStore.TryClaimAsync(ClaimRequest, ct)` applies the claim event through `PublishStatusMachine`, increments the fencing token and starts the attempt in one conditional operation, and returns a `ClaimResult` with a `PublishClaim` (job id, attempt id, NEW fencing token) or a typed not-claimed reason (lease held, not due, illegal transition, not found). `TryClaimForReconciliationAsync` takes a fresh token on a job in `PublishingOutcomeUnknown` without a new attempt. `TryTakeOverExpiredLeaseAsync(TakeoverRequest, ct)` carries the observed fencing token, attempt id and row version and re-derives the decision from the stored attempt, so a stale read cannot win; it settles the abandoned attempt, applies the lease-expiry event, increments the token and returns the attempt as read. Claimed writes take the `PublishClaim` and return `LeaseLost` for a stale or uninitialised token or attempt id (`FencingPolicy`): `RecordPublishCallStartedAsync` (call start and `PublishStarted` in one operation), `RecordRemoteIdsAsync` (write-once container id, post id and post URL), `RecordOutcomeAsync` (attempt outcome, status event, lease release and optional remote ids in one operation; the outcome and event must belong together under `OutcomeEventPairing`, which `OutcomeWrite` enforces at construction and the store re-checks against the stored attempt's publish-call-started flag and remote post id, returning `Invalid` without changing state, so an uncertain outcome can only be written with `Uncertain` and can never be written with a retry, give-up or hold event) and `RecordReconciledNoMatchAsync` (attempt `ReconciledNoMatch` and `ReconcileNoMatch` in one operation, `RepeatBudgetSpent` when the repeat is spent). `ApplyOwnerEventAsync` applies the unclaimed Owner events and increments the fencing token, so a worker holding an older claim gets `LeaseLost`. `ApproveAsync` records the evidence image facts (width, height, size, MIME type) from the stored prepared image and refuses a request whose seed differs with `EvidenceMismatch`. The attempt history read is scoped to one job and one destination. `IPreparedImagePurgeStore` lists purge candidates, and `TryPurgeAsync` re-reads references inside the purge transaction, deletes the bytes and sets `PurgedAtUtc` once. The store holds the lock that serialises new references while the delete callback runs, so an approval that starts meanwhile waits and then finds the image purged; an exception from the callback rolls back and propagates (an expected failure is a failed `Result`, which gives `DeleteFailed`). No `IQueryable` leaves a store. |
| `IPublishingSchedulerClock` | None. Time is `TimeProvider`. |
| `ConnectionService` | `StartConnectAsync` (creates the single-use state value, returns the Meta authorization URL), `CompleteConnectAsync` (validates state, exchanges, verifies scopes, saves token, audit), `GetStatusAsync`, `DisconnectAsync`, `RecordOwnerConfirmationAsync` (account type, Page Publishing Authorization, two-factor). |
| `TokenMonitorService` | `EvaluateAsync` runs `TokenExpiryPolicy` with the warning and renewal windows, updates `ConnectionState`, shows the warning while the connection stays Active inside the warning window, and holds jobs with `HoldReason.ConnectionNeedsRenewal` when NeedsRenewal. `RefreshIfDueAsync` (Instagram Login route only), and the Data Protection certificate expiry warnings from `ITokenVault.CheckHealthAsync` at each `CertificateExpiryWarningDays` threshold (60, 30 and 7 days by default; the warning shown is the nearest threshold already crossed). Called by the scheduler tick and when the connection screen loads. |
| `PageDiscoveryService` | Runs the five ordered strategies (each an `IPageDiscoveryStrategy`) against the gateway, verifies Page tasks, returns a `PageDiscoveryReport` of five item statuses (Done, RuledOut, NotRun with reason). Each strategy that needs a live call is skipped with NotRun unless the caller passes an Owner authorization reference. |
| `DiagnosticService` | Gated by `DiagnosticEnabled` and an Owner authorization reference. Builds `DiagnosticSummary` through an allowlist projector (`DiagnosticSummaryBuilder`, pure). Never accepts a token as input. |
| `MediaPreparationService` | `PreviewAsync(draftId, photoId, remediation)` reads the chosen planner photo through `ISocialPhotoStore` and `ISocialLibraryPhotoReader`, applies `ImageRemediationPolicy` and `IImageTransformer`, and returns preview bytes and their SHA-256 without storing anything. `ConfirmAsync(..., confirmedSha256)` re-renders deterministically, compares the checksum with the one the Owner saw, and only then stores the result in `IPreparedImageStore` under a random key. It never chooses crop or padding parameters itself. |
| `PreparedImagePurgeService` | `PurgeDueAsync(ct)`: lists candidates, runs `PreparedImagePurgePolicy` against references re-read inside the transaction, deletes the bytes through `IPreparedImageStore`, then sets `PurgedAtUtc`. A byte-delete failure leaves the record unpurged. Called by `PreparedImagePurgeHostedService` every `PreparedImagePurgeIntervalHours`. Purging is not gated by `PublishingEnabled` because it only deletes local files and makes no Meta call. |
| `MediaDeliveryService` | `IssueAsync(approvalId, ct)` creates a `DeliveryLink` for one prepared image. `ServeAsync(token, ct)` returns the bytes or NotFound. `RevokeForJobAsync`. Stores the SHA-256 of the token, never the token itself. |
| `ApprovalService` | `PreviewReadinessAsync`, `ApproveAsync` (idempotent, optimistic concurrency; requires the Owner's confirmed `PostIntent` for an event source and the confirmed image checksum; creates the snapshot, the `PublishEvidence` row and the held-or-scheduled job in one transaction through `IPublishingApprovalStore.ApproveAsync`, in the order Pending approval, job and evidence, Approved), `WithdrawAsync`, `EvaluateInvalidationAsync` (called on every draft mutation and by the scheduler), `GetAsync`, `ListAsync`. |
| `SchedulerService` | `TickAsync(ct)` runs two separate queries. Query 1, publication due: Scheduled jobs where `PublicationEligibilityPolicy` is Eligible (both platforms); each is claimed with `ClaimForPublish`. Query 2, container preparation due: Instagram jobs with no container yet where `ContainerPreparationPolicy` is Eligible; each is claimed with `ClaimForPreparation`. Query 2 never selects a Facebook job and never starts a publication. Jobs past the Late_Start_Tolerance are Held with `MissedPost`. Expired leases go through `AttemptTakeoverPolicy`. |
| `PublisherService` | `RunAsync(jobId, claim, ct)`: gate check, load snapshot, publication eligibility (publishing calls) or container eligibility (container creation), re-evaluate invalidation and `StaleContentPolicy` (check point `ContainerCreation` before a container, `PublishCall` before a publishing call), verify that the stored prepared-image bytes hash to the snapshot's SHA-256 (a mismatch Holds the job with `HoldReason = ImageChecksumMismatch` and makes no call), verify connection, read quota (Instagram), execute the attempt, persist the remote ID in its own committed write, map outcome through `PublishStatusMachine`. Every write carries the `Claim`; a `LeaseLost` result stops the worker. `RetryAsync` and `ResolveManuallyAsync` for the Owner. |
| `ReconcilerService` | `ReconcileAsync(jobId, ct)`: reads remote state through the gateway, applies `ReconciliationMatcher`, applies the machine event. |
| `PublishingAuditService` | Appends entries after running details through `PublishingRedactor`. |
| `PlannerStatusBridge` | Applies a Published outcome to the draft's channel status and post URL through the existing `SocialStatusPolicy` and `ISocialDraftStore`, touching only that channel. |

### API (all `OwnerOnly`, under `/api/v1/social-publishing`)

| Route | Notes |
|---|---|
| `GET /connection` | Connection state per platform, expiry date and warning, scopes (names only), Owner confirmations, visibility status, flag states. No token. |
| `POST /connection/connect` | Returns the Meta authorization URL. Creates a single-use state value bound to the Owner session. |
| `GET /connection/callback` | The Meta redirect target. Owner cookie required. Validates state, completes the exchange, redirects to the connection page. Never echoes the code. |
| `POST /connection/disconnect` | Idempotency-Key required. |
| `PUT /connection/confirmations` | Owner-entered Instagram account type, Page Publishing Authorization and two-factor confirmations. |
| `POST /diagnostic/run` | Body has only the Owner authorization reference. Disabled by default. |
| `POST /page-discovery/run` | Body has only the Owner authorization reference. Disabled by default. |
| `GET /drafts/{draftId}/approval-review?platform=` | Readiness check, the image remediation choices (none selected) and the intent suggestion. No state change. |
| `POST /drafts/{draftId}/image-preview` | Body: photo id and the Owner's remediation choice and parameters (crop box, or background colour). Returns preview JPEG bytes and their SHA-256 with `Cache-Control: no-store`. Stores nothing. Rate limited like the planner's costly routes. |
| `POST /drafts/{draftId}/approvals` | Approve one Destination. Body carries photo id, platform, planned local time and zone choice, `PostIntent` where it applies, the remediation choice and parameters, and the confirmed preview SHA-256. Idempotency-Key and `If-Match` of the draft. |
| `GET /approvals`, `GET /approvals/{id}` | List and detail with history. |
| `POST /approvals/{id}/withdraw` | Idempotency-Key. |
| `POST /jobs/{id}/cancel`, `/resume`, `/retry`, `/resolve-manually` | Idempotency-Key. `resolve-manually` needs an https post URL. |
| `GET /audit?approvalId=` | History in time order. |
| `GET /media-delivery/{token}` | **Public, no cookie.** Served by `MediaDeliveryService`. Rate limited. 404 for unknown, expired or revoked tokens without distinguishing them. Disabled (404) while `PublishingEnabled` is false. |

Draft mutation routes in the existing planner call `ApprovalService.EvaluateInvalidationAsync` after a successful save so invalidation happens at once and not only at publish time.

### Web

| Item | Detail |
|---|---|
| Connection page | `/marketing/publishing/connection` inside `OwnerOnly`. Shows flags (read only, from the server), state per platform, expiry warning, the Data Protection certificate expiry warning (60, 30 and 7 days), Owner confirmations, visibility status, the count and age of unresolved Failed jobs older than `UnresolvedFailureAttentionDays`, a Connect button and a Disconnect button. Never shows a token. |
| Approval panel | Added to `SocialDraftEditor` per channel: photo choice, planned time, review, warning acknowledgement, Approve. Shows approval and job status, history and the manual export path at all times. |
| Publishing history | `/marketing/publishing/history` list of approvals with status per Platform. |
| Typed client | `IPublishingApiClient` / `PublishingApiClient` over `ApiRequestSender`, faked in bUnit tests. |
| Layout | Bootstrap markup like other forms, no sideways scroll at 390 px. |

### Configuration

```json
"SocialPublishing": {
  "PublishingEnabled": false,
  "LiveModeApproved": false,
  "DiagnosticEnabled": false,
  "FacebookPageId": "",
  "GraphApiVersion": "v27.0",
  "RoutePolicy": "FacebookLogin",
  "TokenWarningDays": 7,
  "MinimumLeadMinutes": 15,
  "ContainerLeadMinutes": 15,
  "LateStartToleranceMinutes": 30,
  "SchedulingZone": "America/Los_Angeles",
  "DeliveryWindowMinutes": 120,
  "MaxAttempts": 3,
  "LeaseMinutes": 10,
  "SchedulerPollSeconds": 30,
  "PreparedImageRetentionDays": 30,
  "PreparedImagePurgeIntervalHours": 24,
  "UnresolvedFailureAttentionDays": 7,
  "DataProtection": {
    "CertificateThumbprint": "",
    "CertificateStoreLocation": "LocalMachine",
    "CertificateStoreName": "My",
    "PreviousCertificateThumbprints": [],
    "CertificateExpiryWarningDays": [60, 30, 7],
    "KeyRingPath": "",
    "ApplicationName": "PenguinPlank.SocialPublishing"
  }
}
```

`LateStartToleranceMinutes` is the one value for late start and missed-post recovery; there is no separate missed-post option. `CertificateThumbprint` names the dedicated Data Protection certificate, never the HTTPS/TLS certificate. Both flags stay false. The staleness window is read from the planner's existing `SocialPlanner:StockFreshnessHours`. An empty thumbprint or key-ring path leaves the Token_Vault failing closed, which is the correct default while publishing is disabled. Startup validation requires both when `PublishingEnabled` is true.

Secrets are not in this section. The app ID and app secret come from host-protected configuration through `ISecretSource`. The Data Protection key ring location is configured in the composition root and points outside the repository and outside the database.

## Data Models

Migration `AddSocialPublishing` (additive only, not applied to the dev database by the task; back up first with the existing runbook). All tables follow the repo's restrict-delete and audit-interceptor conventions.

| Table | Columns and constraints |
|---|---|
| `MetaConnections` | `Id`, `Route` (nvarchar 24), `State` per platform (`FacebookState`, `InstagramState`), `GrantedScopes` (nvarchar max, names only), `TokenType`, `IssuedAtUtc`, `ExpiresAtUtc` null, `DataAccessExpiresAtUtc` null, `TokenLastFour` (nchar 4 null), `UserTokenCiphertext` (varbinary max null), `PageTokenCiphertext` (varbinary max null), `PageId` (nvarchar 64, not the secret), `InstagramAccountId` (nvarchar 64), `InstagramAccountType` (Business, Creator, Unknown), `InstagramAccountTypeConfirmedAtUtc` null, `PagePublishingAuthorizationConfirmedAtUtc` null, `PageTwoFactorConfirmedAtUtc` null, `TokenInvalidatedAtUtc` null (Meta reported the token invalid), `VisibilityStatus` (Unknown, RoleUsersOnly, Public), `ConnectStateHash` null, `ConnectStateExpiresAtUtc` null, `RowVersion`. `IsCurrent` (bit); one current row through a unique filtered index where `IsCurrent` = 1. Only the two ciphertext columns hold encrypted data. |
| `PublishApprovals` | `Id`, `DraftId` (FK restrict), `Platform`, `State`, immutable content columns (`Caption`, `PreparedImageId` (FK restrict to `PreparedImages`), `PreparedImageSha256`, `PlannedAtUtc`, `PlannedLocalDateTime`, `SchedulingZoneId`, `FallbackOccurrence` null, `PostIntent` null, `ImageRemediationKind`, `ImageRemediationParameters` (nvarchar 200, the plain text the Domain type produces, for example `crop:x=..;y=..;w=..;h=..`), `ImageConfirmedAtUtc`, `SourceType`, `SourceId`, `AcknowledgedWarningCodes`, `ContentHash`), `InvalidationFingerprint` (JSON of closed facts), `InvalidatedTrigger` null, `CreatedAtUtc`, `CreatedBy`, `ApprovedAtUtc` null (write-once, set when the state becomes Approved; feeds `ApprovalSnapshot.ApprovedAtUtc`), `StateChangedAtUtc`, `RowVersion`. A SQL trigger rejects UPDATE of the immutable content columns and DELETE. Only `State`, `InvalidatedTrigger`, `StateChangedAtUtc`, `ApprovedAtUtc` (once) and `RowVersion` can change. The local time, zone, fallback and confirmed-at columns are immutable display facts that `ApprovalContentHasher` does not hash. Lifecycle invariant (Requirement 28.11, Owner decision D3 of 2026-12-14): a trigger rejects an INSERT with state Approved and rejects the change to Approved unless the approval already has a `PublishJobs` row and a `PublishEvidence` row, and `IPublishingApprovalStore.ApproveAsync` runs "insert Pending, insert job and evidence, move to Approved" in ONE transaction. The job is never deleted or reassigned. Unique filtered index on (`DraftId`, `Platform`) where `State` in (Pending, Approved), so a Destination has one live approval. |
| `PublishJobs` | `Id`, `ApprovalId` (FK restrict, unique), `Status`, `RemotePostId` null, `RemotePostUrl` null (nvarchar 2048; Owner decision D1: the actual URL the platform returned or the Owner entered, never derived from the post id, kept independently of prepared-image retention), `RemoteContainerId` null, `ContainerReadyAtUtc` null, `FencingToken` (bigint, incremented on every claim), `CurrentAttemptId` null, `ClaimedAtUtc` null, `LeaseExpiresAtUtc` null, `HoldReason` null (the `HoldReason` enum in `Domain/Marketing/Publishing/HoldReason.cs`, created in task 1.20; includes `MissedPost`, `StaleContent` and `ImageChecksumMismatch`), `LastErrorRedacted` (nvarchar 2000) null, `NextAttemptAtUtc` null, `FailedAtUtc` null (set when the status becomes Failed, cleared on retry; drives the unresolved-failure attention age), `TerminalAtUtc` null (set when the status becomes Published or Cancelled; `ImageReference.ForJob` needs it for the retention period), `RowVersion`. The earlier `ClaimId` column is dropped: `CurrentAttemptId` identifies the claim. Checks: `RemotePostId` or `RemotePostUrl` is set when `Status` = Published (a manual resolution may have a URL only); (`FencingToken` = 0 and `CurrentAttemptId` null) or (`FencingToken` > 0 and `CurrentAttemptId` not null); `ClaimedAtUtc` and `LeaseExpiresAtUtc` are both null or both set; `TerminalAtUtc` is set exactly for Published and Cancelled; `FailedAtUtc` is set exactly for Failed. |
| `PublishAttempts` | `Id`, `JobId` (FK restrict), `Destination` (nvarchar 64, immutable: the Page id or Instagram account id in force at the claim; `PublishAttemptRecord.Destination` is required and the policies reject a mixed history), `AttemptNumber`, `FencingToken`, `StartedAtUtc`, `PublishCallStartedAtUtc` null (set in a committed write before a Facebook post or Instagram container publish), `OutcomeRecordedAtUtc` null, `CompletedAtUtc` null, `Outcome`, `RemoteContainerId` null, `RemotePostId` null, `DetailRedacted`. Unique (`JobId`, `AttemptNumber`) and unique (`JobId`, `FencingToken`) (one claim, one attempt); a filtered index on `JobId` where `PublishCallStartedAtUtc` is set and `OutcomeRecordedAtUtc` is null finds outstanding publish calls. An attempt with `PublishCallStartedAtUtc` set and no `OutcomeRecordedAtUtc` is an outstanding publish call. |
| `PreparedImages` | `Id`, `StorageKey` (random), `MimeType` = image/jpeg, `SizeBytes`, `Width`, `Height`, `Sha256`, `SourcePhotoId` (no FK: the original photograph is preserved independently and may be removed from the draft), `CreatedAtUtc`, `PurgedAtUtc` null. File bytes live in a separate `publish-prepared` folder under `FileStore:RootPath` through a dedicated private store. Never a `MediaAsset`. The row is never deleted; a trigger rejects DELETE and any UPDATE other than setting `PurgedAtUtc` once. |
| `PublishEvidence` | `Id`, `ApprovalId` (FK restrict, unique), `ImageSha256`, `ImageWidth`, `ImageHeight`, `ImageSizeBytes`, `ImageMimeType` (a check constraint allows only `image/jpeg` in the MVP), `ApprovedContentHash` (char 64, the hash of the approved content), `RemotePublicationId` null (the platform's publication id), `PublishedAtUtc` null, `CreatedAtUtc`. Container, post and URL values are NOT stored here (Requirement 12.15, task 1.24): the container and post ids stay on `PublishAttempts` and the post URL on `PublishJobs`. Created in the approval transaction from the confirmed prepared image. There is NO foreign key to `PreparedImages`, so nothing about the prepared-image file record can cascade into evidence. A trigger rejects DELETE, rejects UPDATE of the image columns and the content hash, and allows `RemotePublicationId` and `PublishedAtUtc` to change once from null to a value. |
| `DeliveryLinks` | `Id`, `PreparedImageId` (FK restrict), `ApprovalId` (FK restrict), `TokenHash` (binary 32, unique), `IssuedAtUtc`, `ExpiresAtUtc`, `RevokedAtUtc` null, `ServeCount`. Only the hash of the token is stored. |
| `PublishAuditEntries` | `Id`, `OccurredAtUtc`, `ActorType` (Owner, System), `ActorId` null, `EventType`, `ApprovalId` null (FK restrict), `JobId` null (FK restrict), `DetailRedacted` (nvarchar 2000), `OwnerAuthorizationRef` null. SQL trigger rejects UPDATE and DELETE. |

Relationship rules: every foreign key is restrict-delete and no relationship cascades a delete. `PublishApprovals.PreparedImageId` and `DeliveryLinks.PreparedImageId` point at `PreparedImages`, whose rows are only soft-purged. `PublishEvidence` references only the approval. The purge job's reference check reads approvals, jobs, attempts and delivery links for the image inside the purge transaction.

Indexes: `PublishJobs (Status, NextAttemptAtUtc)` for the scheduler, `PublishAuditEntries (ApprovalId, OccurredAtUtc)`, `DeliveryLinks (ExpiresAtUtc)`.

Not stored anywhere: app secret, authorization code, raw Meta response, plaintext token, full Delivery_URL token.

**Persistence conventions (Owner decisions D1 to D8 of 2026-12-14; `docs/social-publishing-persistence.md` has the full plan, which stays a proposal until the Owner approves the B2 schema, and no migration exists yet).** Enums are stored as strings (their member names) with named check constraints and bounded lengths; the persistence entities are Infrastructure `Stored*` classes with explicit conversions and constraints, not Domain entities. Renaming an enum member later is a data migration (the stored names and the check constraint change), so a pinning test fails on a rename. The approval, job and evidence invariant is enforced by the database and by tests (D3). An optional least-privilege permission script (`DENY` on the append-only tables) is reviewed separately and never applied automatically (D5). The `Microsoft.AspNetCore.DataProtection` package is added only in G2-B4 after its transitive dependencies are checked (D6).

## Detailed design notes

### Meta connection and Owner-only connect flow

```mermaid
sequenceDiagram
    participant O as Owner browser
    participant A as API
    participant S as ConnectionService
    participant G as IMetaConnectGateway
    participant V as ITokenVault
    O->>A: POST /connection/connect
    A->>S: StartConnectAsync(actor)
    S->>S: new random state, store hash and expiry
    S-->>O: authorization URL (MVP scopes only)
    O->>Meta: login and approve
    Meta-->>O: redirect to /connection/callback?code&state
    O->>A: GET /connection/callback
    A->>S: CompleteConnectAsync(actor, code, state)
    S->>S: verify state hash, single use, not expired
    S->>G: exchange code, exchange long-lived (server-side)
    S->>S: verify granted scopes against MVP set
    S->>V: save ciphertext
    S->>S: audit, set state
    A-->>O: redirect to connection page
```

The authorization URL carries no token. The callback accepts a `code` once, and the code is never stored or logged. With real adapters, the exchange needs the app secret from `ISecretSource`. The adapter builds the exchange request so the secret travels only server-to-server and the request URL is not logged; the adapter catches every HTTP exception and returns a failure with no URL, header or body (Req 4.7).

### Permissions (least privilege, with sources)

MVP set, each established-required in the G1 document (Prerequisites, part (a)):

| Permission | Why it is in the MVP | G1 mark |
|---|---|---|
| `pages_manage_posts` | Publish Page photo posts. | Established-required. |
| `instagram_basic` | Instagram Facebook Login route content publishing. | Established-required. |
| `instagram_content_publish` | Create and publish Instagram containers. | Established-required. |
| `pages_read_engagement` | Named by the Instagram content publishing guide for the Facebook Login route. | Established-required for Instagram. |

Everything else is a future feature or conditional and is not requested: `pages_show_list` (listed alongside; G2 re-reads the Page photos reference and the Pages API guides and records the outcome in the design record, and keeps it out unless needed), `pages_manage_engagement`, `pages_read_user_engagement` (engagement management), `publish_video` (video), `ads_management` and `ads_read` (conditional on a Business Manager Page role, to be resolved by documentation or an Owner-authorized check), `business_management` (a Page discovery candidate, requested only inside an Owner-authorized investigation). The permission list lives in `MetaRoutePolicy`, so a change is one reviewed edit.

The G2 documentation re-read is task-level work, not a live call: it opens the cited Meta pages and records the result in `docs/social-publishing.md` with the date.

### Page discovery

`PageDiscoveryService` runs, in order: (1) `me/accounts` with `business_management` added, (2) business `owned_pages` and `client_pages`, (3) direct Page ID lookup and Page token acquisition, (4) direct versus portfolio access check, (5) configured Page ID with token and tasks verified. Production publishing uses strategy 5 only: the configured `FacebookPageId`, a Page token acquired by whichever strategy was proven, and a mandatory task check (CREATE_CONTENT, MANAGE, MODERATE) before the Facebook connection can be Active. Strategies 1, 2 and 4 are investigation-only and need an Owner authorization reference (and, for strategy 1, an Owner-approved request for the extra permission). Each item reports Done, RuledOut or NotRun with a reason. Results go into a new dated run block in `docs/meta-publishing-eligibility.md` (a documentation task that is performed only after an Owner-authorized run).

### Server-side eligibility diagnostic

Implements the G1 design rules: disabled by default, Owner-only, token from the vault, no token in a request, read-only endpoints (`debug_token` with an app token, `me/permissions`, direct Page lookup), summary by allowlist, raw responses in memory only, exceptions scrubbed at the gateway. `DiagnosticSummaryBuilder.Build(TokenFacts, PageDiscoveryReport)` is a pure projection that cannot copy a field outside `DiagnosticSummary`'s fixed properties. A planted token-like value in fake responses must not appear in the summary, logs or exceptions (Req 7.9).

### Media preparation and hosting

- Preparation (Owner decision 6): the system never crops, pads or otherwise changes the composition on its own and never pre-selects a transformation. For an in-range photo the Owner sees a normalized preview (aspect-preserving downscale to the allowed width and a JPEG re-encode, which also strips MPO and JPS structure). For an out-of-range photo `ImageRemediationPolicy.OfferChoices` offers exactly three choices with none selected: an interactive crop with a preview, padding with an Owner-selected background colour, or replacing the photograph. Each preview request goes to `POST /drafts/{draftId}/image-preview`, which returns bytes and their SHA-256 and stores nothing. The Owner then confirms the final preview, and only that confirmation call stores a `PreparedImage` (random key, SHA-256). Because preparation is deterministic (Property 14), the server re-renders on confirmation and rejects the approval when its checksum differs from the one the Owner confirmed. The remediation kind, parameters and confirmation time are bound into the snapshot. The confirmed preview is the final prepared publication image, not an approximation: the stored bytes and their SHA-256 are the ones bound into the snapshot, and `PublisherService` re-hashes the stored bytes before handing them to Meta (Facebook upload or Instagram delivery link) and Holds the job on a mismatch (Owner decision 12). An aspect-preserving downscale and the JPEG re-encode count as normalization and never as composition changes; there is no automatic crop or pad. An unconfirmed approval is rejected and leaves no stored image. Facebook uses the same Owner-confirmed output while its limits are unverified (Req 9.4); a Facebook-specific limit set replaces it after G3 resolves it.
- Hosting: `MediaDeliveryService` issues a `DeliveryLink` at container-creation time, not at approval time, with a window of `DeliveryWindowMinutes` (default 2 hours, below the 24-hour container ceiling). The URL has a 256-bit random token; only the SHA-256 is stored. The route serves one prepared image, nothing else. The link is revoked on Published, Failed, Cancelled, Invalidated and Withdrawn, and a fresh link is issued when a container is re-created.
- Exposure: a public route on the production host is a security change. The route returns 404 while `PublishingEnabled` is false. Exposing it publicly on the production host is an Owner-gated task. During all G2 fake-based work it is reachable only in tests.
- Nothing else is served: the route resolves a `DeliveryLink` row to a `PreparedImage` row; there is no path or file-name parameter. A purged image (`PurgedAtUtc` set) is not servable and returns the same 404.
- Retention and purge (Owner decision 4): redacted audit history is kept indefinitely. `PreparedImagePurgeService` deletes prepared-image bytes 30 days (`PreparedImageRetentionDays`) after the terminal publication or cancellation of every job that uses the image, and never while a Pending approval, an active job (Scheduled, Preparing, Publishing, Held), a retry, a `PublishingOutcomeUnknown` job, an unexpired delivery link or another retained dependency references it. Failed is non-terminal until the Owner explicitly cancels or resolves the job (Owner decision 11), and a Failed job older than `UnresolvedFailureAttentionDays` (default 7) is surfaced to the Owner through the status query (`UnresolvedFailurePolicy`, a pure function of the job's failed-at time, the current time and the threshold). The purge only touches files in `publish-prepared`; the original photograph in the planner store and the media library is never touched. Deleting the bytes and setting `PurgedAtUtc` happen after a reference re-check inside the purge transaction (`UPDLOCK`/`HOLDLOCK` on the image row), the flag is set only after the file delete succeeds, and a failed delete leaves the row for the next run. `PublishEvidence` already holds the checksum, dimensions, size and remote identifiers, so purging removes no evidence.

### Approval and invalidation

`ApprovalService.ApproveAsync` runs `ApprovalReadiness.Check`, confirms the Owner-approved prepared image through `MediaPreparationService.ConfirmAsync`, builds `ApprovalContent` (including the Owner-confirmed `PostIntent` and remediation), computes the hash, stores the snapshot, the invalidation fingerprint, the `PublishEvidence` row and the job in one transaction, and writes the audit entry. `PostIntent` is chosen at approval and lives only in the snapshot (D13), so a different intent is a new approval. Event detail changes (name, dates, hours, timezone, venue, address) invalidate through `SocialFactsComparer`; no intent-specific comparison exists. When `PublishingEnabled` is false the job is created Held (Req 12.5). The snapshot has no update path. Draft edits do not change snapshots; they invalidate them through `ApprovalInvalidationPolicy`, called after every draft mutation, on a facts-comparer warning, and again at the start of every `PublisherService` run and immediately before each content-creating call.

### Scheduling

`SchedulerService.TickAsync` runs every `SchedulerPollSeconds`:

1. `TokenMonitorService.EvaluateAsync`, which holds jobs for any platform in NeedsRenewal.
2. Lease takeover (below), for every job whose lease has expired.
3. Publication-due query: jobs with `Status = Scheduled` where `PublicationEligibilityPolicy.Evaluate(PlannedAtUtc, now)` is Eligible, for both platforms. A job where `ScheduleWindowPolicy.IsLate` is true (delay beyond the single `LateStartToleranceMinutes`) becomes Held with `HoldReason = MissedPost`; any other eligible job is claimed with `TryClaimAsync` and run by the Publisher.
4. Container-preparation query: Instagram jobs with `Status = Scheduled`, no `RemoteContainerId` and `ContainerPreparationPolicy` Eligible. The winner of the claim creates the container and, on success, commits the container id, sets `ContainerReadyAtUtc`, releases the claim and leaves the job `Scheduled`. This query never selects a Facebook job and never makes a publishing call.

The Publisher itself calls `PublicationEligibilityPolicy` with `TimeProvider` immediately before each publishing call (Facebook photo post, Instagram container publish), so even a mistaken claim cannot publish early (Req 26.5).

Two scheduler instances polling together cannot both claim a job because the claim is one conditional `UPDATE ... WHERE Status = 'Scheduled' AND (LeaseExpiresAtUtc IS NULL OR LeaseExpiresAtUtc <= @now)` that increments `FencingToken`, and the caller checks the affected row count.

For Instagram: a preparation claim (quota read, issue a delivery link, create the container with its URL, poll container status with a bounded count and overall timeout, commit the container id), then later a publish claim at the planned instant (confirm the container is still valid, publish, store the media ID immediately, revoke the link). For Facebook: one publish claim at the planned instant, upload the bytes, store the post ID immediately.

#### Lease expiry, takeover and fencing (correction E)

A lease cannot tell a dead worker from a slow one, so takeover is decided from what the attempt had already done, never from the lease alone:

1. Every claim increments `FencingToken` and creates an attempt id. Every outcome, remote-id and status write is a conditional update on `FencingToken` and attempt id, and a write with a stale token returns `LeaseLost`. A worker that gets `LeaseLost` stops and makes no further Meta call.
2. Before the publishing call, the Publisher commits `PublishCallStartedAtUtc` on the attempt under its token. After the call returns, it commits the outcome and remote id under the same token.
3. On takeover, `AttemptTakeoverPolicy.Decide` reads the attempt. `OutcomeUnknown` (a publish call started, no outcome recorded): the attempt and job become `PublishingOutcomeUnknown` and `ReconcilerService` runs. No second publish call is made because the lease expired. `ReRunSafe` (no publish call started, or only a container creation outstanding): the job returns to `Scheduled`, the new worker re-checks eligibility, invalidation and staleness first, and reads the container status before creating another container.
4. If the original worker finishes after the takeover, its writes are rejected. If it observed a remote id, it appends an audit entry with that id (the audit write is not fenced because it is append-only and never changes status), so the Reconciler can match it.

The fake-gateway test (Properties 40 and 41) holds the original worker inside the fake `PublishPhotoAsync` after the fake platform has accepted the post, advances the fake clock past the lease, lets a second worker take over, then releases the first worker, and asserts exactly one remote post, an `OutcomeUnknown` takeover, a rejected stale write and a reconciled `Published` result. A second test does the same while the gateway call is still outstanding and has not yet been accepted.

### Publish execution, failure recovery and duplicate prevention

```mermaid
flowchart TD
    A[Job claimed] --> B{Gate enabled and connection Active}
    B -- no --> H[Held with reason, no Meta call]
    B -- yes --> T{Publication eligible: now at or after planned instant}
    T -- no --> W[Stay Scheduled, no publishing call]
    T -- yes --> C{Invalidated or stale? re-evaluate}
    C -- yes --> H
    C -- no --> D[Read quota - Instagram]
    D -- exhausted or read failed --> H
    D --> E[Content-creating call]
    E -- remote ID returned --> F[Commit remote ID in its own write]
    F --> G[Confirm publish, mark Published, update planner channel, revoke link]
    E -- permanent failure, no remote ID --> X[Failed - redacted, actionable, manual export shown]
    E -- timeout or error after possible acceptance --> U[PublishingOutcomeUnknown]
    U --> R[Reconciler reads remote state]
    R -- match --> G
    R -- no match, read ok --> S[One repeated attempt]
    R -- ambiguous or read failed --> O[Owner review required]
```

Rules enforced by `PublishRetryPolicy`, `RepeatAttemptPolicy` and `PublishStatusMachine`: no blind retry of a content-creating call; a pre-send (preparation) failure retries under its own budget; a confirmed refusal of a sent call retries in place only while the single automatic repeat is unspent and the separate publication budget allows; once the repeat is authorised no further automatic publication attempt exists, and an exhausted budget holds the job with `RetriesExhausted` for the Owner; an item with no returned ID and an uncertain outcome is Unknown, not Failed; a Published job rejects any further publish; the Owner's manual retry and manual resolution take an Idempotency-Key. A partial result is always per Destination: each Destination has its own job, status and remote IDs, and one Destination's failure never changes the other.

#### Application-layer obligations carried from G2-A3

The Domain policies and the status machine cannot enforce the following. Each is a requirement on G2-D (tasks 4.6, 4.7 and 4.8) and needs a test against the fake gateway and fake stores.

1. **Call start and `PublishStarted` are one transaction.** The machine has no `Preparing` plus `LeaseExpiredOutcomeUnknown` transition, and this design does not add one. The Publisher commits `PublishCallStartedAtUtc` and applies `PublishStarted` in a single transaction under the claim's fencing token, through the one store operation `IPublishJobStore.RecordPublishCallStartedAsync` (both writes or neither; it also refuses an expired lease so an expired worker aborts before sending). A separated commit would leave a job stuck in `Preparing` after a crash. The Application must never answer a rejected takeover event by falling back to `ReRunSafe`, because that could send a second publish call.
2. **`OwnerRetry` and `PermanentFailure` are guarded by the caller.** `OwnerRetry` is allowed only when the job's and destination's attempt history is clean: no unresolved uncertain attempt and no attempt with a returned remote post id (the same test `PublishRetryPolicy` applies before it decides a retry). `PermanentFailure` is applied only after `PublishRetryPolicy` decided `GiveUp`, through `PublishRetryPolicy.ToEvent`. The machine accepts both events for any history, so the Application is the guard.
3. **`ReconciledNoMatch` is recorded atomically.** `RepeatAttemptPolicy.Decide` runs before anything is recorded. Only when it returns `RepeatAllowed` does the Reconciler record `ReconciledNoMatch` on the attempt and apply the `ReconcileNoMatch` event, both in one transaction, through the one store operation `IPublishJobStore.RecordReconciledNoMatchAsync`, which fails with `RepeatBudgetSpent` when any attempt of the job and destination already has that outcome. Applying the event without the record leaves repeats unbounded; a record without the event loses the repeat and sends the next `NoMatch` to the Owner.
4. **The reconciliation read is complete.** The Reconciler reads all pages, requests the caption field, covers the union of the attempt windows, and reads only the attempt's platform and account. The window is larger than platform timestamp skew and post delay. A failed or partial read leaves the job `PublishingOutcomeUnknown` with `ReconciliationRequired` and records nothing as `NoMatch`.
5. **Requirement 17.4 gate.** No Domain type carries the reconciliation method. Before calling `ReconcileNoMatch` the Application checks that the platform's method is Confirmed. When it is Unresolved, the job stays `PublishingOutcomeUnknown` for the Owner.
6. **Retryable failures use the retry events, never lease expiry (closed in the Domain).** The Application records the attempt's outcome, calls `PublishRetryPolicy.Decide` with that job's and destination's attempts and the two `RetryLimits`, maps the decision with `PublishRetryPolicy.ToEvent(currentStatus, decision)` and applies the event it returns; it does not choose a retry event itself. A pre-send failure from `Preparing` uses `PreparationRetry` or `PreparationRetriesExhausted`; a confirmed refusal of a sent call from `Publishing` uses `PublicationRefusedRetry` or `PublicationRetriesExhausted`; an ambiguous response always uses `Uncertain`. Exhaustion holds the job with `RetriesExhausted` (`PublishStatusMachine.ImpliedHoldReason`) and the Owner decides. `LeaseExpiredReRunSafe` is used only for a real lease takeover with no publish call started. When a takeover re-runs an attempt safely, the store records a definite outcome (a transient failure, since no call was sent) on the abandoned attempt in the same operation as the takeover (`TryTakeOverExpiredLeaseAsync`), because a `Pending` attempt in the history is treated as unresolved and makes later failures decide `Reconcile`. What remains for G2-D: transaction ownership, the options key and default for the publication budget (the Domain takes both budgets as `RetryLimits`), the Owner's controls on a job Held with `RetriesExhausted` (the machine's only exit from Held is `Resume`, which needs a future planned time and an Active connection, so the Owner path for an expired planned time, and any Held-to-Cancelled path, is for G2-D to settle), and a test against the fake gateway.
7. **Gateway classification.** A rate-limit or error response that may follow an accepted call is classified `Uncertain` (recorded as `OutcomeUnknown`), never `RateLimited` or `Transient`. Only a response that proves the call was refused before acceptance is classified as a definite failure. The fake-gateway tests include a rate limit after an accepted call.

8. **The outcome and the status event are written as a pair (enforced by `OutcomeEventPairing`).** The Application takes the event from `PublishRetryPolicy.ToEvent`, never from its own choice, and writes it with the outcome in one `OutcomeWrite`. The allowed pairs for a call that was sent are: `Succeeded` with `RemoteIdConfirmed` (or `ReconcileMatched` from reconciliation); `TimeoutAfterSend`, `ConnectionLostAfterSend` or `OutcomeUnknown` with `Uncertain` only; `TransientFailure` or `RateLimited` with `PublicationRefusedRetry` or `PublicationRetriesExhausted`; `PlatformRejected` or `InvalidToken` with `PermanentFailure`. Before a call was sent: `Succeeded` with `ContainerReady`; `TransientFailure` or `RateLimited` with `PreparationRetry` or `PreparationRetriesExhausted`; `PlatformRejected` or `InvalidToken` with `PermanentFailure`; a confirmed failure with `Hold` or `Invalidated`. Every other pair is refused, `Pending` and `ReconciledNoMatch` are never written through an outcome write, and `ReconcileNoMatch` has its own store operation. A retry, give-up or hold event is also refused when the attempt or job carries a remote post id. `OutcomeWrite` throws `ArgumentException` for a pair no attempt could accept, and the store re-checks the pair against the stored attempt and returns `Invalid` without changing state, so a retry event can never follow an uncertain outcome and a job whose publish call was sent cannot return to `Scheduled` without `ReconcileNoMatch`. Tested by `OutcomeEventPairingTests`, the pairing theory in `PublishJobStoreContractTests` and `PublishOutcomePairingPropertyTests` (1000 samples).

The Application also passes the full attempt list of exactly one job and one destination, including the latest attempt with its recorded outcome, to `PublishRetryPolicy`, `RepeatAttemptPolicy` and `ReconciliationMatcher`, and passes the correct platform argument for each job. The policies throw `ArgumentException` for a list that mixes jobs, platforms or destinations; the Application must never merge histories or rely on filtering.

### Quota

`PublishQuotaPolicy` reads whatever `quota_total` and `quota_usage` the platform returns. Facebook Reels limits are future-feature. The 400-container and call-volume limits are handled by treating a `RateLimited` failure as backoff, never a loop.

### Token monitoring and reconnect

`TokenExpiryPolicy` decides from the stored expiry, TimeProvider and the last known validity. An invalid-token response from any gateway call sets NeedsRenewal at once. NeedsRenewal holds unpublished jobs for that platform. After the Owner reconnects, jobs stay Held until the Owner resumes each one; a job whose time has passed needs a new planned time and a new approval (new snapshot). Page tokens derived from a long-lived user token have no documented expiry but can be invalidated, so the same invalid-token path applies.

### Key protection mechanism (Windows host)

**Decided (Owner decision 1, 2026-12-13):** the Data Protection key ring is protected with `ProtectKeysWithCertificate` using a DEDICATED Windows certificate for Data Protection. The HTTPS/TLS certificate is never reused. Private-key access is limited to the application service identity and authorized recovery administrators. This architecture decision is separate from, and does not by itself authorize, storing a real Meta credential (Req 4.15). The first real token still needs its own Owner authorization (Req 4.10) after recovery has been tested on a clean environment with fake credentials (task 7.2).

| Mechanism | How it protects the key ring | Decision | Reason |
|---|---|---|---|
| `ProtectKeysWithDpapi()` | Ties the key ring to the local machine or account through Windows DPAPI. | Rejected | Keys cannot move to a rebuilt or replacement host, so every host loss forces a reconnect, and recovery by "re-protecting with the machine key" is not possible off the original machine. |
| `ProtectKeysWithDpapiNG()` | Ties the key ring to an Active Directory identity. | Rejected | Needs a domain controller; `deploy/config` describes a single host with no domain. |
| `ProtectKeysWithCertificate(...)` with a dedicated certificate | An X.509 certificate in the Windows store (`LocalMachine\My`) encrypts the key ring. | Chosen | The certificate and its private key export to a protected PFX and import on any Windows host, with no domain or machine identity. A dedicated certificate keeps the TLS certificate's renewal, ACL and exposure independent of token protection. |

Implementation notes. The vault builds its own `DataProtectionProvider` (separate from the process-wide registration that Identity uses) with `PersistKeysToFileSystem(KeyRingPath)`, `SetApplicationName(ApplicationName)`, `ProtectKeysWithCertificate(currentCertificate)` and `UnprotectKeysWithAnyCertificate(previousCertificates)`. The certificate objects come from the Windows store by the configured thumbprint, store location and store name, and must have a private key. The exact API overloads are confirmed against the pinned ASP.NET Core version in task 2.4. If the certificate or key ring is missing, the vault fails closed (Req 4.13, 4.22).

#### Certificate lifecycle

- **Creation.** An authorized administrator creates the certificate once on the production host (self-signed is acceptable because only this application uses it). Parameters decided by the Owner (decision 8, 2026-12-13): RSA 3072 bit and three-year validity, with key usage for key encipherment and a subject that names its purpose ("PenguinPlank Data Protection (Meta tokens)"). The certificate is installed in `LocalMachine\My`. Its private key is exportable only for the backup ceremony below.
- **Private-key ACL.** Read access to the private key goes only to the application service identity and the authorized recovery administrators, and is verified after installation and after every import.
- **Configuration.** `SocialPublishing:DataProtection:CertificateThumbprint`, `CertificateStoreLocation` and `CertificateStoreName` identify the certificate. The thumbprint is never the TLS certificate's thumbprint; startup validation rejects a configured thumbprint that equals the configured Kestrel certificate thumbprint.
- **Expiry monitoring.** The connection screen and the Token_Monitor warn when the certificate is within 60, 30 and 7 days of its expiry date (`CertificateExpiryWarningDays`, default `[60, 30, 7]`, replacing the earlier single 60-day warning), so rotation happens before expiry.
- **Rotating the certificate itself.** (1) Create the new certificate and ACL it. (2) Back up the new Key_Recovery_Set (see below). (3) Move the current thumbprint into `PreviousCertificateThumbprints` and set `CertificateThumbprint` to the new one. (4) Restart; new Data Protection keys are protected with the new certificate and keys written earlier stay readable through `UnprotectKeysWithAnyCertificate`. (5) Have the vault re-save stored ciphertext under the newest key (a re-protect of tokens, not of the key ring). (6) Keep the old certificate, with its private key, and the backup that holds it for as long as existing protected data (a key-ring key or a stored token ciphertext) still requires it, then retire it and remove its thumbprint from the previous-certificate list. Removing a previous certificate too early makes older keys unreadable, so the vault fails closed and the Owner must reconnect.
- **Data Protection key rotation.** Data Protection's own 90-day key lifetime is not shortened. A new key appears in the key ring on that cycle and must reach the backup (below).

#### Backup, recovery and host migration (Owner decision 7)

Recovery needs BOTH parts of the Key_Recovery_Set: the encrypted key-ring files AND the Data_Protection_Certificate with its private key. Neither alone decrypts anything.

- **Backup location.** A dedicated, encrypted, off-host location that is separate from the routine database backup and the routine media backup (`deploy/backup/Backup-PenguinPlank.ps1` does not carry it). It holds BOTH the encrypted key-ring files AND the PFX export of the certificate with its private key. A host-side check runs daily and compares the key-ring file set and hashes and the certificate thumbprint with the last backed-up values; any change triggers a backup. Backups are also taken after key generation (each new key in the key ring), after key rotation, after certificate creation and replacement, and before a host migration (Owner decision 9). The check and backup are an operational procedure documented in `docs/social-publishing.md` (task 6.10), not application code. The actual destination is a configuration item the Owner completes before production deployment; it is an open configuration item, not a design blocker.
- **Recovery_Credential.** The Owner retains the PFX password in a password manager that is separate from the backup location. It is never in the repository, the database, a log or the same location as the PFX.
- **Recovery procedure.** (1) Prepare the target host. (2) Import the PFX into `LocalMachine\My` using the Recovery_Credential, and set the private-key ACL. (3) Restore the key-ring files to `KeyRingPath` with the directory ACL. (4) Set the thumbprint (and previous thumbprints) in configuration. (5) Start the application and run the vault health check, which decrypts a stored ciphertext without returning the plaintext. Both parts must be restored before the application starts. No procedure here relies on the key ring alone, on regenerating keys, on DPAPI or on re-protecting the key ring with the machine key, because none of those can recover existing tokens.
- **If either part is missing or wrong.** The vault fails closed and the Connection shows NeedsAttention. The Owner tries the recovery procedure first, and reconnects only when the Key_Recovery_Set cannot be recovered. Reconnecting creates new tokens under a new or restored key ring.
- **Host migration.** Migration is a recovery performed before cutover: export and back up both parts, restore both on the new host, verify the health check there, cut over, then delete the old host's private key.
- **Test and rehearsal (gate).** An automated test (task 2.9) runs the whole cycle with a generated test certificate and fake tokens in a temporary directory: protect, back up both parts, wipe, restore both parts, decrypt; then restore only the key ring, and only the certificate, and assert fail-closed. The Owner then rehearses the same cycle on a clean Windows environment with fake credentials (task 7.2) and the result is recorded. Task 7.3 cannot start until that record exists.
- **Runbook.** `docs/runbook-deployment-backup-restore.md` gains a pointer stating that the Key_Recovery_Set is backed up outside the routine set and is restored before the application starts. The detailed procedure lives in `docs/social-publishing.md`.

### Error codes

Each new code expresses a business failure whose recovery differs from every existing `ErrorCode` member; `Validation`, `NotFound`, `Forbidden`, `StaleVersion` and `UploadRejected` are reused everywhere they already fit (see the Error Handling table). The six codes are appended after `OrderItemInProduction = 31` in `src/PenguinPlank.Domain/Common/ErrorCode.cs`, each with an XML doc comment, and mapped in `src/PenguinPlank.Api/Errors/ErrorCodeHttpMapping.cs`, which already throws `ArgumentOutOfRangeException` for any unmapped code, so a missing mapping fails fast rather than silently.

| Name | Value | HTTP mapping | Retry behavior | User-facing message | Recovery action |
|---|---|---|---|---|---|
| `PublishingDisabled` | 32 | 409 Conflict | Not retryable until the flag changes; no backoff applies. | "Publishing is turned off." | Owner enables `SocialPublishing:PublishingEnabled` (Req 1.1, 1.3, 1.6, 20.2); until then, use the manual export. |
| `ConnectionNotActive` | 33 | 409 Conflict | Not retryable until the Connection becomes Active; the Scheduler holds the job rather than looping. | "Meta connection needs renewal" (Req 5.9) or "Meta connection needs attention", naming the platform. | Owner reconnects or resolves the named missing permission or Page task (Req 5.6, 6.4). |
| `ApprovalInvalidated` | 34 | 409 Conflict | Not retryable; the existing snapshot is never revived. | "This approval is out of date because [trigger]." | Owner reviews the change and approves again (Req 13.8). |
| `QuotaExhausted` | 35 | 429 Too Many Requests | Not retryable until the platform's quota window resets; no immediate backoff loop. | "The daily posting limit is reached. It resets at [time]." | Owner waits for the reset or raises the quota at the platform if available (Req 16.3). |
| `PlatformRejected` | 36 | 422 Unprocessable Entity | Not retryable automatically; Meta rejected the content itself, so repeating the same content-creating call would fail again. | A Redactor-processed, platform-reported reason (Req 15.7). | Owner edits the content and creates a new approval, or uses the manual export. |
| `ReconciliationRequired` | 37 | 409 Conflict | Not retryable automatically; this is exactly the ambiguous-outcome case from the earlier duplicate-post decision, where an automated retry risks a duplicate post. | "We could not confirm whether this was posted. Please review before retrying." | Owner reviews the job (remote state, recent posts) and chooses retry or mark-as-published (Req 17.7). |

A unit test pins the HTTP status and `nameof` string for every pre-existing `ErrorCode` member (32 and below) so this change cannot alter existing public API behavior, alongside the new exhaustive-mapping test for 32 to 37 (task 1.1).

### Image processing package gate

SkiaSharp is the Owner's selection, but no package reference is added until the gated check in task 3.2 passes and is written up in `docs/social-publishing-image-processing.md`. Findings available without adding the package, each from an official source:

- **License**: SkiaSharp is released under the MIT license ([nuget.org/packages/SkiaSharp](https://www.nuget.org/packages/SkiaSharp), read at design time). The underlying Skia engine is BSD-3-Clause; SkiaSharp's README states it wraps Google's Skia Graphics Library ([github.com/mono/SkiaSharp](https://github.com/mono/SkiaSharp/blob/master/README.md)).
- **Current stable line**: the 4.x line is SkiaSharp's current stable major version, confirmed first-stable at 4.148.0 by the .NET team's announcement ([devblogs.microsoft.com/dotnet/skiasharp-4-0-stable](https://devblogs.microsoft.com/dotnet/skiasharp-4-0-stable/)), with the GitHub releases page showing ongoing 4.15x stable patch releases, most recently 4.159.0 ([github.com/mono/SkiaSharp/releases](https://github.com/mono/SkiaSharp/releases)). Task 10.5 MUST re-read the NuGet package page at pin time to confirm the exact current stable version and its publish date, because this list is a snapshot from design time, not a pin.
- **Native dependencies**: SkiaSharp's own packaging documentation states that the core `SkiaSharp` package auto-includes the matching native asset for most platforms, but Linux, WebAssembly, NanoServer and WinUI need an explicit `NativeAssets` package added by the application ([github.com/mono/SkiaSharp/blob/main/documentation/dev/packages.md](https://github.com/mono/SkiaSharp/blob/main/documentation/dev/packages.md)). Skia's bundled native libraries (Brotli, Expat, libpng, zlib, and historically libwebp) are updated across SkiaSharp's stable 4.15x releases per the GitHub release notes; task 3.2 MUST record from the pinned release's `cgmanifest`/release notes the exact bundled versions of libjpeg-turbo, libpng, zlib, libwebp and freetype/harfbuzz, because this design does not pin a version.
- **Host compatibility**: Production is Windows with Kestrel (per `deploy/config/appsettings.Production.template.json`), where the core package's Win32 native asset is auto-included, consistent with the packaging documentation above; task 3.2 MUST confirm the x64 (or arm64, if applicable) asset and VC runtime presence on the actual host. CI (`.github/workflows/ci.yml`) runs every job on `runs-on: ubuntu-latest`, so the test project (never a library project, per the packaging guidance) needs `SkiaSharp.NativeAssets.Linux.NoDependencies` added as a test-only reference for the image transformer's tests to run in CI and for a local Linux dev container, while `PenguinPlank.Infrastructure` itself takes no Linux-specific reference.
- **Security**: the SkiaSharp repository's GitHub Security Advisories page lists no published advisories as of the date this design was read ([github.com/mono/SkiaSharp/security/advisories](https://github.com/mono/SkiaSharp/security/advisories)). The historical libwebp heap-overflow, CVE-2023-4863, was tracked against SkiaSharp as GitHub issue #2608 and fixed by updating the bundled libwebp to 1.3.2 on the `release/2.x` branch via PR #2623 ([github.com/mono/SkiaSharp/issues/2608](https://github.com/mono/SkiaSharp/issues/2608), [github.com/mono/SkiaSharp/pull/2623](https://github.com/mono/SkiaSharp/pull/2623)); task 3.2 MUST confirm the pinned 4.x version's bundled libwebp is at or above 1.3.2 and MUST run `dotnet list package --vulnerable` (the repo already enforces NuGet audit) before the package reference is committed.

Content from the cited GitHub and NuGet pages was rephrased for compliance with licensing restrictions; no passage above reproduces more than a short paraphrase of any single source.

### Scheduling, timezone, missed posts and stale content

`Scheduling_Zone` defaults to the IANA id `America/Los_Angeles`, matching `LocalDateConverter.BusinessTimeZoneId` (`src/PenguinPlank.Domain/Common/LocalDateConverter.cs:28`) used elsewhere for Event and Market scheduling. `ApprovalService.ApproveAsync` resolves the Owner-entered local date and time to UTC with `SchedulingZoneResolver`, which follows the same `TimeZoneInfo` approach as `LocalDateConverter.ToStoredInstant`: a wall-clock value inside a spring-forward gap is rejected rather than silently shifted (Req 25.3), and a wall-clock value inside a fall-back overlap requires the Owner to pick the first or second occurrence, defaulting the pre-selected UI choice to the first occurrence (Req 25.4). The local value, the zone id and the resolved UTC instant are stored on the approval (Req 25.2). The Scheduler and every policy act only on the resolved UTC instant, so DST changes between approval and publish never move the planned moment.

Late start and missed posts (Owner decision 2): one option, `SocialPublishing:LateStartToleranceMinutes` (default 30, range 0 to 360), decides both whether a slightly late job still starts and whether a job missed during downtime is recovered. The Scheduler measures `now - PlannedAtUtc` whenever it considers a Scheduled job. Within the tolerance the job starts. Beyond it the job is Held with `HoldReason = MissedPost`, shown as "Needs Owner decision: missed", and the Owner must re-approve or reschedule it, which creates a new snapshot. No second grace value exists, so no two numbers can contradict each other. A reason to split would be a case where a stuck publish retry needs a different window from a missed slot; none has been found.

Stale content (correction B): `StaleContentPolicy.Evaluate` is pure and runs in `PublisherService` immediately before every content-creating call, after `ApprovalInvalidationPolicy`. It distinguishes three post intents, chosen by the Owner at approval and stored in the snapshot (D13):

| Intent | Meaning | Valid window (S = event start, E = exclusive end boundary) | Stale (blocked) when | Planned time allowed at approval |
|---|---|---|---|---|
| Announcement | An upcoming event | `now < S` | `now >= S` (container creation or publishing call) | `planned < S` |
| HappeningNow | A post made while the event is under way | `S <= now < E` | `now < S` (publishing call only) or `now >= E` (container creation or publishing call) | `S <= planned < E`, approvable days ahead |
| Recap | A post after the event | `now >= E`, no upper limit | `now < E` (publishing call only); never stale after E because of event times | `planned >= E`, approvable ahead |

The check is made twice: on the planned time during approval (`ApprovalReadiness`) and on the actual current time immediately before the call (`StaleContentPolicy`). A Facebook photo post and an Instagram container publish are publishing calls. An Instagram container creation is checked only for the expiry rules, because it happens up to the container lead before the planned instant, so a HappeningNow post planned at exactly `S` can still have its container prepared.

Intent applies only when `SocialDraft.SourceType` is `Event`; the planner already enforces that an Event source uses `MarketAnnouncement` and no other source does (`SocialDraftService`, create validation). The mapping onto the planner's existing templates does not add a template:

| Planner template (`SocialTemplate`) | Source type | Intent | Stale rule |
|---|---|---|---|
| `MarketAnnouncement` | Event | Announcement, HappeningNow or Recap, confirmed by the Owner (suggestion from event timing) | Per the table above, plus the availability window if the draft carries availability |
| `ProductRestock` | Product (with a variant) | None | Availability based: stale when the availability snapshot is older than `SocialPlanner:StockFreshnessHours` |
| `BehindTheScenes` | Product, Variant or Batch | None | No event rule; invalidated by stage or product changes (the existing comparer) |

A Recap reuses the `MarketAnnouncement` draft with an Owner-written caption; a dedicated recap template is a planner change and is not in G2.

Event instants. `SocialPublicFacts` holds the event start and end as local wall-clock values in `EventTimezone`. The policy needs UTC instants, so the Application layer resolves them with the planner's event-zone rule (the event's own zone, then the business zone, then UTC), which today lives in the internal `SocialEventZone` class of Infrastructure. Increment G2-D extracts that lookup into a small public pure function that `SocialEventZone` then calls, so the rule is shared and not copied. Where `EventEndLocal` is absent, the next local midnight in the event's timezone after the start (the start of the following local calendar day, resolved with the same `TimeZoneInfo` rules) is the exclusive end boundary (Owner decision 10). The resulting `EventInstants` pair carries a start (inclusive for HappeningNow) and an exclusive end boundary.

Precedence. Stale-content checks always take precedence over the late-start tolerance: a job inside the tolerance whose snapshot is stale is Held with `HoldReason = StaleContent`, makes no content-creating call and needs Owner re-approval. Invalidation checks (changed event name, dates, hours, timezone, venue or address through `SocialFactsComparer`) run first and stop the call with an `ApprovalInvalidated` outcome, so changed event details can never publish under an old approval. This staleness check is narrower than invalidation: invalidation catches a changed fact, staleness catches an unchanged but now outdated fact.


### Live mode and visibility

`VisibilityStatus` on the connection starts Unknown. Meta documents that development-mode data is visible only to role users until the app is Live, and whether a development-mode post is public is unresolved. G2 design position: development mode is not assumed enough for public visibility. The Owner decides, with an Owner-approved controlled test in G3, whether Live mode is acceptable. G2 adds the recording of that result and the notice in the approval panel, and no Live mode switch. `LiveModeApproved` exists only as a recorded Owner decision that unlocks the "visibility confirmed" display; it never changes a Meta setting.

### Planner integration

Planner behavior is unchanged (Req 19). New code reads drafts through the existing `ISocialDraftStore` and `ISocialPhotoStore`. A Published outcome writes the draft channel status through `SocialStatusPolicy`. Manual status recording on a channel with an open approval is blocked with a message to withdraw first.

## Correctness Properties

*A property is a characteristic or behavior that should hold true across all valid executions of a system-essentially, a formal statement about what the system should do. Properties serve as the bridge between human-readable specifications and machine-verifiable correctness guarantees.*

Reflection on the prework: it found these redundancies, which are merged. Disabled-flag rejection for publish and for the scheduler (1.3, 1.4) is one property. The token-never-leaks criteria (3.9, 4.2, 11.11, 15.11, 18.4) are all covered by the redaction property. Missing-permission and extra-permission detection (3.7, 8.6) are one set-comparison property. Invalidation triggers 13.1 to 13.5 and the event detail change in 13.3 (name, dates, hours, timezone, venue, address, derived from `SocialFactsComparer`) are one property over the fingerprint. Terminal-state, cancel, withdraw, resume and "Published rejects publish" criteria (5.6, 5.7, 12.9, 13.7, 14.6, 17.11) are one state-machine property. Idempotent approve and idempotent manual actions (12.11, 17.12) are one property. Per-destination independence (12.13, 15.4, 15.5, 15.6) is Property 23; Property 36 is not redundant with it because it pins the already-terminal Destination case. Delivery URL expiry, revocation and the identical 404 (11.1, 11.3 to 11.5, 28.8) are one property. Criteria classed as documentation, process or task-plan constraints (3.13, 4.3, 4.4, 4.9, 4.14, 4.16, 4.17, 4.20, 4.21, 6.6, 6.7, 6.10, 8.4, 8.5, 9.1, 22.x, 23.x, 24.5) have no property and are covered by examples, integration tests, the task plan and review.

The update of 2026-12-13 changed and added properties as follows, and none duplicates another. Property 5 and Property 32 now run against a certificate-protected key ring. Property 44 covers certificate rotation (4.18). Property 13 now covers the three Image_Remediation choices and Owner-supplied parameters instead of an automatic plan. Property 14 includes the Owner's parameters. Property 42 covers confirmation binding (10.11, 10.12). Property 34 covers the single Late_Start_Tolerance. Property 35 covers stale content by post intent and Property 39 covers stale precedence over the tolerance; they differ because 35 is the stale decision itself and 39 is the ordering against lateness. Property 37 covers publication eligibility and Property 38 covers independence of Instagram container preparation from Facebook publication. Properties 40 and 41 cover lease takeover and fencing. Property 43 covers the purge decision and evidence survival.

### Property 1: Disabled publishing makes no Meta call

*For any* Publish_Job, approval snapshot and connection state, and *for any* set of due jobs, when `PublishingEnabled` is false the Publisher returns a `PublishingDisabled` failure, the Scheduler starts no job, and the fake Meta gateway records zero calls.

**Validates: Requirements 1.3, 1.4**

### Property 2: Out-of-range options fail validation by name

*For any* `SocialPublishingOptions` with at least one value outside its documented range (including `LateStartToleranceMinutes`, `PreparedImageRetentionDays`, `UnresolvedFailureAttentionDays`, `LeaseMinutes`, a `CertificateExpiryWarningDays` list with an out-of-range or duplicate value, an invalid `SchedulingZone`, or a Data Protection thumbprint equal to the TLS thumbprint when publishing is enabled), `Validate` returns a failure whose message names that option, and *for any* options with all values in range `Validate` succeeds.

**Validates: Requirements 1.7, 4.16, 4.18, 14.5, 25.1, 28.2, 28.10**

### Property 3: Connect state is single-use and bound

*For any* sequence of connect callbacks, a callback is accepted only when its state value matches the most recent unexpired, unused state issued to the same Owner session; every callback with a missing, mismatched, reused or expired state is rejected and changes no connection data.

**Validates: Requirements 3.3**

### Property 4: Granted-permission evaluation is exact set comparison

*For any* granted permission set and any required MVP set, the evaluation reports as missing exactly the required permissions that are not granted, reports as extra exactly the granted permissions that are neither required nor Owner-approved additions, and sets the Facebook or Instagram connection to NeedsAttention if and only if the missing set for that platform is non-empty.

**Validates: Requirements 3.7, 8.6**

### Property 5: Token vault round trip hides plaintext

*For any* token string, saving it through the certificate-protected vault and reading it back returns the same token, and the stored ciphertext bytes do not contain the plaintext token bytes.

**Validates: Requirements 4.1, 4.4**

### Property 6: Redaction removes every planted secret

*For any* text that embeds, at arbitrary positions, any of: a bearer value, an `access_token`, `input_token`, `fb_exchange_token` or `client_secret` or `code` pair, a string beginning `EAA` or `IG` of 20 or more characters, or a long opaque string, the redacted output contains none of the embedded secret values, is at most the maximum length, and is non-empty.

**Validates: Requirements 3.9, 3.10, 4.2, 4.6, 11.11, 15.11, 18.4**

### Property 7: Gateway failures carry no request detail

*For any* exception thrown by the HTTP layer whose message, URL, header or body contains a planted secret value, the gateway returns a failure whose message contains no planted value, no URL path or query, no header and no body.

**Validates: Requirements 4.7, 7.7**

### Property 8: Token expiry evaluation

*For any* expiry time, current time, warning window, renewal window and last-known validity, where both windows are non-negative and the renewal window is not longer than the warning window (any other pair is rejected), the connection state is NeedsRenewal (not publishable, and its jobs are Held with `ConnectionNeedsRenewal`) if and only if the token is known invalid, or an expiry is known and the current time is at or after it, or the remaining time is within the renewal window; it is Active with a warning (still publishable) if and only if it is not NeedsRenewal and the remaining time is within the warning window; an unknown expiry is Active unless the token is known invalid; and the data-access expiry never changes the result.

**Validates: Requirements 5.1, 5.2, 5.3, 5.4, 5.10**

### Property 9: Renewal holds every unpublished job

*For any* set of Publish_Jobs for a platform in mixed statuses, when that platform enters NeedsRenewal, every job that was Scheduled, Preparing or Held becomes Held, no job is removed or changed in any other field, and jobs that were Published, Failed or Cancelled are unchanged.

**Validates: Requirements 5.5**

### Property 10: Page tasks gate the Facebook connection

*For any* set of Page tasks returned for the configured Page, the Facebook connection becomes Active if and only if the set contains CREATE_CONTENT, MANAGE and MODERATE; otherwise the connection is NeedsAttention and the message names exactly the missing tasks.

**Validates: Requirements 6.3, 6.4**

### Property 11: No live discovery without authorization

*For any* Page discovery strategy that needs a live call and any run request without an Owner authorization reference, the strategy reports NotRun with a reason and the fake gateway records zero calls.

**Validates: Requirements 6.8, 7.8**

### Property 12: Diagnostic summary is an allowlist projection

*For any* token facts and Page discovery report, including ones with extra fields and planted token-like values, the diagnostic summary contains only the allowed fields, contains no planted value, and shows granular scope targets only as a count or "all objects".

**Validates: Requirements 6.9, 7.5, 7.6, 7.9**

### Property 13: Image limits and remediation choices

*For any* image facts, `Check` reports no violation if and only if the format is standard JPEG, the size is at most 8 MB, the width is 320 to 1440 and the aspect ratio is 4:5 to 1.91:1. *For any* image facts whose aspect ratio is out of range, `OfferChoices` returns exactly the choices Crop, Pad and Replace with none marked selected and produces no output image. *For any* Owner-supplied crop box or background colour, `PlanCrop` and `PlanPad` return a plan whose output satisfies `Check`, or a rejection that names a violated limit.

**Validates: Requirements 10.1, 10.2, 10.3, 10.4, 10.10, 10.13**

### Property 14: Image preparation is deterministic

*For any* source image, limits and Owner-chosen remediation parameters, preparing it twice produces the same dimensions, format and checksum.

**Validates: Requirements 10.7**

### Property 15: Facebook limit evaluation reports violations and unverified limits

*For any* image facts and any facebook limits where each limit is either a value or unverified, the result lists a violation for each set limit that is exceeded, lists none for a limit that is satisfied, and carries an "unverified" note for each limit that is unset.

**Validates: Requirements 9.3, 9.4**

### Property 16: Delivery URL servability

*For any* delivery link, request time and approval, job or image state, the link is servable if and only if the token hash matches, the time is before the expiry, the link is not revoked, the prepared image is not purged, and the approval is Approved with a non-terminal job; and *for any* non-servable request (unknown, expired, revoked or purged) the response is the same 404 with the same body.

**Validates: Requirements 11.1, 11.3, 11.4, 11.5, 28.8**

### Property 17: Approval content hash is canonical

*For any* two approval contents, their hashes are equal if and only if every content field (platform, caption, prepared image reference and checksum, planned time, source, post intent, confirmed remediation and acknowledged warning codes) is equal.

**Validates: Requirements 12.1, 12.2, 12.14, 14.7**

### Property 18: Snapshots survive draft edits

*For any* approved snapshot and any sequence of draft edits (caption, photos, date, channel, source facts), the snapshot's content fields and content hash are unchanged afterwards, and the content the Publisher would send equals the snapshot.

**Validates: Requirements 12.3, 12.4**

### Property 19: Readiness check matches the rules exactly

*For any* draft, photo choice, planned time, current time, post intent, event instants, platform limits, image confirmation and acknowledged warning set, `ApprovalReadiness.Check` returns a violation for each rule that is broken (not exactly one photo, empty or over-length caption, planned time earlier than the lead time, an unacknowledged warning, an unconfirmed image, a missing intent for an event source, an Announcement planned at or after event start, a HappeningNow post planned before event start or at or after the exclusive end boundary, a Recap planned before the end boundary) and returns no violation when none is broken, including a HappeningNow post planned exactly at event start and a Recap planned exactly at the end boundary.

**Validates: Requirements 9.5, 10.8, 10.11, 12.6, 12.7, 12.8, 27.1, 27.6, 27.11**

### Property 20: Invalidation follows the fingerprint

*For any* approved fingerprint and current fingerprint, the evaluation returns Valid when they are equal; returns Invalidated with the trigger that matches the first differing field (caption, photos, planned date, channel, availability, event details including name, dates, hours, timezone, venue and address, product details, stage or source missing) when they differ, where every fact-based trigger equals the one derived from `SocialFactsComparer`; returns the state unchanged when the approval is already Invalidated, Withdrawn or Published; and an Invalidated approval is never returned to Approved.

**Validates: Requirements 13.1, 13.2, 13.3, 13.4, 13.5, 13.7, 13.8, 13.9**

### Property 21: Invalidation stops content creation

*For any* Publish_Job whose approved fingerprint differs from the current fingerprint at the start or at any point before a content-creating call, the Publisher makes zero content-creating calls on the fake gateway and ends with the job Held.

**Validates: Requirements 13.6**

### Property 22: Approve and manual actions are idempotent

*For any* approve, retry or resolve-manually request, applying it twice with the same Idempotency_Key yields the same result as applying it once, creates exactly one snapshot, attempt or resolution, and makes no extra gateway call.

**Validates: Requirements 12.11, 17.12**

### Property 23: Destinations are independent

*For any* approval with a Facebook and an Instagram Destination, and *for any* pair of outcomes (success, failure, uncertain, invalidation, withdrawal) applied to the two, each Destination ends in the state its own outcome produces, and applying an outcome to one never changes the other Destination's status, remote IDs or planner channel status.

**Validates: Requirements 12.13, 15.4, 15.5, 15.6**

### Property 24: Publish status machine

*For any* current status and event, `PublishStatusMachine.Apply` returns a transition if and only if the pair is in the transition table (including ClaimForPreparation, ClaimForPublish, ContainerReady, PublishStarted, the lease-expiry events and the four retry events PreparationRetry, PublicationRefusedRetry, PreparationRetriesExhausted and PublicationRetriesExhausted); every other pair returns a typed `PublishTransitionResult` rejection (no shared `ErrorCode` is used); Published and Cancelled accept no event; Cancel from Scheduled yields Cancelled and the Publisher then makes no call; Resume is accepted only from Held with a future planned time and an Active connection; Publishing returns to Scheduled only by PublicationRefusedRetry and is Held only by PublicationRetriesExhausted; PublishingOutcomeUnknown is left only by ReconcileMatched, ReconcileNoMatch or an Owner resolution, so no retry event is accepted from it; and Withdraw of a not-yet-started approval cancels its job.

**Validates: Requirements 5.6, 5.7, 12.9, 14.6, 17.11, 17.26, 17.27**

### Property 25: Container window and lateness

*For any* platform, planned time, current time, container preparation window and late-start tolerance, `ContainerPreparationPolicy` is Eligible if and only if the platform is Instagram, the current time is at or after `planned - window` (inclusive), strictly before the planned time (exclusive) and not more than 24 hours before it, and `ScheduleWindowPolicy.IsLate` is true if and only if the delay past the planned time is strictly greater than the tolerance (a delay exactly equal to the tolerance is not late; one second beyond it is late).

**Validates: Requirements 14.1, 14.5**

### Property 26: Remote ID is committed before the next step

*For any* injected failure at any step after Meta returns a container ID, post ID or media ID, the stored job contains that ID.

**Validates: Requirements 15.2**

### Property 27: Quota evaluation uses the platform's numbers

*For any* `quota_usage` and `quota_total`, the policy returns Exhausted if and only if usage is at least total, and returns Available with the exact remaining count otherwise, with the same logic for a total of 50, 100 or any other value.

**Validates: Requirements 16.1, 16.2**

### Property 28: Retry decisions never repeat an uncertain publish

*For any* attempt history of one job and one destination and any last outcome, the retry decision after an Uncertain outcome (a timeout or error after the request was sent) is Reconcile and never a retry; a retry is decided only for a confirmed failure with no returned remote post ID and no unresolved uncertain attempt (Pending, TimeoutAfterSend, ConnectionLostAfterSend, OutcomeUnknown) anywhere in the history; a pre-send (preparation) failure yields RetryPreparation while preparation attempts are below the preparation maximum and HoldRetriesExhausted otherwise, independently of the publication budget; a confirmed refusal of a sent call yields RetryPublication only while no attempt has outcome ReconciledNoMatch and publication attempts are below the publication maximum, and HoldRetriesExhausted otherwise; once ReconciledNoMatch exists no further automatic publication attempt is ever decided, so a later refusal or rate limit never restores the repeat and a later uncertain outcome decides Reconcile and RepeatAttemptPolicy then requires the Owner; at most one automatic repeat after a no-match reconciliation is allowed per job and destination; retries never exceed the two budgets; a history that mixes jobs, platforms or destinations is rejected with ArgumentException; and driving only the retry, repeat, matcher and status policies over random adversarial outcomes never issues more than the publication maximum plus one publication call, never a publication call while an uncertain outcome is unresolved, and never leaves PublishingOutcomeUnknown except through reconciliation or Owner resolution.

**Validates: Requirements 17.1, 17.2, 17.6, 17.9, 17.10, 17.22, 17.23, 17.24, 17.25, 17.26, 17.27, 17.28**

### Property 29: Reconciliation matching

*For any* snapshot, attempt record and list of remote posts, the matcher, using every attempt of the platform, returns Matched when exactly one distinct remote post ID is stored and that post is in the list, or, when no ID is stored, exactly one post matches the caption hash within the union of the attempt time windows and no post inside a window has an unreadable (null or blank) caption; returns Ambiguous when a stored ID is missing from the list, when more than one distinct ID is stored, when two or more posts match, when a post inside a window has an unreadable caption, or when no attempt of the platform exists; returns NoMatch only when no ID is stored and every post inside a window has a readable caption that differs (or no post is inside a window); a Matched result results in zero further publish calls; and a NoMatch permits at most one repeated attempt per job and destination (`RepeatAttemptPolicy`); a list of attempts that mixes jobs, platforms or destinations is rejected with ArgumentException instead of being filtered.

**Validates: Requirements 17.3, 17.4, 17.5, 17.6, 17.7, 17.28**

### Property 30: No duplicate remote post

*For any* sequence of fault injections (timeout after acceptance, error before acceptance, read failure, restart, concurrent scheduler ticks, lease expiry with the original worker still running) applied to a fake platform, the fake platform never holds more than one remote post for one approval snapshot, and a job whose outcome is uncertain is never reported Failed.

**Validates: Requirements 14.4, 17.1, 17.2, 17.3, 17.14, 17.19**

### Property 31: Enabling publishing requires the Owner confirmations

*For any* combination of the three Owner confirmations (Instagram account type, Page Publishing Authorization, Page two-factor), the request to enable `PublishingEnabled` is accepted if and only if all three are present and the connection is Active for at least one platform; otherwise it is rejected with the missing items named.

**Validates: Requirements 1.6, 20.2**

### Property 32: Token vault fails closed

*For any* ciphertext that cannot be decrypted (wrong, rotated-away, or missing key), *for any* configuration in which the Key_Ring files or the Data_Protection_Certificate private key is missing, and any plaintext token, reading it returns a failure that marks the Connection as needing reconnect, the Token_Vault returns no plaintext and raises no unhandled exception, and no caller falls back to an unencrypted value.

**Validates: Requirements 4.13, 4.19, 4.22**

### Property 33: Scheduling zone resolves DST consistently

*For any* local date and time in the Scheduling_Zone that is not in a spring-forward gap, resolving it to UTC and back to local through the stored zone id returns the same local value; *for any* local date and time inside a spring-forward gap, resolution is rejected; and *for any* local date and time inside a fall-back overlap, the first and second occurrence each resolve to a distinct, later UTC instant, with the first chosen whenever the Owner does not pick explicitly.

**Validates: Requirements 25.1, 25.2, 25.3, 25.4, 25.5**

### Property 34: One tolerance gates automatic start and missed-post recovery

*For any* planned time, current time and `LateStartToleranceMinutes` value, the Scheduler starts the job automatically if and only if the delay is within the single tolerance (a delay exactly equal to the tolerance is within it, one second beyond is not; whether the job is ordinarily late or recovered after downtime), and otherwise the job is Held with the hold reason MissedPost and is not published automatically. No second grace value changes the outcome.

**Validates: Requirements 14.5, 25.6, 25.7**

### Property 35: Stale content is decided by post intent

*For any* approved snapshot, post intent, event start and exclusive end boundary (including a boundary derived as the next local midnight when the event has no end time), current time, staleness window and check point, `StaleContentPolicy.Evaluate` returns Stale if and only if one of these holds: the intent is Announcement and the current time is at or after the start; the intent is HappeningNow and the current time is at or after the end boundary; the intent is HappeningNow and the check point is a publishing call and the current time is before the start; the intent is Recap and the check point is a publishing call and the current time is before the end boundary; or the availability snapshot is older than the window. A HappeningNow post exactly at the start is fresh and exactly at the end boundary is stale; a Recap exactly at the end boundary is fresh. A snapshot with no intent is never stale because of event times, and in every Stale case the Publisher makes zero content-creating calls and the job requires Owner re-approval.

**Validates: Requirements 27.2, 27.3, 27.4, 27.5, 27.7, 27.8, 27.9, 27.10, 27.11**

### Property 36: Published Destinations are never repeated by the other Destination's outcome

*For any* approval with independent Facebook and Instagram attempt histories, *for any* sequence of outcomes (success, failure, timeout-then-success, PublishingOutcomeUnknown) applied to one Destination after the other Destination has already reached Published, the already-Published Destination's remote ID, URL and attempt count are unchanged and the fake gateway records no further content-creating call for it.

**Validates: Requirements 17.16**

### Property 37: Publication eligibility starts at the planned instant

*For any* platform (Facebook or Instagram), planned instant, current time and container preparation window, `PublicationEligibilityPolicy` is Eligible if and only if the current time is at or after the planned instant (inclusive: one second before is not eligible, exactly at and one second after are), and a true `ContainerPreparationPolicy` result for the same inputs never makes it Eligible.

**Validates: Requirements 26.1, 26.2, 26.6**

### Property 38: Nothing publishes early, and container preparation never triggers Facebook publication

*For any* platform, planned instant, current time and container preparation window, running the Scheduler and Publisher against the fake platform with a fake clock makes zero publishing calls (a Facebook photo post or an Instagram container publish) while the current time is before the planned instant, including one second before; makes a publishing call at exactly the planned instant and one second after when the other checks pass; and, when the current time is inside the Instagram container preparation window, creates at most the Instagram container, leaves the Instagram job Scheduled, and records no Facebook call of any kind for the same approval.

**Validates: Requirements 26.1, 26.3, 26.4, 26.5, 26.6, 26.7**

### Property 39: Stale content takes precedence over the late-start tolerance

*For any* job inside the late-start tolerance whose snapshot is stale, the Publisher makes zero content-creating calls and the job is Held with the hold reason StaleContent and requires Owner re-approval, whatever the tolerance value.

**Validates: Requirements 25.8**

### Property 40: Lease takeover never repeats a potentially successful publication

*For any* attempt state at the moment a lease expires, `AttemptTakeoverPolicy` returns OutcomeUnknown whenever a publish call was started and has no recorded outcome (whether the original worker is still running or the remote request is still outstanding), and the second worker then makes zero publishing calls and the job goes to reconciliation; it returns ReRunSafe only when no publish call was started and the record is consistent with that: a record with no call start but a recorded send-time outcome (TimeoutAfterSend, ConnectionLostAfterSend, OutcomeUnknown), a success, an undefined outcome or a returned remote post ID returns OutcomeUnknown; and lease expiry is never used for an ordinary known failure, which uses the retry events of the status machine (Property 24).

**Validates: Requirements 17.18, 17.19, 17.20, 17.27**

### Property 41: A stale fencing token cannot record an outcome

*For any* interleaving of claims, lease expiry, takeover and outcome writes by two workers on a fake store and fake clock, an outcome, remote-id or status write is accepted if and only if its fencing token and attempt id equal the job's current values and all four values are initialised (a token of 0 or less or an empty attempt id never authorises a write, even when both sides match), a rejected writer makes no further gateway call, and a remote identifier observed by a stale writer appears only in an append-only audit entry.

**Validates: Requirements 17.17, 17.18, 17.21**

### Property 42: A prepared image exists only after Owner confirmation

*For any* sequence of preview and remediation requests without a confirmation, the prepared-image store is unchanged; and *for any* confirmation whose checksum equals the re-rendered preview checksum, exactly one prepared image is stored and its checksum is the one bound into the snapshot, while a confirmation with a different checksum stores nothing and rejects the approval; and *for any* stored prepared image whose bytes hash to a value other than the snapshot's checksum, the Publisher makes zero content-creating calls and holds the job with the reason ImageChecksumMismatch.

**Validates: Requirements 10.6, 10.11, 10.12, 10.13, 15.1**

### Property 43: Purge never removes a referenced image and never removes evidence

*For any* prepared image, set of references, current time and retention period, `PreparedImagePurgePolicy` returns Purgeable if and only if the image is not already purged, every referencing job is terminal (Published or Cancelled; a Failed job that the Owner has not cancelled or resolved is non-terminal) with its terminal time plus the retention period at or before the current time, and no reference is a Pending approval, an Approved approval with no associated job (fail closed), an active job, a retry, a PublishingOutcomeUnknown job or an unexpired delivery link; Invalidated and Withdrawn approvals never block, and an Approved approval with a job is governed by its job; and after any purge the Publishing_Evidence rows are unchanged.

**Validates: Requirements 28.2, 28.3, 28.5, 28.7, 28.11**

### Property 44: Certificate rotation preserves decryptability only while the old certificate is retained

*For any* set of tokens protected under a key ring written while certificate A was current, after rotating to certificate B with A in the previous-certificate list every token still decrypts to its original value, and after A is removed from the list those tokens fail closed with no plaintext.

**Validates: Requirements 4.18, 4.19**

## Error Handling

| Situation | Behavior |
|---|---|
| Anonymous or Staff caller | 401 or 403 on every route (the delivery route has its own rules). Use cases return `Forbidden`. |
| Publishing disabled | `PublishingDisabled` (32), 409, naming `SocialPublishing:PublishingEnabled`. No Meta call. |
| Connection NeedsRenewal or NeedsAttention | `ConnectionNotActive` (33), 409, with the platform and the Owner action. Jobs held, manual export shown. |
| Bad connect state or callback error | 400 problem, no detail from Meta beyond a redacted code. Connection data unchanged. |
| Missing permission after connect | Connection NeedsAttention, the missing permission names shown. |
| Page tasks missing | NeedsAttention for Facebook, names the missing tasks. |
| Image is out of range, or cannot meet a limit | The review shows the three remediation choices (crop with preview, pad with a chosen colour, replace the photograph) with none selected. No image is produced automatically. An approval without a confirmed result is rejected with `Validation` 400 naming the limit or the missing confirmation, and no prepared image is stored. |
| Confirmed checksum does not match the re-rendered preview | `Validation` 400 asking the Owner to preview and confirm again. Nothing is stored. |
| Intent missing for an event post, or the planned time is outside the intent window | `Validation` 400 naming the rule (Announcement planned at or after event start; HappeningNow planned before event start or at or after the end boundary; Recap planned before the end boundary). |
| Stored prepared-image bytes do not hash to the snapshot checksum | Job Held with `HoldReason = ImageChecksumMismatch`, no Meta call, Owner re-approves with a new preview (Req 15.1). |
| A publishing call is attempted before the planned instant | Never sent. The Publisher leaves the job Scheduled without a Meta call; the attempt is a programming error covered by Property 37. |
| Lease lost (stale fencing token) | The write is rejected, the worker stops, and the job follows the takeover decision (`PublishingOutcomeUnknown` when a publish call was outstanding). No user-facing error. |
| Warnings not acknowledged, or planned time too soon | `Validation` 400 listing each violation. |
| Planned time in a spring-forward gap | `Validation` 400 asking the Owner to choose a valid local time (Req 25.3). |
| Planned time in a fall-back overlap without a chosen occurrence | `Validation` 400 asking the Owner to choose the first or second occurrence (Req 25.4). |
| Stale draft or approval version | `StaleVersion` 412, the existing reload prompt. |
| Approval invalidated | `ApprovalInvalidated` (34), 409. The Owner sees the trigger and approves again. |
| Approved snapshot is stale (Announcement at or after event start, HappeningNow before event start or at or after the end boundary, Recap before the end boundary, or availability aged out) | `StaleContentPolicy` blocks the call: the job is Held with `HoldReason = StaleContent`, the Publisher makes no call and the Owner must re-approve, with the rule named (Req 27.3, 27.4, 27.7, 27.9). Stale takes precedence over the late-start tolerance (Req 25.8). |
| Missed post beyond the late-start tolerance | Job Held with `HoldReason = MissedPost`, displayed as "Needs Owner decision: missed"; no Live_Call; Owner re-approves or reschedules (Req 25.6). |
| Quota exhausted or quota read failed | `QuotaExhausted` (35), 429. Job Held, reason shown with the reset time when known. |
| Rate limited by Meta | Backoff per `RetryBackoffOptions`, no loop. After the maximum attempts the job is Held. |
| Meta permanent rejection | `PlatformRejected` (36), 422, job Failed, redacted message, manual export shown. |
| Page Publishing Authorization or two-factor required | Job Failed with a plain message that names the Page setting to change. |
| Uncertain outcome (including a timeout after Meta may have already published) | Job `PublishingOutcomeUnknown`, never Failed, never silently retried. The Reconciler reads remote state. If ambiguous or the read fails, `ReconciliationRequired` (37), 409, and the Owner reviews before any repeated publish. |
| Delivery URL unknown, expired, revoked or flag off | 404, identical body. |
| Scheduler cannot claim a job | Skip it silently. Another instance owns it. |
| Process dies mid-attempt, or the lease expires while the worker is slow | `AttemptTakeoverPolicy` decides: a started publish call with no recorded outcome makes the job `PublishingOutcomeUnknown` and sends it to the Reconciler; otherwise the job returns to Scheduled and is re-checked (Req 17.18 to 17.20). |
| Unsupported content type (carousel, Reel, video) | `Validation` with the actionable message and the manual export option. |
| Key ring files, Data Protection certificate or its private key unavailable, or ciphertext cannot be decrypted | Fails closed: Connection marked NeedsAttention, no plaintext fallback, no unhandled exception (Req 4.13, 4.22). The Owner runs the recovery procedure (both parts of the Key_Recovery_Set) first and reconnects only if recovery is not possible. |
| Prepared image already purged | Never reached for a live job (purge excludes referenced images). A request for a purged image's delivery URL returns the same 404. |
| Unexpected exception | Logged once at the use-case boundary with the redactor, returned as a 500 problem with no detail. |

ProblemDetails mapping gains the six new error codes (D8, numeric values 32 to 37, table above) with an exhaustive mapping test and a regression test that pins every pre-existing code's status and string unchanged.

## Testing Strategy

### Approach

G2 is mostly pure rules and state machines, so it uses both unit tests and property-based tests. PBT applies to the Domain policies, the status machine, the redactor, the matcher and the fault-injection model. It does not apply to EF stores, routes, UI rendering or the real Meta adapters; those use example, integration and component tests.

- **Property-based tests:** CsCheck (already in `UnitTests`, version 4.9.1), minimum 100 iterations per property (CsCheck default is 100; set explicitly where needed). Each property is one test, tagged with a comment `Feature: social-publishing-g2, Property N: <title>`.
- **Unit tests (xUnit):** options defaults and validation examples, the MVP permission list, route policies, fail-closed adapters, caption and status bridge behavior, error mapping, flag-off cases, the manual resolution flow.
- **Fakes:** hand-written fakes for each port. `FakeMetaPlatform` implements `IFacebookGateway` and `IInstagramGateway` with an in-memory remote post store, a call recorder, programmable faults (timeout after acceptance, error before acceptance, rate limit, invalid token) and a quota. `FakeTimeProvider` (already referenced) supplies time. Deterministic ids come from a fake identifier generator.
- **Integration (real SQL Server, existing `AcceptanceApiFactory`):** the migration and its constraints, the unique and filtered indexes, the immutable-column and append-only triggers, the job claim under concurrent callers, restart resume, the Owner auth matrix on every route, the delivery route (expiry, revocation, one file only, headers, rate limit, flag off), the sentinel test that no internal order, buyer, cost or note text reaches a snapshot, and the token vault with real Data Protection to a temporary key directory.
- **Component (bUnit):** connection page, approval panel (review, acknowledgement, state display, manual export always visible), history.
- **Browser (Playwright):** one narrow flow against fakes: approve, see Scheduled or Held, invalidate by editing, manual export still works. No Meta.
- **Image adapter:** the real `IImageTransformer` is tested with small generated fixture images (JPEG, PNG, WebP, MPO-like, and a wide-gamut/ICC-tagged fixture to verify sRGB conversion keeps colors within a stated tolerance rather than silently shifting them). `InstagramImagePolicy`/`FacebookImagePolicy` (pure dimension and aspect decisions) are unit- and property-tested without SkiaSharp; only the adapter itself needs the real library, in its own Owner-gated task after the license and dependency check (task 3.2) passes. The test project references `SkiaSharp.NativeAssets.Linux.NoDependencies` so the adapter's tests run on CI's `ubuntu-latest` runners as well as on the Windows production host, which gets the auto-included Win32 native asset.
- **Timezone and DST fixtures:** unit and property tests exercise the 2027-03-14 spring-forward and 2027-11-07 fall-back transitions in `America/Los_Angeles` (Req 25.5), reusing the existing `LocalDateConverter` test pattern.
- **Publication timing tests (Properties 37 and 38):** `FakeTimeProvider` (already referenced) drives the Publisher and Scheduler with a `FakeMetaPlatform` for BOTH Facebook and Instagram at one second before, exactly at and one second after the planned instant, asserting no publishing call before and a publishing call at and after. Boundary tests also cover the Instagram container window (start inclusive, planned instant exclusive, and the 24-hour ceiling), Facebook never using container preparation, a job exactly at the late-start tolerance (starts) and one second beyond it (Held as MissedPost), and publishing disabled by default. A separate test puts the clock inside the Instagram container preparation window, runs the Scheduler, and asserts that the container is created, the Instagram job stays Scheduled, and the fake platform records no Facebook publishing call.
- **Event-aware stale tests (Properties 19, 35 and 39):** boundary tests at one second before, exactly at and one second after the event start for an Announcement (stale from the start, inclusive) and for a HappeningNow post (fresh from the start, inclusive), the exclusive end boundary for a HappeningNow post (stale exactly at it) and the inclusive end boundary for a Recap (fresh exactly at it), an event with no end time whose boundary is the next local midnight (including across a daylight saving change), advance approval of a HappeningNow post days ahead when its planned time is inside the window, rejection of a planned time outside its window, a Recap that is never stale after its end boundary, a HappeningNow Instagram container prepared before the event start that is not blocked, a restock post that goes stale on availability age only, event detail edits (name, dates, hours, timezone, venue, address) invalidating the approval through `SocialFactsComparer`, and a stale-but-inside-tolerance job that is blocked.
- **Lease and fencing tests (Properties 30, 40 and 41):** test files in `tests/UnitTests/Marketing/Publishing`: `LeaseTakeoverPropertyTests.cs` holds Property 40, and `FencingPropertyTests.cs` holds the policy part of Property 41 (the `FencingPolicy.Accept` decision, including that matching uninitialised values are rejected); `FencingPolicyTests.cs` holds the example tests. The store interleaving part of Property 41 is covered by the fake-store test below and by the real SQL Server tests. A fake gateway that can hold a call open, a fake clock and a fake job store. Test 1: the original worker is running when the lease expires and the fake platform has already accepted the post; a second worker takes over; the attempt becomes `PublishingOutcomeUnknown`, the reconciler finds the existing post, the original worker's later write is rejected, and the platform holds one post. Test 2: the same with the remote request still outstanding and unaccepted. Test 3: a lease that expires before any publish call lets the second worker re-run safely. Test 4: container creation outstanding only, the second worker reads the container status first. Real SQL Server tests cover the conditional-update fencing under concurrent callers.
- **Certificate and recovery tests (Properties 5, 32 and 44):** a test certificate is generated in the test (fake credentials only), the vault runs against a temporary key-ring directory, and the tests cover restart persistence, certificate rotation with and without the previous certificate listed, and the recovery cycle: back up both parts, wipe, restore both and decrypt, then restore only the key ring and only the certificate and assert fail-closed. Private-key ACL and the Windows store are covered by the Owner's clean-environment rehearsal (task 7.2), not by CI.
- **Unresolved failure and certificate warning tests:** `UnresolvedFailurePolicy` unit tests at one second before, exactly at and one second after the attention age (surfaced only when the age is strictly greater than the threshold), a retried or cancelled job not surfaced, and certificate warning tests at 60, 30 and 7 days with `FakeTimeProvider`.
- **Retention tests (Property 43):** pure purge-policy unit and property tests, including a Failed job that blocks the purge until cancelled or resolved; SQL Server integration tests for restrict-delete relationships, the `PreparedImages` and `PublishEvidence` triggers, the reference re-check inside the purge transaction, a purge that cannot delete the file, and evidence surviving a purge.
- **Real Meta adapters (Owner-gated):** tested only with an `HttpMessageHandler` fake that returns canned documented response shapes. They never run against Meta without an Owner authorization, which is separate from the build.
- **Repository scan test:** fails the build if a token-like string or `client_secret=` literal appears in source, config or fixtures.
- **Coverage of G1 conditions:** the traceability table in requirements.md maps each condition to criteria, and each criterion maps to a property, example or integration test above.

### Live checks (all Owner-gated, none in G2 implementation tasks)

| Activity | Gate |
|---|---|
| Add `business_management` to a check token and run discovery (strategy 1) | Owner authorization before the permission request and the call |
| Business `owned_pages` and `client_pages` reads, Page token acquisition for the configured Page ID | Owner authorization |
| First diagnostic run | Owner authorization, `DiagnosticEnabled` on for the stated run |
| Longer-lived token exchange (G1 step 7) and read verification (task 7.6) | Owner authorization before the app secret is handled. Verifies token exchange and READ access only; it does not show that any token type is accepted for publishing, which stays UNRESOLVED until a separately authorized controlled test (G3) |
| Store the first real token | Owner authorization, the dedicated Data Protection certificate in place (D5), and a recorded clean-environment recovery rehearsal of the Key_Recovery_Set with fake credentials (task 7.2) |
| Public delivery route on the production host | Owner approval of the security change |
| Facebook upload to resolve photo limits, Instagram controlled publish, visibility test | G3, Owner authorization per test. Not part of G2 |

### Out of scope for G2

Reels, carousels, video, Stories, engagement management, ads access, analytics, and any live publishing or Live mode change. Master spec update of G2 is made only after the Owner accepts the result of these tasks.

## Implementation increments

No single implementation pull request may cover all of G2. G2 is delivered as seven increments, G2-A to G2-G, and most increments are several pull requests. Each pull request is reviewable on its own, merges with the build and tests green, enables nothing at runtime (both flags stay false) and makes no Meta call. G2-G is Owner-gated and is never executed automatically.

### What the merged Social Content Planner already provides (reused, not rebuilt)

The planner is merged on `main`. G2 adds a `Publishing` sub-namespace beside it and touches planner code only at the seams listed here.

| Reused item | Location | Reused by | How it is reused |
|---|---|---|---|
| `SocialDraft` (captions, ordered photos, per-channel status, `FactsSnapshot`, `RowVersion`) | `src/PenguinPlank.Domain/Marketing/SocialDraft.cs` | A, D | Read through `ISocialDraftStore`. No column is added to `SocialDraft`; `PostIntent` lives in the approval snapshot (D13). |
| `SocialPublicFacts`, `SocialFactsComparer`, `SocialWarningCode` | `src/PenguinPlank.Domain/Marketing/SocialFactsComparer.cs`, `SocialPublicFacts.cs` | A, D | The closed fact allowlist and the comparison. Invalidation triggers are derived from the comparer's warning codes; nothing is compared a second time. |
| `SocialStatusPolicy` | `src/PenguinPlank.Domain/Marketing/SocialStatusPolicy.cs` | D | `PlannerStatusBridge` records Published and the https post URL through it. |
| `SocialTemplate`, `SocialSourceType` | `src/PenguinPlank.Domain/Marketing` | A | `PostIntentMapper` reads them. The planner already ties an Event source to `MarketAnnouncement`. No template is added. |
| `SocialAvailabilityService` and `SocialPlannerOptions.StockFreshnessHours` (24, 1 to 168) | `src/PenguinPlank.Application/Marketing` | A, D | The availability staleness window for `StaleContentPolicy` and the restock stale rule. |
| `ISocialPhotoStore`, `LocalSocialPhotoStore`, `ISocialLibraryPhotoReader` | `src/PenguinPlank.Application/Marketing`, `Infrastructure/Marketing` | B, C | Source photos are read only through them. `LocalPreparedImageStore` copies the private random-key folder pattern. |
| `SocialEventZone` (event zone, then business zone, then UTC) | `src/PenguinPlank.Infrastructure/Marketing/SocialEventZone.cs` (internal) | D | Its lookup is extracted into a small public pure function and `SocialEventZone` calls it, so event instants are resolved by one rule. |
| `LocalDateConverter` and `BusinessTimeZoneId` | `src/PenguinPlank.Domain/Common/LocalDateConverter.cs` | A | `SchedulingZoneResolver` follows its `TimeZoneInfo` approach. |
| Idempotency pipeline (`IdempotencyPipeline`, `IIdempotencyStore`, `EfIdempotencyStore`) | `src/PenguinPlank.Application/Idempotency`, `Infrastructure/Idempotency` | D, F | Approve, withdraw, retry, resolve and disconnect use it. |
| `OwnerOnly` endpoint pattern, `RateLimitingOptions.CostlyPolicyName`, `ErrorCodeHttpMapping`, `Result`, `ErrorCode` | `src/PenguinPlank.Api/Endpoints/SocialDraftEndpoints.cs`, `Api/Errors`, `Domain/Common` | A, F | Same route-group shape; the six new error codes extend the existing mapping. |
| `SyncErrorRedactor`, hosted-service pattern (`IntegrationWorkerHostedService`, `ImportPreviewRetentionHostedService`), restrict-delete and audit-interceptor conventions, `VersionedEntity` | Application, Api, Infrastructure | A, B, F | `PublishingRedactor` extends the redactor; hosted services copy the pattern; entities follow the conventions. |
| Web: `OwnerOnly` wrapper, `ApiRequestSender`, `SocialDraftEditor`, `ChannelCard`, `DraftWarnings` | `src/PenguinPlank.Web` | F | The approval panel is added to the editor; the typed client reuses the sender. |
| Test tooling: CsCheck 4.9.1, `Microsoft.Extensions.TimeProvider.Testing` (`FakeTimeProvider`), `AcceptanceApiFactory`, existing `*PropertyTests.cs` layout | `tests/UnitTests`, `tests/IntegrationTests` | All | No new test package. |
| Manual export path | planner | F | Unchanged and always visible. |

New in G2: everything under `Domain.Marketing.Publishing`, `Application.Marketing.Publishing` and `Infrastructure.Marketing.Publishing`; the migration `AddSocialPublishing`; the six `ErrorCode` members; the Owner-only publishing endpoints and the delivery route; the Web publishing screens; and the Owner-gated Meta adapters.

### Increment map

| Increment | Name | PR sequence | Depends on | Exit criteria |
|---|---|---|---|---|
| G2-A | Domain models, policies and error codes | A1 foundation (the first PR); A2 approval, media and options policies; A3 execution and safety policies | None (A1); A1 (A2, A3) | All pure policies and their property tests pass without a database, host or network; the six error codes are mapped and pinned. |
| G2-B | Persistence and credential protection | B1 ports, in-memory fakes; B2 entities, migration, triggers; B3 EF stores; B4 certificate-protected token vault, prepared-image store, secret source and recovery tests | G2-A | Migration and stores pass real SQL Server tests; vault round trip, rotation, fail-closed and the automated recovery cycle pass with fake credentials. |
| G2-C | Image preparation and preview | C1 transformer port, fake, preview and confirm service; C2 SkiaSharp adapter after the package gate | G2-A (image policies), G2-B (prepared-image store) | The Owner can preview and confirm a remediation with a fake transformer; the real adapter passes fixture tests on Windows and CI; no default transformation exists. |
| G2-D | Scheduling, approval and duplicate prevention | D1 gateway ports and `FakeMetaPlatform`; D2 approval, planner bridge and invalidation hook; D3 publisher and reconciler; D4 scheduler, lease takeover, delivery and purge | G2-A, G2-B, G2-C | Properties 1, 16, 18, 21 to 23, 26, 29, 30, 34 to 36, 38 to 41 and 43 pass; no early publication; no duplicate post under lease expiry. |
| G2-E | Platform integrations using fakes | E1 connect, token and Page ports, route policies and fakes; E2 connection and token monitor; E3 discovery, diagnostic and fail-closed adapters | G2-A, G2-B | All connect, monitor, discovery and diagnostic behavior passes against fakes; default adapters fail closed with no network. |
| G2-F | UI, diagnostics and recovery | F1 contracts, endpoints and composition; F2 client and connection page; F3 approval panel, image preview and history; F4 documentation and recovery runbook | G2-D, G2-E | Owner-only routes and screens work end to end against fakes; manual export always visible; recovery documentation covers both parts of the Key_Recovery_Set and a clean-environment rehearsal is ready to run. |
| G2-G | Separately authorized live integration work | One task per authorization (7.1 to 7.7), never auto-executed | G2-F, plus the named Owner authorization per task | Each task records its Owner authorization; no content type is enabled without its controlled test (G3). |

### G2-A: Domain models, policies and error codes

- **PR scope.** A1 is the first PR (defined below). A2 adds `SocialPublishingOptions`, `PublishingRedactor`, `GatewayFailureScrubber`, approval content, hasher, snapshot, fingerprint, invalidation policy, readiness, `PostIntentMapper`, `StaleContentPolicy`, and the image and remediation policies. A3 adds the status machine, retry policy, reconciliation matcher, `AttemptTakeoverPolicy`, `FencingPolicy`, token, quota, delivery, permission, Page task and enabling policies, `SchedulingZoneResolver`, `PreparedImagePurgePolicy` and `PublishEvidence`.
- **Reused.** `SocialPublicFacts`, `SocialFactsComparer`, `SocialTemplate`, `SocialSourceType`, `SocialPlannerOptions.StockFreshnessHours`, `LocalDateConverter`, `SyncErrorRedactor`, `ErrorCode`, `ErrorCodeHttpMapping`, `Result`.
- **New.** Everything in the Domain `Publishing` namespace, the options type and the six error codes.
- **Dependencies.** A1 none. A2 and A3 depend on A1 only and can run in parallel.
- **Exit criteria.** Pure unit and property tests pass; no EF, ASP.NET Core, file or network reference in the Domain project; the pinning test is green.

### G2-B: Persistence and credential protection

- **PR scope.** Four PRs as listed in the map. B2 is one migration (`AddSocialPublishing`, not applied to any database by the PR) with its triggers; B3 is the EF stores; B4 is the vault and recovery tests.
- **Reused.** `VersionedEntity`, audit interceptor and restrict-delete conventions, the `LocalSocialPhotoStore` pattern, the existing Data Protection registration (left untouched; the vault builds its own provider).
- **New.** Store ports and fakes, seven tables plus `PublishEvidence`, `DataProtectionTokenVault`, certificate loader, `LocalPreparedImageStore`, `ISecretSource`.
- **Dependencies.** G2-A.
- **Exit criteria.** Real SQL Server tests for indexes, triggers, fencing under concurrent callers (including rejection of uninitialised values), restrict-delete relationships and the approval lifecycle invariant (an Approved approval always has a job: a database constraint or a transaction test, Requirement 28.12), plus the stored nullable `RemotePostUrl` (Owner decision D1); vault tests for round trip, restart, rotation, fail-closed and the recovery cycle, all with fake credentials and a generated test certificate.

### G2-C: Image preparation and preview

- **PR scope.** C1 (service and fake) and C2 (SkiaSharp adapter, after the package gate in task 3.2; the only PR in G2 that adds a package).
- **Reused.** `ISocialPhotoStore`, `ISocialLibraryPhotoReader`, the image policies from G2-A, `IPreparedImageStore` from G2-B.
- **New.** `IImageTransformer`, `MediaPreparationService` (preview and confirm), the transformer adapter.
- **Dependencies.** G2-A, G2-B.
- **Exit criteria.** Nothing is stored before confirmation; no default crop or pad; deterministic output; fixture tests on Windows and `ubuntu-latest`.

### G2-D: Scheduling, approval and duplicate prevention

- **PR scope.** Four PRs as listed in the map. D2 is the only PR that edits planner code (one call-out in `SocialDraftService` after saves, plus the extraction of the event-zone lookup).
- **Reused.** Planner draft store and status policy, idempotency pipeline, facts comparer, event-zone lookup, `StockFreshnessHours`.
- **New.** Gateway ports and `FakeMetaPlatform`, `ApprovalService`, `PlannerStatusBridge`, `MediaDeliveryService`, `PublisherService`, `ReconcilerService`, `SchedulerService`, `PreparedImagePurgeService`.
- **Dependencies.** G2-A, G2-B, G2-C.
- **Exit criteria.** A transaction test proves that `ApprovalService.ApproveAsync` writes the approval, the `PublishEvidence` row and the job together or not at all (the lifecycle invariant the purge policy relies on, Requirement 28.12). The timing, stale, lease, fencing, duplicate-post and purge properties pass against fakes with `FakeTimeProvider`; existing planner tests are unchanged and green.

### G2-E: Platform integrations using fakes

- **PR scope.** Three PRs as listed in the map. May run in parallel with G2-C and G2-D.
- **Reused.** `PublishingRedactor`, `PageTaskPolicy`, `PermissionSetEvaluator`, vault and connection store.
- **New.** Connect, token, Page ports, route policies, fakes, `ConnectionService`, `TokenMonitorService`, `PageDiscoveryService`, `DiagnosticService`, fail-closed adapters.
- **Dependencies.** G2-A, G2-B.
- **Exit criteria.** Properties 3, 9, 11 and 12 pass; the default registration contains only fail-closed adapters.

### G2-F: UI, diagnostics and recovery

- **PR scope.** Four PRs as listed in the map.
- **Reused.** Owner-only route pattern, rate limiting, `ApiRequestSender`, `SocialDraftEditor`, hosted-service pattern.
- **New.** Contracts, endpoints, composition wiring, hosted services (scheduler and purge), typed client, connection page, approval panel with image remediation and intent selection, history page, the unresolved-failure attention surface (`UnresolvedFailurePolicy`, task 6.13), `docs/social-publishing.md`, runbook pointer.
- **Dependencies.** G2-D, G2-E.
- **Exit criteria.** Auth matrix passes on every route; bUnit and one Playwright flow pass against fakes; documentation states that recovery needs both the key-ring files and the certificate with its private key.

### G2-G: Separately authorized live integration work

- **PR scope.** One task per Owner authorization. Nothing here starts without the named authorization recorded outside the code, and none enables publishing, changes Live mode, posts, uploads or schedules at Meta.
- **Dependencies.** G2-F, and for task 7.3 the recorded recovery rehearsal of task 7.2.
- **Exit criteria.** Per task, as in the task list.

### First pull request: G2-A1

G2-A1 is the smallest independently testable PR: pure Domain policies, the six error codes, the API mapping and a pinning regression test. It has no dependency on infrastructure.

**New or changed production files**

| Path | Change |
|---|---|
| `src/PenguinPlank.Domain/Common/ErrorCode.cs` | Append `PublishingDisabled = 32`, `ConnectionNotActive = 33`, `ApprovalInvalidated = 34`, `QuotaExhausted = 35`, `PlatformRejected = 36`, `ReconciliationRequired = 37`, each with an XML doc comment. No existing value changes. |
| `src/PenguinPlank.Api/Errors/ErrorCodeHttpMapping.cs` | Six new cases using the HTTP statuses in the error code table (409, 409, 409, 429, 422, 409). |
| `src/PenguinPlank.Domain/Marketing/Publishing/PublishingPlatform.cs`, `PublishContentType.cs`, `ApprovalState.cs`, `PublishStatus.cs`, `ConnectionState.cs`, `PostIntent.cs` | New enums. `PublishContentType` has only `SinglePhoto`. |
| `src/PenguinPlank.Domain/Marketing/Publishing/PublishingFlags.cs`, `PublishingGatePolicy.cs` | New. The gate allows publishing only when `PublishingEnabled` is true and names the disabled option otherwise. No Meta app mode logic. |
| `src/PenguinPlank.Domain/Marketing/Publishing/PublicationEligibilityPolicy.cs` | New. Eligible only when `now >= plannedUtc`, both platforms. |
| `src/PenguinPlank.Domain/Marketing/Publishing/ContainerPreparationPolicy.cs`, `ScheduleWindowPolicy.cs` | New. Instagram-only container window (at most 24 hours ahead) and the single-tolerance `IsLate`. |

**Tests (all in `tests/UnitTests`, no database, host or network)**

| Path | Content |
|---|---|
| `Errors/ErrorCodeHttpMappingTests.cs` | Six new `InlineData` rows; the existing no-gaps and unique-code tests cover the new members. |
| `Errors/ErrorCodePinningTests.cs` (new) | Pins the numeric value, HTTP status and `nameof` string of every pre-existing member (1 to 31) in one table, written against the unchanged enum first so it proves the change alters no existing contract. |
| `Marketing/Publishing/PublishingGatePolicyTests.cs` | Publishing disabled by default (both flags default to false, so the gate denies a default `PublishingFlags`), and the denial naming the option. |
| `Marketing/Publishing/PublicationEligibilityPolicyTests.cs` | One second before (not eligible), exactly at (eligible) and one second after (eligible) the planned instant, for Facebook and Instagram. |
| `Marketing/Publishing/ContainerPreparationPolicyTests.cs` | Instagram container preparation boundaries: one second before the window start (not eligible), exactly at the window start (eligible, inclusive), one second before the planned instant (eligible), exactly at the planned instant (not eligible, exclusive), the 24-hour ceiling; Facebook never uses container preparation (`NotApplicable` at every one of those instants); and an inside-the-window case where publication eligibility is still false. |
| `Marketing/Publishing/ScheduleWindowPolicyTests.cs` (new) | Exactly at the late-start tolerance (not late, so the job starts) and immediately beyond it (one second past: late, so the job is Held as MissedPost by the scheduler), including a zero tolerance. |
| `Marketing/Publishing/PublicationEligibilityPropertyTests.cs`, `ScheduleWindowPropertyTests.cs` (new, CsCheck 4.9.1, at least 100 iterations) | Property 37 and Property 25. These two property tests are MANDATORY in A1 (tasks 1.4 and 1.5), tagged `Feature: social-publishing-g2, Property N: <title>`. |

**Explicitly excluded.** `SocialPublishingOptions`, the redactor, approval and image policies, the status machine, any Application port, any EF entity or migration, any hosted service, endpoint, DTO, Web code, any package, and any change to planner files.

**Review checklist**

- The enum numeric values 32 to 37 are appended; the pinning test passes on the unchanged enum and still passes after the change.
- `ErrorCodeHttpMapping` has no `default` branch and the no-gaps test passes; HTTP statuses match the error code table.
- The Domain project has no new project or package reference and no `HttpContext`, EF Core, file or network type.
- No policy reads `DateTime.UtcNow` or `TimeProvider`; time is a parameter.
- `PublicationEligibilityPolicy` has no container or lead-window input, and `ContainerPreparationPolicy` returns `NotApplicable` for Facebook.
- `PublishContentType` contains only `SinglePhoto`; `PostIntent` contains exactly Announcement, HappeningNow and Recap.
- The boundary tests listed above exist and pass (one second before, exactly at and one second after the planned instant; container window start inclusive and planned instant exclusive; Facebook never container-prepared; exactly at and immediately beyond the late-start tolerance; publishing disabled by default), and the Property 37 and Property 25 tests are present and not optional.
- `ScheduleWindowPolicy.IsLate` is strictly greater than the tolerance, `PublicationEligibilityPolicy` is inclusive at the planned instant, and `ContainerPreparationPolicy` is exclusive at the planned instant.
- Names follow the coding standards (PascalCase, XML docs on public API, file-scoped namespaces, Allman braces) and `dotnet format --verify-no-changes`, build and the relevant tests were run and reported.
- The PR does not set either flag, register a service or touch `appsettings`.

## Decisions

Recorded by the Owner on 2026-12-13. Each earlier open item is now decided unless it appears under "Remaining open items". Decisions 14 to 21 are the Owner decisions D1 to D8 of 2026-12-14 on the G2-B persistence plan (`docs/social-publishing-persistence.md`). Decisions 1 to 7 are the first Owner review; decisions 8 to 13 are the follow-up Owner review of the same date and settle the open items that remained after the first.

| # | Decision | Date | Where it is reflected |
|---|---|---|---|
| 1 | Key protection is `ProtectKeysWithCertificate` with a DEDICATED Windows certificate for Data Protection. The HTTPS/TLS certificate is never reused. Private-key access is limited to the application service identity and authorized recovery administrators. | 2026-12-13 | D5, "Key protection mechanism", Req 4.3, 4.4, 4.16 to 4.22, tasks 2.4, 6.10, 7.2, 7.3 |
| 2 | The missed-post grace is 30 minutes, configurable, held in the single option `SocialPublishing:LateStartToleranceMinutes` that also governs late start. Stale-content checks always take precedence over it. | 2026-12-13 | D17, "Scheduling, timezone, missed posts and stale content", Req 14.5, 25.6 to 25.8, Properties 34 and 39 |
| 3 | The Instagram API with Facebook Login route stays PROVISIONAL until Page discovery and the publishing-token requirements are resolved. | 2026-12-13 | D1, Req 3.13, 6.10, 22.1 |
| 4 | Redacted audit history is retained indefinitely by default. Prepared images are retained 30 days after terminal publication or cancellation (configurable) and are never purged while referenced. Original photographs are preserved independently. Evidence survives prepared-image cleanup. | 2026-12-13 | D15, Data Models, Req 18.6, 28.1 to 28.9, Property 43 |
| 5 | Facebook scheduling is application-side for G2 and G3. Native Facebook scheduling is a future enhancement and has no seam in the MVP. | 2026-12-13 | D3, Req 14.2, 24.5 |
| 6 | No automatic cropping and no preselected transformation. The Owner chooses crop with preview, padding with a selected colour, or a replacement photograph, and confirms the final result before a prepared image is stored. | 2026-12-13 | D14, Req 10.4, 10.10 to 10.13, 12.14, Properties 13, 14 and 42 |
| 7 | The key ring and its certificate are backed up to a dedicated encrypted off-host location, separate from routine database and media backups. Recovery credentials are stored separately. Recovery is documented and tested on a clean environment with fake credentials before any real token is stored. | 2026-12-13 | "Backup, recovery and host migration", Req 4.10, 4.19 to 4.22, tasks 2.9, 7.2, 7.3 |
| 8 | Certificate: RSA 3072, three-year validity, dedicated Data Protection certificate. Expiry warnings at 60, 30 and 7 days (replacing the earlier single 60-day warning). Old decryption certificates are preserved for as long as existing protected data requires them. | 2026-12-13 | "Certificate lifecycle", options and configuration example (`CertificateExpiryWarningDays` `[60, 30, 7]`), Req 4.16, 4.18, tasks 1.7, 2.4, 5.3, 6.5, 6.10 |
| 9 | Backup: separate encrypted off-host storage; daily check for changes; backup after key generation, rotation, certificate replacement and before host migration; BOTH key-ring files and the certificate with private key are backed up. The Owner keeps the PFX password in a password manager separate from the backup. The actual destination is configured before production deployment (an open configuration item, not a design blocker). | 2026-12-13 | "Backup, recovery and host migration", Req 4.21, Glossary Recovery_Credential, tasks 6.10, 7.2, 7.3 |
| 10 | Event assumptions: a missing event end uses the NEXT LOCAL MIDNIGHT in the event's timezone as the EXCLUSIVE end boundary. Announcement is valid before event start (start exclusive). HappeningNow is valid from event start inclusive until event end exclusive. Recap is valid at or after event end (inclusive). The planned time is validated at approval and the actual time immediately before publication; advance approval of correctly scheduled posts is allowed. | 2026-12-13 | D13, "Scheduling, timezone, missed posts and stale content", Req 27.1 to 27.11, Glossary, Properties 19 and 35, tasks 1.9, 1.10, 4.2, 4.27 |
| 11 | A Failed job is non-terminal for image retention until the Owner explicitly cancels or resolves it. An unresolved failure older than seven days (configurable, `UnresolvedFailureAttentionDays`) is surfaced for Owner attention. | 2026-12-13 | D15, Req 28.2, 28.10, `UnresolvedFailurePolicy`, tasks 1.7, 1.24, 6.13 |
| 12 | Aspect-preserving resizing and JPEG re-encoding are not composition changes. No automatic cropping or padding. The approved preview represents the FINAL prepared publication image; its bytes and checksum are bound into the approval snapshot and verified before publish. | 2026-12-13 | D14, "Media preparation and hosting", Req 10.13, 15.1, Property 42, tasks 3.1, 3.5, 4.6 |
| 13 | Instagram: Facebook Login stays provisional. Publishing-token compatibility stays unresolved until separately authorized verification. | 2026-12-13 | D1, Req 3.13, 22.1, task 7.6 |
| 14 | G2-B decision D1: the actual remote post URL is stored in a nullable `PublishJobs.RemotePostUrl`, never assumed reconstructible from the post id, kept independently of prepared-image retention. | 2026-12-14 | Data Models (`PublishJobs`), Req 12.15, task 2.2 |
| 15 | G2-B decision D2: the design data model and traceability are aligned with the merged Domain types (attempt `Destination`, job `TerminalAtUtc`, evidence `ApprovedContentHash`, `RemotePublicationId` and `ImageMimeType`, `ApprovedAtUtc`, `IsCurrent`, `TokenInvalidatedAtUtc`, `InstagramAccountTypeConfirmedAtUtc`; `ClaimId` dropped). | 2026-12-14 | Data Models, Req 12.15, tasks 2.2 and 2.3 |
| 16 | G2-B decision D3: the approval and job invariant is enforced in the database and by tests; one transaction inserts the Pending approval, the job and the evidence row, then moves the approval to Approved; the required job is never deleted or reassigned. | 2026-12-14 | Data Models (`PublishApprovals`), `IPublishingApprovalStore.ApproveAsync`, Req 28.11, 28.12, tasks 2.1 to 2.3 |
| 17 | G2-B decision D4: string enums with named check constraints, Infrastructure `Stored*` persistence entities, bounded lengths, explicit conversions and constraints; renaming an enum member is a data migration. | 2026-12-14 | Data Models, task 2.2 |
| 18 | G2-B decision D5: an optional least-privilege permission script, reviewed separately, never applied automatically. | 2026-12-14 | Data Models, task 2.2 |
| 19 | G2-B decision D6: the `Microsoft.AspNetCore.DataProtection` package is added only in G2-B4 after its transitive dependencies are checked. | 2026-12-14 | Key protection mechanism, task 2.4 |
| 20 | G2-B decision D7: explicit first-time vault initialisation; an existing installation with missing or unreadable keys fails closed; an initialisation marker alone never permits silent replacement of a missing key ring; recovery cases are tested with fake credentials. | 2026-12-14 | `ITokenVault`, Req 4.13, 4.22, tasks 2.1, 2.4, 2.7 and 2.9 |
| 21 | G2-B decision D8: the key ring location is configurable, in a dedicated directory outside the FileStore root, source control, deployment directories and media backups (suggested `C:\ProgramData\PenguinPlank\DataProtection\SocialPublishing`), validated at startup. | 2026-12-14 | Key protection mechanism, Req 4.1, 4.21, task 2.4 |

## Remaining open items

None of these blocks G2-A1 or the design. Each is needed before the increment or task named.

| Item | Why it is open | Needed before |
|---|---|---|
| Final Instagram route (Facebook Login or Instagram Login) | Decisions 3 and 13 keep Facebook Login provisional until the Page link and publishing-token questions are resolved by Owner-authorized evidence. | Task 7.4 outcome and G3 |
| Publishing-token compatibility | UNRESOLVED (decision 13). Task 7.6 verifies token exchange and read access only. Only separately authorized verification, a controlled publish test (G3), can show which token type publishing accepts. | G3 |
| Facebook photo limits | Unresolved until the documentation re-read (task 6.12) or a G3 upload. | G3 |
| The actual off-host encrypted backup destination | Decision 9 fixes the design, cadence and Recovery_Credential custody; the Owner has not yet named the destination. It is a configuration item and does not block the design. | Configured before production deployment (confirmed in task 7.3) |
