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
| D1 | Instagram route: Instagram API with Facebook Login (host `graph.facebook.com`), provisional, isolated in a `MetaRoutePolicy` object. | G1 decision record. One Meta app, one login, serves both platforms, and the Page link was observed. | Instagram Login route (refreshable tokens, no Page link). A second `MetaRoutePolicy` implementation switches it with no Domain or Application change. Final choice after Page discovery and the token-type test (Req 6.10, 22.1). |
| D2 | MVP content type is a single photo only, held in a `PublishContentType` enum with one enabled value. | Req 24. Reels, carousels, video and Stories stay future features. | Add enum values and gates per content type, each after an Owner-approved controlled test. |
| D3 | Scheduling is application-side for both platforms. | One path, one cancel and edit behavior, the approved snapshot is the only thing sent, and Meta documents no native Instagram scheduling. Facebook native scheduling needs a second reconciliation read (scheduled posts) and was not verified in development mode. | `IFacebookGateway` has a `PublishPhotoAsync` request with an optional scheduled time (unused in the MVP), so native Facebook scheduling can be added later without changing Domain. Costs: the post depends on the app running at the slot, mitigated by late-start tolerance and Held jobs. |
| D4 | Facebook media is uploaded as file bytes by the application (no public URL). Instagram media uses a time-limited public Delivery_URL. | The Page photos endpoint accepts a file attachment. Instagram has no local image upload (G1). Public exposure is limited to Instagram. | If a controlled upload shows Facebook rejects an attachment or requires a URL, Facebook can use the same Delivery_URL (Req 11 already supports it). |
| D5 | Token store: application-layer encrypted storage in a `MetaConnections` row. Ciphertext comes from ASP.NET Core Data Protection with a dedicated purpose string (`"PenguinPlank.SocialPublishing.MetaTokens.v1"`). The key ring is persisted to a protected directory outside the database and outside source control (for example `D:\PenguinPlank\keys\social-publishing`, parallel to the existing `FileStore:RootPath` convention), with a stable Data Protection application name so the ring survives restarts and redeploys. The directory's ACL grants access only to the service account that runs the API. Hidden behind `ITokenVault`. | The app already registers Data Protection (`ServiceCollectionExtensions.AddDataProtection()` for Identity tokens); this adds a second, dedicated key ring rather than sharing Identity's, so revoking or rotating Meta-token keys cannot affect login tokens. Ciphertext in the database with the key held elsewhere meets Req 4.1 to 4.4. A database backup alone does not reveal tokens. | See "Key protection mechanism" below for the DPAPI vs DPAPI-NG vs certificate choice, listed as an open decision. Environment variables or a host secret store fit behind `ITokenVault` unchanged if the Owner prefers them later. |
| D6 | Page token acquisition uses the configured Page ID and an ordered strategy list. The production route never depends on `me/accounts`. | G1 open item: `me/accounts` returned empty. Req 6. | If the investigation finds a confirmed cause, the strategy order is reordered by configuration. |
| D7 | Duplicate prevention is a state machine plus a database claim with a lease that expires. An uncertain publish becomes `PublishingOutcomeUnknown`, never `Failed`. The remote ID is stored in its own committed write before anything else, and the attempt record is written before the content-creating call, so a crash after the call still leaves a durable trace of the attempt. | G1 "Duplicate-post risk on retry". Meta documents no idempotency key. This design treats "Meta published successfully but the application timed out before confirmation" as the central risk: every uncertain outcome becomes `PublishingOutcomeUnknown` and is never auto-retried as a content-creating call (Req 17.2, 17.3, 17.10). | None. This is the safe default. |
| D8 | New `ErrorCode` members are appended after the existing `OrderItemInProduction = 31` (not renumbered): see the error code table below. | The existing codes do not express these distinct business failures with distinct recovery actions. Appending is additive and preserves every existing numeric value. The ProblemDetails mapping and a pinning regression test for existing values are updated in the same task. | Reuse `Validation` with a message prefix. Rejected because callers could not branch on it in tests, and recovery differs per failure. |
| D9 | Immutability of approval snapshots and append-only audit rows is enforced twice: no update method in code, and SQL triggers that reject UPDATE and DELETE on the protected columns (the repo already uses ledger triggers). | Req 12.3, 18.3. | None. |
| D10 | Scheduling resolves an Owner-entered local date/time plus the `Scheduling_Zone` IANA id to a UTC instant using `TimeZoneInfo`, the same pattern `LocalDateConverter.ToStoredInstant` already uses (`src/PenguinPlank.Domain/Common/LocalDateConverter.cs`), which defines `BusinessTimeZoneId = "America/Los_Angeles"` and already resolves spring-forward and fall-back per `TimeZoneInfo` rules for Event and Market scheduling. | Reusing a tested converter keeps one DST policy in the codebase, and .NET 10's `TimeZoneInfo` reads OS/ICU tzdata, so Windows production and Linux CI resolve the same IANA id the same way. | A dedicated `SocialPublishing:SchedulingZone` option (default `America/Los_Angeles`) is bound separately from `BusinessTimeZoneId`, because a future multi-channel Owner could want a different scheduling zone than the storefront's business zone even though both default to the same value today. |
| D11 | Image processing uses SkiaSharp behind `IImageTransformer`, added only in the Owner-gated task 10.5 after the license, version, native-dependency and CI-compatibility check in that task passes. | Owner decision: SkiaSharp selected. MIT license, actively maintained, documented native-asset auto-inclusion for Windows, explicit Linux packages available for CI. See "Image processing package gate" below. | No image library (would force rejecting every non-ready source); a Windows-only imaging API (unsuitable because CI runs on `ubuntu-latest`); a different cross-platform library (not evaluated because SkiaSharp is the Owner's selection). |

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
| `ApprovalContent` (record) | Platform, caption, `PreparedImageRef` (id and SHA-256), planned time (UTC), source type and id, acknowledged warning codes. |
| `ApprovalContentHasher.Hash(ApprovalContent)` | Deterministic SHA-256 over a canonical, length-prefixed encoding. Equal content gives equal hash. Any single field change gives a different hash. |
| `ApprovalSnapshot` | `ApprovalContent` + `ContentHash` + approval metadata. No mutator. Constructed only by `ApprovalSnapshot.Create`, which computes the hash. |
| `InvalidationFingerprint` (record) | The values of the draft and facts that the approval depends on: the platform's caption, ordered photo ids with checksums, planned date, channel, `SocialPublicFacts` (the closed allowlist), source-exists flag. |
| `ApprovalInvalidationPolicy.Evaluate(ApprovalState state, InvalidationFingerprint approved, InvalidationFingerprint current)` | Returns `Valid` or `Invalidated(trigger)` where trigger is one of CaptionEdited, PhotosChanged, PlannedDateChanged, ChannelChanged, AvailabilityChanged, EventDetailsChanged, ProductDetailsChanged, StageChanged, SourceMissing. A state of Invalidated, Withdrawn or a published job is returned unchanged. Pure. |
| `PublishStatusMachine.Apply(PublishStatus current, PublishEvent evt)` | Returns `Result<PublishStatus>`. The allowed transition table is below. Any other pair returns `IllegalStateTransition`. |
| `PublishRetryPolicy.Decide(IReadOnlyList<PublishAttemptRecord> attempts, AttemptOutcome last, int maxAttempts)` | Returns `RetryDecision`: `RetryNow(backoff step)`, `Reconcile`, `GiveUp`, `AlreadyPublished`. A retry of a content-creating call is only `RetryNow` when the last outcome is `NoRemoteIdReturned` for container creation or a pre-send failure. Any outcome where Meta may have accepted the call decides `Reconcile`. |
| `ReconciliationMatcher.Match(ApprovalSnapshot, PublishAttemptRecord, IReadOnlyList<RemotePost>)` | Returns `Matched(remoteId, url)`, `NoMatch` or `Ambiguous`. Match by stored remote ID first, otherwise by caption hash within the attempt time window. Two candidates is `Ambiguous`. |
| `InstagramImagePolicy.Check(ImageFacts facts, InstagramImageLimits limits)` | Checks format (standard JPEG, not MPO or JPS), size at most 8 MB, width 320 to 1440 and aspect ratio 4:5 to 1.91:1. Returns the list of violated limits. `PlanTransform(ImageFacts, limits)` returns the target width and crop box that satisfies the limits, or a rejection. The numbers are values of `InstagramImageLimits`, bound from options with the G1 defaults. |
| `FacebookImagePolicy.Check(ImageFacts, FacebookImageLimits)` | Applies the configured limits. Each limit is nullable; a null limit is "unverified" and the result carries `Unverified` notes. |
| `TokenExpiryPolicy.Evaluate(DateTimeOffset? expiresAtUtc, bool lastValidityKnownInvalid, DateTimeOffset now, TimeSpan warningWindow)` | Returns `Active`, `ActiveWarning(daysLeft)` or `NeedsRenewal`. Meta data-access expiry is a separate input that is not used for this decision. |
| `ScheduleWindowPolicy` | `ContainerCreateAt(plannedUtc, leadWindow)`, `IsLate(now, plannedUtc, tolerance)`, `CanCreateContainer(now, plannedUtc, leadWindow)`. Container creation is never earlier than 24 hours before the planned publish and never earlier than the lead window. |
| `PublishQuotaPolicy.Evaluate(int quotaUsage, int quotaTotal, DateTimeOffset resetsAtUtc)` | Returns `Available(remaining)` or `Exhausted(resetsAtUtc)`. No constant 50 or 100. |
| `DeliveryUrlPolicy` | `ExpiresAt(issuedAt, window)`, `IsServable(link, now)`. |
| `PublishingRedactor` | Extends the behavior of `SyncErrorRedactor`: removes `access_token`, `input_token`, `fb_exchange_token`, `client_secret` and `code` query values, bearer values, strings starting `EAA` or `IG` followed by 20 or more characters, and any long opaque string; strips URLs down to scheme and host. Pure. |
| `ApprovalReadiness.Check(...)` | Pure pre-approval check: one chosen photo, caption non-empty and within platform caption length, planned time at least the lead time ahead, every current warning acknowledged. Returns a list of violations. |

#### Publish status transition table

| From | Event | To |
|---|---|---|
| Held | Resume (Owner confirmed, connection Active, planned time not passed) | Scheduled |
| Scheduled | Claim | Preparing |
| Scheduled | Hold (connection NeedsRenewal, quota, disabled flag) | Held |
| Scheduled | Cancel | Cancelled |
| Preparing | ContainerReady or UploadStarted | Publishing |
| Preparing | PermanentFailure | Failed |
| Preparing | Hold | Held |
| Preparing | Invalidated | Held |
| Publishing | RemoteIdConfirmed | Published |
| Publishing | PermanentFailure | Failed |
| Publishing | Uncertain (timeout or error after possible acceptance) | PublishingOutcomeUnknown |
| PublishingOutcomeUnknown | ReconcileMatched | Published |
| PublishingOutcomeUnknown | ReconcileNoMatch (read succeeded) | Scheduled (one repeat attempt) |
| PublishingOutcomeUnknown | OwnerResolvedPublished | Published |
| PublishingOutcomeUnknown | OwnerResolvedNotPublished | Cancelled |
| Failed | OwnerRetry (new attempt allowed by policy) | Scheduled |
| Failed | Cancel | Cancelled |
| Published, Cancelled | any | rejected |

`Invalidated` is an `ApprovalState`, not a `PublishStatus`. An invalidated approval holds its job, and the job cannot leave Held until a new approval replaces it, at which point the old job is Cancelled.

### Application (use cases and ports)

Every use case takes an `ActorContext` and returns `Result` or `Result<T>`. Every I/O method takes a `CancellationToken`.

| Item | Detail |
|---|---|
| `SocialPublishingOptions` | `PublishingEnabled` (false), `LiveModeApproved` (false), `DiagnosticEnabled` (false), `FacebookPageId`, `GraphApiVersion` (default `v27.0`, matches G1), `RoutePolicy` (FacebookLogin), `TokenWarningDays` (7, range 1 to 30), `MinimumLeadMinutes` (15, 10 to 1440), `ContainerLeadMinutes` (15, 5 to 360), `LateStartToleranceMinutes` (30, 0 to 360), `DeliveryWindowMinutes` (120, 10 to 1440), `MaxAttempts` (3, 1 to 10), `Backoff` (reuses `RetryBackoffOptions`), `InstagramLimits` (G1 defaults), `FacebookLimits` (nullable, unverified), `ClaimTimeoutMinutes` (10, 2 to 60), `SchedulerPollSeconds` (30, 5 to 300). `Validate()` returns `Result`; the composition root fails startup on failure. Secrets are not options: the app ID and app secret come from `ISecretSource` (see below). |
| `ISecretSource` | `GetAppSecretAsync(ct)`, `GetAppIdAsync(ct)`. The implementation reads host-protected configuration. Never an options property that is bound from `appsettings` committed to Git. |
| `MetaRoutePolicy` | Host, permission names (MVP set), token type, renewal approach. `FacebookLoginRoutePolicy` is provisional; `InstagramLoginRoutePolicy` is a candidate. |
| `IMetaConnectGateway` | `BuildAuthorizationUrl(state, redirectUri, scopes)`, `ExchangeCodeAsync(code, redirectUri, ct)`, `ExchangeForLongLivedAsync(shortLived, ct)`, `RefreshAsync(token, ct)` (Instagram Login route only). Returns `Result<TokenGrant>` where `TokenGrant` has the token value (never logged), type, expiry, granted scopes. |
| `IMetaTokenInspector` | `InspectAsync(token, ct)` returns `TokenFacts`: type, validity, expiry, data-access expiry, scopes, granular scope target counts. `GetGrantedPermissionsAsync(token, ct)`. |
| `IMetaPageGateway` | `LookupPageAsync(pageId, token, ct)`, `ListAccountsAsync(token, ct)`, `ListBusinessPagesAsync(businessId, token, ct)` (owned and client), `GetPageTokenAsync(pageId, token, ct)`, `GetPageTasksAsync(pageId, pageToken, ct)`, `GetLinkedInstagramAccountAsync(pageId, token, ct)`. Returns facts only, never raw responses. |
| `IFacebookGateway` | `PublishPhotoAsync(pageId, pageToken, FacebookPhotoRequest(bytes, caption, scheduledUtc?), ct)` returns `PublishReceipt` (remote post id, url) or a typed `PlatformFailure`. `ListRecentPostsAsync`, `ListScheduledPostsAsync` for reconciliation. |
| `IInstagramGateway` | `GetPublishingLimitAsync`, `CreateContainerAsync(igUserId, token, imageUrl, caption, ct)`, `GetContainerStatusAsync`, `PublishContainerAsync`, `ListRecentMediaAsync`. |
| `PlatformFailure` | `Kind` (Transient, RateLimited, InvalidToken, PermissionMissing, ContentRejected, AuthorizationRequired, Uncertain), `Message` (already redacted), `RetryAfter`. A gateway returns `Uncertain` for a timeout or any failure after the request was sent. |
| `ITokenVault` | `SaveAsync(ConnectionId, TokenKind, TokenGrant, ct)`, `ReadAsync(ConnectionId, TokenKind, ct)` returns a `SecretToken` wrapper whose `ToString()` is `[redacted]` and that is not serializable, `DeleteAsync`. |
| `IImageTransformer` | `ReadFacts(bytes)`, `Transform(bytes, TransformPlan)` returns JPEG bytes. Pure byte in, byte out. The adapter library is chosen in its task (see Testing Strategy), after a licence and dependency check, because the repo has no image library today. |
| `IPublishingApprovalStore`, `IPublishJobStore`, `IPreparedImageStore`, `IDeliveryLinkStore`, `IPublishAuditLog`, `IMetaConnectionStore` | EF-backed persistence. `IPublishJobStore.TryClaimAsync(jobId, claimId, now, timeout, ct)` is one conditional update that returns whether this caller won the claim. No `IQueryable` leaves a store. |
| `IPublishingSchedulerClock` | None. Time is `TimeProvider`. |
| `ConnectionService` | `StartConnectAsync` (creates the single-use state value, returns the Meta authorization URL), `CompleteConnectAsync` (validates state, exchanges, verifies scopes, saves token, audit), `GetStatusAsync`, `DisconnectAsync`, `RecordOwnerConfirmationAsync` (account type, Page Publishing Authorization, two-factor). |
| `TokenMonitorService` | `EvaluateAsync` runs `TokenExpiryPolicy`, updates `ConnectionState`, and holds jobs when NeedsRenewal. `RefreshIfDueAsync` (Instagram Login route only). Called by the scheduler tick and when the connection screen loads. |
| `PageDiscoveryService` | Runs the five ordered strategies (each an `IPageDiscoveryStrategy`) against the gateway, verifies Page tasks, returns a `PageDiscoveryReport` of five item statuses (Done, RuledOut, NotRun with reason). Each strategy that needs a live call is skipped with NotRun unless the caller passes an Owner authorization reference. |
| `DiagnosticService` | Gated by `DiagnosticEnabled` and an Owner authorization reference. Builds `DiagnosticSummary` through an allowlist projector (`DiagnosticSummaryBuilder`, pure). Never accepts a token as input. |
| `MediaPreparationService` | Reads the chosen planner photo through `ISocialPhotoStore` and `ISocialLibraryPhotoReader`, uses `InstagramImagePolicy` and `IImageTransformer`, stores the result in `IPreparedImageStore` under a random key with a SHA-256. |
| `MediaDeliveryService` | `IssueAsync(approvalId, ct)` creates a `DeliveryLink` for one prepared image. `ServeAsync(token, ct)` returns the bytes or NotFound. `RevokeForJobAsync`. Stores the SHA-256 of the token, never the token itself. |
| `ApprovalService` | `PreviewReadinessAsync`, `ApproveAsync` (idempotent, optimistic concurrency, creates snapshot and held-or-scheduled job in one transaction), `WithdrawAsync`, `EvaluateInvalidationAsync` (called on every draft mutation and by the scheduler), `GetAsync`, `ListAsync`. |
| `SchedulerService` | `TickAsync(ct)`: evaluate token states, find due jobs, claim each, run `PublisherService`. Finds jobs needing a container (planned time minus lead window). Marks jobs beyond late-start tolerance Held. |
| `PublisherService` | `RunAsync(jobId, claimId, ct)`: gate check, load snapshot, re-evaluate invalidation, verify connection, read quota (Instagram), execute the attempt, persist the remote ID in its own committed write, map outcome through `PublishStatusMachine`. `RetryAsync` and `ResolveManuallyAsync` for the Owner. |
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
| `GET /drafts/{draftId}/approval-review?platform=` | Readiness check and the review contents. No state change. |
| `POST /drafts/{draftId}/approvals` | Approve one Destination. Idempotency-Key and `If-Match` of the draft. |
| `GET /approvals`, `GET /approvals/{id}` | List and detail with history. |
| `POST /approvals/{id}/withdraw` | Idempotency-Key. |
| `POST /jobs/{id}/cancel`, `/resume`, `/retry`, `/resolve-manually` | Idempotency-Key. `resolve-manually` needs an https post URL. |
| `GET /audit?approvalId=` | History in time order. |
| `GET /media-delivery/{token}` | **Public, no cookie.** Served by `MediaDeliveryService`. Rate limited. 404 for unknown, expired or revoked tokens without distinguishing them. Disabled (404) while `PublishingEnabled` is false. |

Draft mutation routes in the existing planner call `ApprovalService.EvaluateInvalidationAsync` after a successful save so invalidation happens at once and not only at publish time.

### Web

| Item | Detail |
|---|---|
| Connection page | `/marketing/publishing/connection` inside `OwnerOnly`. Shows flags (read only, from the server), state per platform, expiry warning, Owner confirmations, visibility status, a Connect button and a Disconnect button. Never shows a token. |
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
  "DeliveryWindowMinutes": 120,
  "MaxAttempts": 3
}
```

Secrets are not in this section. The app ID and app secret come from host-protected configuration through `ISecretSource`. The Data Protection key ring location is configured in the composition root and points outside the repository and outside the database.

## Data Models

Migration `AddSocialPublishing` (additive only, not applied to the dev database by the task; back up first with the existing runbook). All tables follow the repo's restrict-delete and audit-interceptor conventions.

| Table | Columns and constraints |
|---|---|
| `MetaConnections` | `Id`, `Route` (nvarchar 24), `State` per platform (`FacebookState`, `InstagramState`), `GrantedScopes` (nvarchar max, names only), `TokenType`, `IssuedAtUtc`, `ExpiresAtUtc` null, `DataAccessExpiresAtUtc` null, `TokenLastFour` (nchar 4 null), `UserTokenCiphertext` (varbinary max null), `PageTokenCiphertext` (varbinary max null), `PageId` (nvarchar 64, not the secret), `InstagramAccountId` (nvarchar 64), `InstagramAccountType` (Business, Creator, Unknown), `PagePublishingAuthorizationConfirmedAtUtc` null, `PageTwoFactorConfirmedAtUtc` null, `VisibilityStatus` (Unknown, RoleUsersOnly, Public), `ConnectStateHash` null, `ConnectStateExpiresAtUtc` null, `RowVersion`. One active row (unique filtered index). |
| `PublishApprovals` | `Id`, `DraftId` (FK restrict), `Platform`, `State`, immutable content columns (`Caption`, `PreparedImageId`, `PreparedImageSha256`, `PlannedAtUtc`, `SourceType`, `SourceId`, `AcknowledgedWarningCodes`, `ContentHash`), `InvalidationFingerprint` (JSON of closed facts), `InvalidatedTrigger` null, `CreatedAtUtc`, `CreatedBy`, `StateChangedAtUtc`, `RowVersion`. A SQL trigger rejects UPDATE of the immutable content columns and DELETE. Only `State`, `InvalidatedTrigger`, `StateChangedAtUtc` and `RowVersion` can change. Unique filtered index on (`DraftId`, `Platform`) where `State` in (Pending, Approved), so a Destination has one live approval. |
| `PublishJobs` | `Id`, `ApprovalId` (FK restrict, unique), `Status`, `RemotePostId` null, `RemotePostUrl` null, `RemoteContainerId` null, `ClaimId` null, `ClaimedAtUtc` null, `HoldReason` null, `LastErrorRedacted` (nvarchar 2000) null, `NextAttemptAtUtc` null, `RowVersion`. Check: `RemotePostId` is set when `Status` = Published unless manually resolved with a URL. |
| `PublishAttempts` | `Id`, `JobId` (FK restrict), `AttemptNumber`, `StartedAtUtc`, `CompletedAtUtc` null, `Outcome`, `RemoteContainerId` null, `RemotePostId` null, `DetailRedacted`. Unique (`JobId`, `AttemptNumber`). |
| `PreparedImages` | `Id`, `StorageKey` (random), `MimeType` = image/jpeg, `SizeBytes`, `Width`, `Height`, `Sha256`, `SourcePhotoId`, `CreatedAtUtc`. File bytes live in a separate `publish-prepared` folder under `FileStore:RootPath` through a dedicated private store. Never a `MediaAsset`. |
| `DeliveryLinks` | `Id`, `PreparedImageId` (FK restrict), `ApprovalId`, `TokenHash` (binary 32, unique), `IssuedAtUtc`, `ExpiresAtUtc`, `RevokedAtUtc` null, `ServeCount`. Only the hash of the token is stored. |
| `PublishAuditEntries` | `Id`, `OccurredAtUtc`, `ActorType` (Owner, System), `ActorId` null, `EventType`, `ApprovalId` null, `JobId` null, `DetailRedacted` (nvarchar 2000), `OwnerAuthorizationRef` null. SQL trigger rejects UPDATE and DELETE. |

Indexes: `PublishJobs (Status, NextAttemptAtUtc)` for the scheduler, `PublishAuditEntries (ApprovalId, OccurredAtUtc)`, `DeliveryLinks (ExpiresAtUtc)`.

Not stored anywhere: app secret, authorization code, raw Meta response, plaintext token, full Delivery_URL token.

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

- Preparation: `MediaPreparationService` reads one chosen photo, `InstagramImagePolicy.PlanTransform` decides crop and scale, `IImageTransformer` writes a standard JPEG (a re-encode strips MPO and JPS structure), and the result is stored under a random key with a SHA-256. If the plan cannot meet the limits (for example an extreme panorama that would need a crop the Owner has not accepted) approval is rejected with the violated limit. The Owner sees the prepared image in the review before approving. Facebook uses the same output while its limits are unverified (Req 9.4); a Facebook-specific limit set replaces it after G3 resolves it.
- Hosting: `MediaDeliveryService` issues a `DeliveryLink` at container-creation time, not at approval time, with a window of `DeliveryWindowMinutes` (default 2 hours, below the 24-hour container ceiling). The URL has a 256-bit random token; only the SHA-256 is stored. The route serves one prepared image, nothing else. The link is revoked on Published, Failed, Cancelled, Invalidated and Withdrawn, and a fresh link is issued when a container is re-created.
- Exposure: a public route on the production host is a security change. The route returns 404 while `PublishingEnabled` is false. Exposing it publicly on the production host is an Owner-gated task. During all G2 fake-based work it is reachable only in tests.
- Nothing else is served: the route resolves a `DeliveryLink` row to a `PreparedImage` row; there is no path or file-name parameter.

### Approval and invalidation

`ApprovalService.ApproveAsync` runs `ApprovalReadiness.Check`, prepares media, builds `ApprovalContent`, computes the hash, stores the snapshot, the invalidation fingerprint and the job in one transaction, and writes the audit entry. When `PublishingEnabled` is false the job is created Held (Req 12.5). The snapshot has no update path. Draft edits do not change snapshots; they invalidate them through `ApprovalInvalidationPolicy`, called after every draft mutation, on a facts-comparer warning, and again at the start of every `PublisherService` run and immediately before each content-creating call.

### Scheduling

`SchedulerService.TickAsync` runs every `SchedulerPollSeconds`:

1. `TokenMonitorService.EvaluateAsync`, which holds jobs for any platform in NeedsRenewal.
2. Jobs with `Status = Scheduled` and `PlannedAtUtc - ContainerLeadMinutes <= now`: attempt `TryClaimAsync`. The winner runs the publisher. Late jobs beyond `LateStartToleranceMinutes` become Held with a reason.
3. Claims older than `ClaimTimeoutMinutes` whose attempt never recorded an outcome become `PublishingOutcomeUnknown` because the process may have died after a send.

Two scheduler instances polling together cannot both claim a job because the claim is one conditional `UPDATE ... WHERE Status = 'Scheduled' AND ClaimId IS NULL` and the caller checks the affected row count.

For Instagram: claim, quota read, issue a delivery link, create the container with its URL, poll container status with a bounded count and overall timeout, publish at the planned time, store the media ID immediately, revoke the link. For Facebook: claim, upload the bytes at the planned time, store the post ID immediately.

### Publish execution, failure recovery and duplicate prevention

```mermaid
flowchart TD
    A[Job claimed] --> B{Gate enabled and connection Active}
    B -- no --> H[Held with reason, no Meta call]
    B -- yes --> C{Invalidated? re-evaluate}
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

Rules enforced by `PublishRetryPolicy` and `PublishStatusMachine`: no blind retry of a content-creating call; container creation with no returned ID is the only automatically retried step; an item with no returned ID and an uncertain outcome is Unknown, not Failed; a Published job rejects any further publish; the Owner's manual retry and manual resolution take an Idempotency-Key. A partial result is always per Destination: each Destination has its own job, status and remote IDs, and one Destination's failure never changes the other.

### Quota

`PublishQuotaPolicy` reads whatever `quota_total` and `quota_usage` the platform returns. Facebook Reels limits are future-feature. The 400-container and call-volume limits are handled by treating a `RateLimited` failure as backoff, never a loop.

### Token monitoring and reconnect

`TokenExpiryPolicy` decides from the stored expiry, TimeProvider and the last known validity. An invalid-token response from any gateway call sets NeedsRenewal at once. NeedsRenewal holds unpublished jobs for that platform. After the Owner reconnects, jobs stay Held until the Owner resumes each one; a job whose time has passed needs a new planned time and a new approval (new snapshot). Page tokens derived from a long-lived user token have no documented expiry but can be invalidated, so the same invalid-token path applies.

### Key protection mechanism (Windows host)

The approved architecture is ASP.NET Core Data Protection encrypting the token ciphertext stored in `MetaConnections`. That architecture choice is separate from, and does not by itself authorize, storing a real Meta credential (Req 4.15); the first real token still needs its own Owner authorization (Req 4.10) after the recovery procedure below is rehearsed with fake credentials. Three Windows key-protection mechanisms are compared; the recommendation and the final choice are listed under "Remaining decisions requiring Owner input" because they trade off host-migration simplicity against domain dependence:

| Mechanism | How it protects the key ring | Host migration | Recovery if the host is rebuilt | Trade-off |
|---|---|---|---|---|
| `ProtectKeysWithDpapi()` | Windows DPAPI ties the encrypted key ring to the local machine (or, with `protectToLocalMachine: true`, to any account on that machine). | Keys do not travel with a database backup or a copy of the key directory to a new machine; DPAPI-protected keys are unreadable off the originating machine. | A full rebuild on the same machine (same DPAPI machine key) can still decrypt if the key directory survives; a new machine cannot, so every Connection must be reconnected by the Owner. | Simplest to configure, no certificate or AD dependency, but ties the deployment to one physical or virtual machine identity. |
| `ProtectKeysWithDpapiNG()` | Windows DPAPI-NG (CNG DPAPI), available on Windows 8/Server 2012 and later, ties the key ring to a domain-joined account SID or to a rule the AD domain controller distributes. | A domain-joined replacement host running as the same account SID can decrypt the ring without an Owner reconnect, because AD (not the originating machine) distributes the protection key. | Works across a host rebuild as long as the service account's SID and the AD domain controller are both still available; does not help if the host leaves the domain or if there is no AD domain controller. | Needs an Active Directory domain; the deploy scripts in `deploy/config` do not currently describe a domain-joined host, so adopting this needs an explicit infrastructure decision first. |
| `ProtectKeysWithCertificate(thumbprint)` | An X.509 certificate (`.pfx`) in the Windows certificate store (`LocalMachine\My`, the same store Kestrel already reads its TLS certificate from per `appsettings.Production.template.json`) encrypts the key ring. | The `.pfx` (private key included) can be exported and imported into the new host's certificate store, independent of machine identity or domain membership. | A rebuilt or replacement host recovers access by importing the same certificate; the certificate itself needs its own backup (outside the database, outside source control, for example alongside the TLS certificate in the Owner's secure offline backup). | Needs one more certificate to provision and back up, but matches the host's existing TLS-certificate-in-store pattern and needs no AD dependency, making it the most portable of the three for a non-domain-joined single Windows host. |

Key rotation: `IKeyManager` already rotates Data Protection keys on their default 90-day lifetime; this design does not shorten that default. Key backup: the key directory is added to the backup runbook (`docs/runbook-deployment-backup-restore.md`, `deploy/backup/Backup-PenguinPlank.ps1`) as a protected item, backed up with the same "database first, then files" ordering the runbook already uses for media, and restored before the database on recovery. Key recovery and host migration procedure: documented in `docs/social-publishing.md` as (1) restore the key directory (or import the certificate) to the new host before starting the API, (2) if the key ring could not be restored, every `MetaConnections` row's `ConnectionState` becomes `NeedsAttention` on first read because decryption fails closed (Req 4.13), never falling back to plaintext, and (3) the Owner reconnects each platform. Task 15.5 requires this procedure to be rehearsed at least once with fake credentials before the first real token is stored.

### Error codes

Each new code expresses a business failure whose recovery differs from every existing `ErrorCode` member; `Validation`, `NotFound`, `Forbidden`, `StaleVersion` and `UploadRejected` are reused everywhere they already fit (see the Error Handling table). The six codes are appended after `OrderItemInProduction = 31` in `src/PenguinPlank.Domain/Common/ErrorCode.cs`, each with an XML doc comment, and mapped in `src/PenguinPlank.Api/Errors/ErrorCodeHttpMapping.cs`, which already throws `ArgumentOutOfRangeException` for any unmapped code, so a missing mapping fails fast rather than silently.

| Name | Value | HTTP mapping | Retry behavior | User-facing message | Recovery action |
|---|---|---|---|---|---|
| `PublishingDisabled` | 32 | 409 Conflict | Not retryable until the flag changes; no backoff applies. | "Publishing is turned off." | Owner enables `SocialPublishing:PublishingEnabled` (Req 1.1, 1.3, 1.6, 20.2); until then, use the manual export. |
| `ConnectionNotActive` | 33 | 409 Conflict | Not retryable until the Connection becomes Active; the Scheduler holds the job rather than looping. | "Meta connection needs renewal" (Req 5.9) or "Meta connection needs attention", naming the platform. | Owner reconnects or resolves the named missing permission or Page task (Req 5.6, 6.4). |
| `ApprovalInvalidated` | 34 | 409 Conflict | Not retryable; the existing snapshot is never revived. | "This approval is out of date because [trigger]." | Owner reviews the change and approves again (Req 13.8). |
| `QuotaExhausted` | 35 | 429 Too Many Requests | Not retryable until the platform's quota window resets; no immediate backoff loop. | "The daily posting limit is reached. It resets at [time]." | Owner waits for the reset or raises the quota at the platform if available (Req 16.3). |
| `PlatformRejected` | 36 | 422 Unprocessable Entity | Not retryable automatically; Meta rejected the content itself, so repeating the same content-creating call would fail again. | A Redactor-processed, platform-reported reason (Req 15.7). | Owner edits the content and creates a new approval, or uses the manual export. |
| `ReconciliationRequired` | 37 | 409 Conflict | Not retryable automatically; this is exactly the ambiguous-outcome case from Owner decision 4, where an automated retry risks a duplicate post. | "We could not confirm whether this was posted. Please review before retrying." | Owner reviews the job (remote state, recent posts) and chooses retry or mark-as-published (Req 17.7). |

A unit test pins the HTTP status and `nameof` string for every pre-existing `ErrorCode` member (32 and below) so this change cannot alter existing public API behavior, alongside the new exhaustive-mapping test for 32 to 37 (task 1.1).

### Image processing package gate

SkiaSharp is the Owner's selection, but no package reference is added until the gated check in task 10.5 passes and is written up in `docs/social-publishing-image-processing.md`. Findings available without adding the package, each from an official source:

- **License**: SkiaSharp is released under the MIT license ([nuget.org/packages/SkiaSharp](https://www.nuget.org/packages/SkiaSharp), read at design time). The underlying Skia engine is BSD-3-Clause; SkiaSharp's README states it wraps Google's Skia Graphics Library ([github.com/mono/SkiaSharp](https://github.com/mono/SkiaSharp/blob/master/README.md)).
- **Current stable line**: the 4.x line is SkiaSharp's current stable major version, confirmed first-stable at 4.148.0 by the .NET team's announcement ([devblogs.microsoft.com/dotnet/skiasharp-4-0-stable](https://devblogs.microsoft.com/dotnet/skiasharp-4-0-stable/)), with the GitHub releases page showing ongoing 4.15x stable patch releases, most recently 4.159.0 ([github.com/mono/SkiaSharp/releases](https://github.com/mono/SkiaSharp/releases)). Task 10.5 MUST re-read the NuGet package page at pin time to confirm the exact current stable version and its publish date, because this list is a snapshot from design time, not a pin.
- **Native dependencies**: SkiaSharp's own packaging documentation states that the core `SkiaSharp` package auto-includes the matching native asset for most platforms, but Linux, WebAssembly, NanoServer and WinUI need an explicit `NativeAssets` package added by the application ([github.com/mono/SkiaSharp/blob/main/documentation/dev/packages.md](https://github.com/mono/SkiaSharp/blob/main/documentation/dev/packages.md)). Skia's bundled native libraries (Brotli, Expat, libpng, zlib, and historically libwebp) are updated across SkiaSharp's stable 4.15x releases per the GitHub release notes; task 10.5 MUST record from the pinned release's `cgmanifest`/release notes the exact bundled versions of libjpeg-turbo, libpng, zlib, libwebp and freetype/harfbuzz, because this design does not pin a version.
- **Host compatibility**: Production is Windows with Kestrel (per `deploy/config/appsettings.Production.template.json`), where the core package's Win32 native asset is auto-included, consistent with the packaging documentation above; task 10.5 MUST confirm the x64 (or arm64, if applicable) asset and VC runtime presence on the actual host. CI (`.github/workflows/ci.yml`) runs every job on `runs-on: ubuntu-latest`, so the test project (never a library project, per the packaging guidance) needs `SkiaSharp.NativeAssets.Linux.NoDependencies` added as a test-only reference for the image transformer's tests to run in CI and for a local Linux dev container, while `PenguinPlank.Infrastructure` itself takes no Linux-specific reference.
- **Security**: the SkiaSharp repository's GitHub Security Advisories page lists no published advisories as of the date this design was read ([github.com/mono/SkiaSharp/security/advisories](https://github.com/mono/SkiaSharp/security/advisories)). The historical libwebp heap-overflow, CVE-2023-4863, was tracked against SkiaSharp as GitHub issue #2608 and fixed by updating the bundled libwebp to 1.3.2 on the `release/2.x` branch via PR #2623 ([github.com/mono/SkiaSharp/issues/2608](https://github.com/mono/SkiaSharp/issues/2608), [github.com/mono/SkiaSharp/pull/2623](https://github.com/mono/SkiaSharp/pull/2623)); task 10.5 MUST confirm the pinned 4.x version's bundled libwebp is at or above 1.3.2 and MUST run `dotnet list package --vulnerable` (the repo already enforces NuGet audit) before the package reference is committed.

Content from the cited GitHub and NuGet pages was rephrased for compliance with licensing restrictions; no passage above reproduces more than a short paraphrase of any single source.

### Scheduling, timezone and stale content

`Scheduling_Zone` defaults to the IANA id `America/Los_Angeles`, matching `LocalDateConverter.BusinessTimeZoneId` (`src/PenguinPlank.Domain/Common/LocalDateConverter.cs:28`) used elsewhere for Event and Market scheduling. `ApprovalService.ApproveAsync` resolves the Owner-entered local date and time to UTC with the same `TimeZoneInfo`-based approach as `LocalDateConverter.ToStoredInstant`: a wall-clock value inside a spring-forward gap is rejected rather than silently shifted (Req 25.3), and a wall-clock value inside a fall-back overlap requires the Owner to pick the first or second occurrence, defaulting the pre-selected UI choice to the first occurrence (Req 25.4); both the local value, the zone id and the resolved UTC instant are stored on the `ApprovalSnapshot` (Req 25.2). `ScheduleWindowPolicy` and the Scheduler act only on the resolved UTC instant, so DST changes between approval and publish never shift the planned moment.

Missed posts: `SchedulerService.TickAsync`, on recovery after downtime, computes the delay past `PlannedAtUtc` using `TimeProvider`. Within `MissedPostGraceMinutes` (default 30, range 0 to 360, the same configured value as the existing `LateStartToleranceMinutes` in Requirement 14.5) the job still starts automatically; beyond it the job is set to a status that the Web client displays as "Needs Owner decision: missed" and the Owner must re-approve or reschedule (new `ApprovalSnapshot`) before it can run (Req 25.6).

Stale content: `StaleContentPolicy.Evaluate(snapshot, now, eventStaleness, availabilityStalenessWindow)` is a pure function, time supplied only by `TimeProvider`, run by `PublisherService` immediately before the content-creating call, alongside `ApprovalInvalidationPolicy`. It blocks the call and requires Owner re-approval when the snapshot's source event's start time is at or before `now` (Req 25.7), or when the snapshot's source availability snapshot age exceeds the configured window, default 24 hours, range 1 to 168 hours (Req 25.8). This is a second, narrower check than invalidation: invalidation catches a changed fact, staleness catches an unchanged-but-now-outdated fact (an event that simply arrived, or an availability figure that aged past its window without anyone editing anything).

### Live mode and visibility

`VisibilityStatus` on the connection starts Unknown. Meta documents that development-mode data is visible only to role users until the app is Live, and whether a development-mode post is public is unresolved. G2 design position: development mode is not assumed enough for public visibility. The Owner decides, with an Owner-approved controlled test in G3, whether Live mode is acceptable. G2 adds the recording of that result and the notice in the approval panel, and no Live mode switch. `LiveModeApproved` exists only as a recorded Owner decision that unlocks the "visibility confirmed" display; it never changes a Meta setting.

### Planner integration

Planner behavior is unchanged (Req 19). New code reads drafts through the existing `ISocialDraftStore` and `ISocialPhotoStore`. A Published outcome writes the draft channel status through `SocialStatusPolicy`. Manual status recording on a channel with an open approval is blocked with a message to withdraw first.

## Correctness Properties

*A property is a characteristic or behavior that should hold true across all valid executions of a system-essentially, a formal statement about what the system should do. Properties serve as the bridge between human-readable specifications and machine-verifiable correctness guarantees.*

Reflection on the prework: it found these redundancies, which are merged. Disabled-flag rejection for publish and for the scheduler (1.3, 1.4) is one property. The token-never-leaks criteria (3.9, 4.2, 11.11, 15.11, 18.4) are all covered by the redaction property. Missing-permission and extra-permission detection (3.7, 8.6) are one set-comparison property. Invalidation triggers 13.1 to 13.5 are one property over the fingerprint. Terminal-state, cancel, withdraw, resume and "Published rejects publish" criteria (5.6, 5.7, 12.9, 13.7, 14.6, 17.10) are one state-machine property. Idempotent approve and idempotent manual actions (12.11, 17.11) are one property. Per-destination independence (12.13, 15.4, 15.5, 15.6) is one property (Property 23); Property 36 is not redundant with it because it specifically targets the case this update adds (Owner decision 4): an already-Published Destination must stay untouched regardless of what later happens on the other Destination, which Property 23's general "independent outcomes" framing does not by itself pin down for an *already-terminal* Destination. Delivery URL expiry, revocation and the identical 404 (11.1, 11.3 to 11.5) are one property. Criteria classed as documentation, process or task-plan constraints (4.3, 4.4, 4.9, 4.14, 6.6, 6.7, 6.10, 8.4, 8.5, 9.1, 22.x, 23.x) have no property and are covered by examples, integration tests and the task plan. Properties 32 to 36 were added for this update's four owner decisions (token fail-closed, DST, missed-post grace period, staleness, and cross-platform non-repetition); none duplicates an existing property because each targets a distinct new rule (fail-closed vault behavior, timezone resolution, recovery-time gating, pre-publish staleness gating, and already-terminal-Destination protection, respectively).

### Property 1: Disabled publishing makes no Meta call

*For any* Publish_Job, approval snapshot and connection state, and *for any* set of due jobs, when `PublishingEnabled` is false the Publisher returns a `PublishingDisabled` failure, the Scheduler starts no job, and the fake Meta gateway records zero calls.

**Validates: Requirements 1.3, 1.4**

### Property 2: Out-of-range options fail validation by name

*For any* `SocialPublishingOptions` with at least one value outside its documented range, `Validate` returns a failure whose message names that option, and *for any* options with all values in range `Validate` succeeds.

**Validates: Requirements 1.7**

### Property 3: Connect state is single-use and bound

*For any* sequence of connect callbacks, a callback is accepted only when its state value matches the most recent unexpired, unused state issued to the same Owner session; every callback with a missing, mismatched, reused or expired state is rejected and changes no connection data.

**Validates: Requirements 3.3**

### Property 4: Granted-permission evaluation is exact set comparison

*For any* granted permission set and any required MVP set, the evaluation reports as missing exactly the required permissions that are not granted, reports as extra exactly the granted permissions that are neither required nor Owner-approved additions, and sets the Facebook or Instagram connection to NeedsAttention if and only if the missing set for that platform is non-empty.

**Validates: Requirements 3.7, 8.6**

### Property 5: Token vault round trip hides plaintext

*For any* token string, saving it through the vault and reading it back returns the same token, and the stored ciphertext bytes do not contain the plaintext token bytes.

**Validates: Requirements 4.1**

### Property 6: Redaction removes every planted secret

*For any* text that embeds, at arbitrary positions, any of: a bearer value, an `access_token`, `input_token`, `fb_exchange_token` or `client_secret` or `code` pair, a string beginning `EAA` or `IG` of 20 or more characters, or a long opaque string, the redacted output contains none of the embedded secret values, is at most the maximum length, and is non-empty.

**Validates: Requirements 3.9, 3.10, 4.2, 4.6, 11.11, 15.11, 18.4**

### Property 7: Gateway failures carry no request detail

*For any* exception thrown by the HTTP layer whose message, URL, header or body contains a planted secret value, the gateway returns a failure whose message contains no planted value, no URL path or query, no header and no body.

**Validates: Requirements 4.7, 7.7**

### Property 8: Token expiry evaluation

*For any* expiry time, current time, warning window and last-known validity, the connection state is NeedsRenewal if and only if the current time is at or after the expiry or the token is known invalid; it is Active with a warning if and only if it is not NeedsRenewal and the expiry is within the warning window; and the data-access expiry never changes the result.

**Validates: Requirements 5.1, 5.2, 5.3, 5.10**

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

### Property 13: Instagram image plan satisfies the limits

*For any* image facts, `Check` reports no violation if and only if the format is standard JPEG, the size is at most 8 MB, the width is 320 to 1440 and the aspect ratio is 4:5 to 1.91:1; and *for any* image facts where `PlanTransform` returns a plan, the planned output satisfies `Check`, and otherwise the result is a rejection that names a violated limit.

**Validates: Requirements 10.1, 10.2, 10.3, 10.4**

### Property 14: Image preparation is deterministic

*For any* source image and limits, preparing it twice produces the same dimensions, format and checksum.

**Validates: Requirements 10.7**

### Property 15: Facebook limit evaluation reports violations and unverified limits

*For any* image facts and any facebook limits where each limit is either a value or unverified, the result lists a violation for each set limit that is exceeded, lists none for a limit that is satisfied, and carries an "unverified" note for each limit that is unset.

**Validates: Requirements 9.3, 9.4**

### Property 16: Delivery URL servability

*For any* delivery link, request time and approval or job state, the link is servable if and only if the token hash matches, the time is before the expiry, the link is not revoked, and the approval is Approved with a non-terminal job; and *for any* non-servable request (unknown, expired or revoked) the response is the same 404 with the same body.

**Validates: Requirements 11.1, 11.3, 11.4, 11.5**

### Property 17: Approval content hash is canonical

*For any* two approval contents, their hashes are equal if and only if every content field (platform, caption, prepared image reference and checksum, planned time, source and acknowledged warning codes) is equal.

**Validates: Requirements 12.1, 12.2, 14.7**

### Property 18: Snapshots survive draft edits

*For any* approved snapshot and any sequence of draft edits (caption, photos, date, channel, source facts), the snapshot's content fields and content hash are unchanged afterwards, and the content the Publisher would send equals the snapshot.

**Validates: Requirements 12.3, 12.4**

### Property 19: Readiness check matches the rules exactly

*For any* draft, photo choice, planned time, current time, platform limits and acknowledged warning set, `ApprovalReadiness.Check` returns a violation for each rule that is broken (not exactly one photo, empty or over-length caption, planned time earlier than the lead time, an unacknowledged warning) and returns no violation when none is broken.

**Validates: Requirements 9.5, 10.8, 12.6, 12.7, 12.8**

### Property 20: Invalidation follows the fingerprint

*For any* approved fingerprint and current fingerprint, the evaluation returns Valid when they are equal; returns Invalidated with the trigger that matches the first differing field (caption, photos, planned date, channel, availability, event details, product details, stage or source missing) when they differ; returns the state unchanged when the approval is already Invalidated, Withdrawn or Published; and an Invalidated approval is never returned to Approved.

**Validates: Requirements 13.1, 13.2, 13.3, 13.4, 13.5, 13.7, 13.8, 13.9**

### Property 21: Invalidation stops content creation

*For any* Publish_Job whose approved fingerprint differs from the current fingerprint at the start or at any point before a content-creating call, the Publisher makes zero content-creating calls on the fake gateway and ends with the job Held.

**Validates: Requirements 13.6**

### Property 22: Approve and manual actions are idempotent

*For any* approve, retry or resolve-manually request, applying it twice with the same Idempotency_Key yields the same result as applying it once, creates exactly one snapshot, attempt or resolution, and makes no extra gateway call.

**Validates: Requirements 12.11, 17.11**

### Property 23: Destinations are independent

*For any* approval with a Facebook and an Instagram Destination, and *for any* pair of outcomes (success, failure, uncertain, invalidation, withdrawal) applied to the two, each Destination ends in the state its own outcome produces, and applying an outcome to one never changes the other Destination's status, remote IDs or planner channel status.

**Validates: Requirements 12.13, 15.4, 15.5, 15.6**

### Property 24: Publish status machine

*For any* current status and event, `PublishStatusMachine.Apply` returns a transition if and only if the pair is in the transition table; every other pair returns `IllegalStateTransition`; Published and Cancelled accept no event; Cancel from Scheduled yields Cancelled and the Publisher then makes no call; Resume is accepted only from Held with a future planned time and an Active connection; and Withdraw of a not-yet-started approval cancels its job.

**Validates: Requirements 5.6, 5.7, 12.9, 14.6, 17.10**

### Property 25: Schedule windows

*For any* planned time, current time, container lead window and late-start tolerance, a container may be created if and only if the current time is within the lead window before the planned time and not more than 24 hours before it, and a job is late if and only if the delay past the planned time exceeds the tolerance.

**Validates: Requirements 14.1, 14.5**

### Property 26: Remote ID is committed before the next step

*For any* injected failure at any step after Meta returns a container ID, post ID or media ID, the stored job contains that ID.

**Validates: Requirements 15.2**

### Property 27: Quota evaluation uses the platform's numbers

*For any* `quota_usage` and `quota_total`, the policy returns Exhausted if and only if usage is at least total, and returns Available with the exact remaining count otherwise, with the same logic for a total of 50, 100 or any other value.

**Validates: Requirements 16.1, 16.2**

### Property 28: Retry decisions never repeat an uncertain publish

*For any* attempt history and last outcome, the retry decision after an Uncertain outcome (a timeout or error after the request was sent) is Reconcile and never RetryNow; RetryNow occurs only after a container-creation or pre-send failure with no remote ID returned; and the number of attempts never exceeds the maximum.

**Validates: Requirements 17.1, 17.2, 17.9**

### Property 29: Reconciliation matching

*For any* snapshot, attempt record and list of remote posts, the matcher returns Matched when exactly one remote post has the stored remote ID, or, when no ID is stored, exactly one post matches the caption hash within the attempt time window; returns Ambiguous when two or more match; returns NoMatch otherwise; and a Matched result results in zero further publish calls.

**Validates: Requirements 17.3, 17.4, 17.5, 17.7**

### Property 30: No duplicate remote post

*For any* sequence of fault injections (timeout after acceptance, error before acceptance, read failure, restart, concurrent scheduler ticks) applied to a fake platform, the fake platform never holds more than one remote post for one approval snapshot, and a job whose outcome is uncertain is never reported Failed.

**Validates: Requirements 14.4, 17.1, 17.2, 17.3, 17.14**

### Property 31: Enabling publishing requires the Owner confirmations

*For any* combination of the three Owner confirmations (Instagram account type, Page Publishing Authorization, Page two-factor), the request to enable `PublishingEnabled` is accepted if and only if all three are present and the connection is Active for at least one platform; otherwise it is rejected with the missing items named.

**Validates: Requirements 1.6, 20.2**

### Property 32: Token vault fails closed

*For any* ciphertext that cannot be decrypted (wrong, rotated-away, or missing key) and any plaintext token, reading it returns a failure that marks the Connection as needing reconnect, the Token_Vault returns no plaintext and raises no unhandled exception, and no caller falls back to an unencrypted value.

**Validates: Requirements 4.13**

### Property 33: Scheduling zone resolves DST consistently

*For any* local date and time in the Scheduling_Zone that is not in a spring-forward gap, resolving it to UTC and back to local through the stored zone id returns the same local value; *for any* local date and time inside a spring-forward gap, resolution is rejected; and *for any* local date and time inside a fall-back overlap, the first and second occurrence each resolve to a distinct, later UTC instant, with the first chosen whenever the Owner does not pick explicitly.

**Validates: Requirements 25.1, 25.2, 25.3, 25.4, 25.5**

### Property 34: Missed-post grace period gates automatic resume

*For any* planned time, recovery time and Missed_Post_Grace_Period, the Scheduler starts the job automatically if and only if the elapsed delay at recovery is within the grace period; otherwise the job becomes the "Needs Owner decision: missed" status and is not published automatically.

**Validates: Requirements 25.6**

### Property 35: Stale content blocks publishing until re-approval

*For any* Approved snapshot, current time and staleness configuration, `StaleContentPolicy.Evaluate` blocks the content-creating call if and only if the source event's start time is at or before the current time, or the source availability snapshot's age exceeds the configured window; in every blocking case the Publisher makes zero content-creating calls and the job requires Owner re-approval.

**Validates: Requirements 25.7, 25.8, 25.9**

### Property 36: Published Destinations are never repeated by the other Destination's outcome

*For any* approval with independent Facebook and Instagram attempt histories, *for any* sequence of outcomes (success, failure, timeout-then-success, PublishingOutcomeUnknown) applied to one Destination after the other Destination has already reached Published, the already-Published Destination's remote ID, URL and attempt count are unchanged and the fake gateway records no further content-creating call for it.

**Validates: Requirements 17.16**

## Error Handling

| Situation | Behavior |
|---|---|
| Anonymous or Staff caller | 401 or 403 on every route (the delivery route has its own rules). Use cases return `Forbidden`. |
| Publishing disabled | `PublishingDisabled` (32), 409, naming `SocialPublishing:PublishingEnabled`. No Meta call. |
| Connection NeedsRenewal or NeedsAttention | `ConnectionNotActive` (33), 409, with the platform and the Owner action. Jobs held, manual export shown. |
| Bad connect state or callback error | 400 problem, no detail from Meta beyond a redacted code. Connection data unchanged. |
| Missing permission after connect | Connection NeedsAttention, the missing permission names shown. |
| Page tasks missing | NeedsAttention for Facebook, names the missing tasks. |
| Image cannot meet a limit | `Validation` 400 naming the limit. No approval created. |
| Warnings not acknowledged, or planned time too soon | `Validation` 400 listing each violation. |
| Planned time in a spring-forward gap | `Validation` 400 asking the Owner to choose a valid local time (Req 25.3). |
| Planned time in a fall-back overlap without a chosen occurrence | `Validation` 400 asking the Owner to choose the first or second occurrence (Req 25.4). |
| Stale draft or approval version | `StaleVersion` 412, the existing reload prompt. |
| Approval invalidated | `ApprovalInvalidated` (34), 409. The Owner sees the trigger and approves again. |
| Approved snapshot is stale (event passed, or availability aged out) | `ApprovalInvalidated`-style block via `StaleContentPolicy`: the Publisher makes no call and the job needs Owner re-approval naming which staleness rule applied (Req 25.7, 25.8). |
| Missed post beyond the grace period | Job set to "Needs Owner decision: missed"; no Live_Call; Owner re-approves or reschedules (Req 25.6). |
| Quota exhausted or quota read failed | `QuotaExhausted` (35), 429. Job Held, reason shown with the reset time when known. |
| Rate limited by Meta | Backoff per `RetryBackoffOptions`, no loop. After the maximum attempts the job is Held. |
| Meta permanent rejection | `PlatformRejected` (36), 422, job Failed, redacted message, manual export shown. |
| Page Publishing Authorization or two-factor required | Job Failed with a plain message that names the Page setting to change. |
| Uncertain outcome (including a timeout after Meta may have already published) | Job `PublishingOutcomeUnknown`, never Failed, never silently retried. The Reconciler reads remote state. If ambiguous or the read fails, `ReconciliationRequired` (37), 409, and the Owner reviews before any repeated publish. |
| Delivery URL unknown, expired, revoked or flag off | 404, identical body. |
| Scheduler cannot claim a job | Skip it silently. Another instance owns it. |
| Process dies mid-attempt | Claim lease timeout turns the job into `PublishingOutcomeUnknown`. |
| Unsupported content type (carousel, Reel, video) | `Validation` with the actionable message and the manual export option. |
| Key ring unavailable or ciphertext cannot be decrypted | Fails closed: Connection marked needing reconnect, no plaintext fallback, no unhandled exception (Req 4.13). |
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
- **Image adapter:** the real `IImageTransformer` is tested with small generated fixture images (JPEG, PNG, WebP, MPO-like, and a wide-gamut/ICC-tagged fixture to verify sRGB conversion keeps colors within a stated tolerance rather than silently shifting them). `InstagramImagePolicy`/`FacebookImagePolicy` (pure dimension and aspect decisions) are unit- and property-tested without SkiaSharp; only the adapter itself needs the real library, in its own Owner-gated task after the license and dependency check (task 10.5) passes. The test project references `SkiaSharp.NativeAssets.Linux.NoDependencies` so the adapter's tests run on CI's `ubuntu-latest` runners as well as on the Windows production host, which gets the auto-included Win32 native asset.
- **Timezone and DST fixtures:** unit and property tests exercise the 2027-03-14 spring-forward and 2027-11-07 fall-back transitions in `America/Los_Angeles` (Req 25.5), reusing the existing `LocalDateConverter` test pattern.
- **Real Meta adapters (Owner-gated):** tested only with an `HttpMessageHandler` fake that returns canned documented response shapes. They never run against Meta without an Owner authorization, which is separate from the build.
- **Repository scan test:** fails the build if a token-like string or `client_secret=` literal appears in source, config or fixtures.
- **Coverage of G1 conditions:** the traceability table in requirements.md maps each condition to criteria, and each criterion maps to a property, example or integration test above.

### Live checks (all Owner-gated, none in G2 implementation tasks)

| Activity | Gate |
|---|---|
| Add `business_management` to a check token and run discovery (strategy 1) | Owner authorization before the permission request and the call |
| Business `owned_pages` and `client_pages` reads, Page token acquisition for the configured Page ID | Owner authorization |
| First diagnostic run | Owner authorization, `DiagnosticEnabled` on for the stated run |
| Longer-lived token exchange (G1 step 7) | Owner authorization before the app secret is handled |
| Store the first real token | Owner authorization and confirmation of the token store (D5) |
| Public delivery route on the production host | Owner approval of the security change |
| Facebook upload to resolve photo limits, Instagram controlled publish, visibility test | G3, Owner authorization per test. Not part of G2 |

### Out of scope for G2

Reels, carousels, video, Stories, engagement management, ads access, analytics, and any live publishing or Live mode change. Master spec update of G2 is made only after the Owner accepts the result of these tasks.

## Remaining decisions requiring Owner input

| Decision | Options | Recommendation | Trade-offs |
|---|---|---|---|
| Key protection mechanism for the Data Protection key ring | `ProtectKeysWithDpapi()`, `ProtectKeysWithDpapiNG()`, `ProtectKeysWithCertificate()` from the Windows certificate store | Certificate-based, because the host is a single non-domain-joined Windows machine (no evidence of Active Directory in `deploy/config`) and the certificate approach matches the existing TLS-certificate-in-store pattern and survives a full host rebuild by re-importing the `.pfx`. | DPAPI is simplest but ties keys to one machine identity with no migration path; DPAPI-NG needs a domain controller the deployment does not appear to have; the certificate option needs one more secret (the `.pfx`) to back up securely, outside source control. |
| Missed_Post_Grace_Period value | Keep it equal to the existing `LateStartToleranceMinutes` (30 min default) or set it independently | Keep equal by default, since both describe "how late is too late to still act automatically," and a lower grace specifically for social posts versus Meta publish attempts has not been requested. | A single shared value is simpler to reason about; a separate value would let the Owner tune "retry a stuck publish attempt" independently from "catch up a missed schedule slot" if experience shows they should differ. |
| Instagram route confirmation (Facebook Login vs Instagram Login) | Facebook Login (current provisional choice, D1) vs Instagram Login | Keep Facebook Login provisional until the Page discovery investigation (task 15.2, Owner-gated) and the token-type test (task 15.4) run, because switching needs no Domain/Application change (D1) so there is no cost to deciding later with real evidence. | Facebook Login reuses one Meta app and login for both platforms but depends on the still-unresolved Page link and token-type questions (G1 Conflict rows); Instagram Login needs no Page link and has refreshable tokens but was not exercised by the G1 read-only check. |
| Retention period for Audit_Log entries and Prepared_Images | Retain indefinitely (current design: "at least as long as the approval record") vs a fixed purge window like `CatalogImport:PreviewRetentionHours` | Retain indefinitely for the Audit_Log (it is small, append-only, and is evidence for disputes or Meta support questions); add a configurable purge window for `PreparedImages` only, since they are derived JPEG files that can be regenerated from the source photo and the original planner photo is preserved separately. | Indefinite audit retention costs little storage; indefinite prepared-image retention costs more and duplicates the original photo's content without adding evidence value once a job is terminal. |
| Whether Facebook ever uses native scheduling instead of application-side scheduling | Keep application-side only (current D3) vs add native `scheduled_publish_time` behind the same `IFacebookGateway.PublishPhotoAsync` interface | Keep application-side only for G2 and G3; native scheduling needs its own reconciliation read (scheduled posts) that has not been exercised, and the interface already reserves a `scheduledUtc` field so adding it later needs no Domain change. | Application-side scheduling is one consistent path across both platforms with one cancel/edit behavior; native scheduling would survive a longer application outage without a missed-post decision, but doubles the reconciliation surface. |
| Crop vs letterbox/pad default when an image is out of Instagram's aspect-ratio range | Offer both as explicit Owner choices with no default (current design, Req 12.7/Media preparation) vs pre-select one as the default suggestion | Offer both with no pre-selected default, because the "no automatic cropping without Owner approval" instruction treats this as an Owner decision each time, and pre-selecting one risks the Owner accepting a pre-filled choice without reviewing it. | No default keeps every out-of-range image an explicit Owner decision; a pre-selected default (for example, letterbox, which never discards image content) would be faster for the Owner but risks rubber-stamping a crop that loses part of the photo. |
| Key-ring backup location | Same backup destination as the database/media backup (`deploy/backup`) vs a separate, more restricted location | Separate from the database/media backup destination: the runbook already treats media and database backups as the routine nightly set, while the key ring (like the TLS certificate) is a smaller, higher-sensitivity artifact better suited to the Owner's existing secure offline backup practice for the TLS certificate, backed up on key rotation and before any host migration rather than nightly. | A shared backup destination is simpler to operate but mixes a high-sensitivity secret into the same rotation as routine data backups; a separate location adds one more thing for the Owner to maintain but limits exposure if the routine backup destination is ever compromised. |
