# Design Document

## Dependency on G1 and G2

G3 depends on `docs/meta-publishing-eligibility.md` (G1) and `.kiro/specs/social-publishing-g2` (G2), both present on `main`. G2 code is built against fakes in increments A to F, and its group 7 holds the real-Meta work. G3 code starts after G2 A to F is merged and, for the enum below, after G2-A3 is merged; G3 live activities start after the preconditions checklist in `requirements.md` is signed. Research for this design was a read of those documents and the repository; no Meta page was fetched and no call was made. Meta facts below are cited from G1 (read 2026-12-13) and marked as such. Activities that depend on a Meta fact G1 left open carry a documentation re-read task before they run.

`HoldReason` is the publishing-specific enum established in G2 increment A3 (G2 task 1.20), with the existing values `MissedPost`, `StaleContent` and `ImageChecksumMismatch` and the rest per the G2 design. G3 does not create or redefine it. G3 task 1.1 appends the single value `PlatformDisabled` to that enum. `PlatformDisabled` is the hold reason for every gate-denied hold in G3 (mode, publishing flag, stage cap and a missing supervised authorization); the specific gate reason is recorded in the audit entry and shown to the Owner from it.

## Overview

G2 produces a publishing pipeline that works against fakes and refuses to touch Meta unless publishing is enabled. G3 turns the real adapters on, one platform at a time, under Owner control. The design adds five small mechanisms and a body of procedure:

1. An authorization gate in front of every real Meta request. A call goes out only under a recorded Owner authorization that names the call, or as a standing publish-path call after a recorded rollout decision.
2. An absolute emergency shutdown. When a platform's effective mode is Off, no content-creating call goes out for it, whatever authorization exists. Reads and cleanup deletes stay possible only under narrow, listed rules.
3. Per-platform publishing modes (Off, ControlledTestOnly, Enabled) with an instant kill switch, layered on G2's global `PublishingEnabled`.
4. A rollout stage policy (S0Off, S1Verification, S2FacebookSupervised, S3InstagramSupervised, S4Steady) with evidence-based entry conditions, a seven-day window and three clean supervised posts per platform, and unconditional rollback. During a platform's supervised stage each real post needs a post-specific authorization bound to that exact post.
5. An evidence recorder that builds redacted, allowlisted records, stores them through the G2 audit service and formats them for the Owner to paste into the repository documents. A small pure policy warns about Meta token expiry at 30, 7 and 1 day.

The remaining work is a Live Activity Catalogue (the exact calls each live task may make), runbooks, and Owner-gated tasks that run the catalogue's activities in a fixed order: read-only baseline, Instagram container test, Facebook controlled test, Facebook reconciliation rehearsal on that test post, Facebook cleanup and probes, Instagram controlled test, Instagram reconciliation rehearsal, Instagram cleanup, visibility and Live-mode decision, then supervised rollout and a two-destination partial-failure validation.

### Hard constraints

- No live call without a recorded authorization or, on the publish path, a recorded rollout decision and a permitting mode.
- An Off effective mode (including a disabled `PublishingEnabled`) blocks every content-creating call. No record, standing permission or earlier decision overrides it.
- No authorization lasts more than 240 minutes. The limit is a Domain constant, and configuration can only lower it.
- Live mode is never switched by code. The Owner switches it in the Meta dashboard if and when the Owner approves.
- Server code writes no repository file. The Owner pastes formatted evidence into documents.
- Every G3 code task is tested against fakes. No automated test contacts Meta.
- Owner-only on the server. No new public route.
- Routine content creation and scheduling gain no step. The Planner approval panel is unchanged.

### Owner decisions applied (2026-12-13)

| # | Decision | Where it shows in this design |
|---|---|---|
| D1 | Separate Facebook test Page, preferably a separate Instagram test account, created only when integration testing is ready | Test content and targets; precondition P17; task 4.1 |
| D2 | Explicit Owner approval for every controlled test and supervised post; the G2 approval alone in steady state | Post-specific authorization; reuse section; no change to the approval panel |
| D3 | Development mode until visibility testing is complete; Live mode needs separate approval and manual execution | Visibility test method; task 4.14 |
| D4 | Seven days and three clean supervised posts per platform before leaving its supervised stage | Rollout policy; observation window policy; Property 7 |
| D5 | Token warnings at 30, 7 and 1 day, deduplicated, with the short-lifetime rule | Credential expiry warning policy; Property 11 |
| D6 | No unpublished-post probe | None specified; Requirement 23.8 |
| D7 | Authorization validity never above 240 minutes | Authorization limits; Property 10 |
| D8 | Instagram cleanup manual unless documentation and a verification establish a delete | Test content and cleanup; LA-07 lists no delete |

### Key decisions

| # | Decision | Rationale | Alternative and when to revisit |
|---|---|---|---|
| DD1 | The authorization gate is a pure policy in Domain, enforced by a `DelegatingHandler` that every real adapter's `HttpClient` includes. | The gate sits at the one place every request passes, so a new adapter method cannot bypass it. The decision is unit and property testable. | Gate in each use case. Rejected: easy to miss one call site. |
| DD2 | Adapters describe each request with a `LiveCallDescriptor` (method, endpoint template constant, platform, target fingerprint, object kind, and content facts for a content-creating call) passed through `HttpRequestMessage.Options`. The call class comes from the catalogue, not from the caller. The gate never parses URLs. | URLs carry identifiers and sometimes tokens. A template constant is safe to log and compare. A caller cannot label a creating call as a read. | Parse the URI. Rejected: fragile and leaks identifiers into the decision path. |
| DD3 | Two ways to allow a call: an Active authorization record that covers it, or a Standing_Call under a permitting mode and a rollout decision. Deletion, permission requests, token exchange, discovery and anything outside the catalogue are never standing. | Normal operation needs hundreds of small calls that cannot each wait for the Owner. Dangerous or rare calls stay individually authorized. | Per-call authorization for everything. Rejected: unusable during steady operation. |
| DD4 | Effective mode is the lower of a host-configured ceiling and an Owner-set runtime mode, and Off while G2's `PublishingEnabled` is false. | Raising publishing needs two independent actions (host configuration and an Owner action with an authorization reference). Lowering needs one click. | Single flag. Rejected: one mistaken change could enable publishing. |
| DD5 | The kill switch is database-backed and read before every request without caching. | A cached or configuration-based switch could allow a call after the Owner pressed it. | Configuration reload. Rejected: needs a deploy or restart. |
| DD6 | Controlled tests use the normal G2 approval, preparation, scheduling and publishing path. A test is identified by its caption starting with the Test_Label, which the content policy checks at approval. There is no flag on the approval and no field in the Planner approval panel. | A test through a special path proves little. Deriving the test from the label needs no change to the G2 snapshot or the UI. | A flag on the approval. Rejected: changes the G2 snapshot hash and the approval panel. |
| DD7 | Partial-failure validation induces the Instagram hold with the kill switch, not a Meta failure. | The behavior under test (never repeat a succeeded platform) is decided in the application. Forcing a platform failure would risk the account for no extra evidence. | Forge timeouts on the live platform. Rejected. |
| DD8 | Evidence is built by an allowlist, not by scrubbing raw output. | A scrubber misses a pattern. An allowlist cannot copy a field it does not know. | Scrub-only. Rejected. |
| DD9 | Test targets are Owner-designated per activity: a separate test Page and, preferably, a separate Instagram test account. | Dev-mode visibility is an app-level behavior in Meta's description, so a test Page answers it without exposing followers. `FacebookPageId` is already an option. | Real accounts only. Allowed when the Owner records the reason (Requirement 7.6). |
| DD10 | Instagram test cleanup is manual. LA-07 lists no delete call. | G1 does not establish an Instagram media delete endpoint. A delete is added only after official documentation and a recorded verification, through an Owner-approved catalogue amendment. | Depend on an API delete. Rejected without evidence. |
| DD11 | Container expiry is observed by a status read after 24 hours, never by publishing. | Publishing a container that has not expired would create a post. | Attempt publish. Rejected. |
| DD12 | The emergency shutdown rule is evaluated before any authorization record. An Off platform allows no content-creating call. | An authorization written earlier must never defeat a kill switch pressed later. | Let an Active record override Off. Rejected. |
| DD13 | A supervised post needs a post-specific authorization bound to its approval, destination, content hash, image checksum, planned time and window. The authorization is an execution permit, not a second approval. | A standing permission could otherwise publish a post the Owner did not watch. The G2 snapshot stays the only content approval. | Rely on the standing call permission. Rejected. |
| DD14 | Evidence records, call attempts and reviews are audit entries written through the G2 `PublishingAuditService`. G3 has no second audit store. | The G2 audit table is already append-only, redacted and retained indefinitely. | Separate evidence and attempt tables. Rejected: duplicates a G2 facility. |
| DD15 | The 240-minute authorization maximum is a Domain constant. The option can only lower it. | A configuration error must not be able to create a long-lived authorization. | An option with a wide range. Rejected. |
| DD16 | The reconciliation rehearsal runs against the existing test post before cleanup, within the cleanup deadline. | A second test post only for reconciliation is an extra public post. | Re-create a post. Allowed only when the original is gone and the Owner records why. |
| DD17 | Token expiry warnings come from a pure policy that fires a threshold only when the credential's lifetime at issue exceeded it, and records one notice per threshold per issue. | A 1-hour token must not fire 30-day and 7-day warnings, and a restart must not repeat a warning. | One fixed warning window (the G2 option). Kept for the connection state only. |

## Architecture

```mermaid
flowchart LR
    Owner[Owner browser] -->|Owner-only API| Api[PenguinPlank.Api]
    Api --> App[Application use cases]
    App --> Domain[Domain policies]
    App --> Stores[(SQL Server stores)]
    App --> Ports[Meta gateway ports - G2]
    Ports --> Adapters[Real Meta adapters - G2 7.1]
    Adapters --> Handler[AuthorizationGateHandler]
    Handler --> Guard[LiveCallGuard]
    Guard --> Gate[LiveCallAuthorizationPolicy - pure]
    Guard --> Stores
    Handler -->|permitted only| Meta[(Meta Graph API)]
```

```mermaid
sequenceDiagram
    participant O as Owner
    participant UI as Live verification page
    participant A as LiveAuthorizationService
    participant P as Publisher or activity runner
    participant H as AuthorizationGateHandler
    participant G as LiveCallAuthorizationPolicy
    participant M as Meta
    O->>UI: Record authorization (activity or post, calls, target, doc reference)
    UI->>A: Create record (Owner only)
    A-->>O: Active until validity end (240 minutes at most)
    P->>P: Re-read effective mode immediately before a content-creating call
    P->>H: Request with LiveCallDescriptor
    H->>G: Decide(descriptor, records, modes, rollout, now)
    Note over G: 1 classify call; 2 emergency shutdown first; 3 mode and records
    alt allowed
        H->>H: Consume count and write audit entry (one unit of work)
        H->>M: Send request
        M-->>H: Response (a switch pressed after this point does not cancel the call)
    else denied
        H-->>P: LiveAuthorizationRequired, nothing sent
        H->>H: Audit entry (template and reason only)
    end
```

Order of evaluation inside `LiveCallAuthorizationPolicy.Decide`:

```mermaid
flowchart TD
    S[Descriptor] --> C{Call class from catalogue}
    C -->|not in catalogue| X[Deny NotInCatalogue]
    C -->|content-creating| E{Platform under Emergency_Shutdown?}
    E -->|yes| D1[Deny EmergencyShutdown - no record is read]
    E -->|no| M{Effective mode}
    M -->|ControlledTestOnly| T[Need controlled-test content and an Active matching record]
    M -->|Enabled| SV{Platform in its supervision stage?}
    SV -->|yes| PA[Need matching Post_Authorization]
    SV -->|no| ST[Standing call and rollout decision]
    C -->|diagnostic read| R{Active record lists the read?}
    R -->|yes| A1[Allow - any mode, count consumed]
    R -->|no| R2[Standing read only when mode is not Off]
    C -->|cleanup delete| DL{Active record lists the delete for a Pending ledger object?}
    DL -->|yes| A2[Allow - any mode, never standing]
    DL -->|no| D2[Deny]
    C -->|permission or exchange| PE{Active LA-02 record?}
    PE -->|yes| A3[Allow]
    PE -->|no| D3[Deny]
```

Authorization record states:

```mermaid
stateDiagram-v2
    [*] --> Active: Owner records
    Active --> Consumed: all call counts used
    Active --> Expired: validity end passes
    Active --> Revoked: Owner revokes
    Consumed --> [*]
    Expired --> [*]
    Revoked --> [*]
```

Rollout stages:

```mermaid
stateDiagram-v2
    [*] --> S0Off
    S0Off --> S1Verification: preconditions signed, drill recorded
    S1Verification --> S2FacebookSupervised: Facebook tests passed, rehearsal and cleanup recorded, visibility recorded
    S2FacebookSupervised --> S3InstagramSupervised: Instagram test passed, full Facebook window (7 days) and 3 clean Facebook posts
    S3InstagramSupervised --> S4Steady: full Instagram window (7 days), 3 clean Instagram posts, partial-failure verified, Owner sign-off
    S4Steady --> S3InstagramSupervised: rollback
    S3InstagramSupervised --> S2FacebookSupervised: rollback
    S2FacebookSupervised --> S1Verification: rollback
    S1Verification --> S0Off: rollback
    S4Steady --> S0Off: rollback
    S3InstagramSupervised --> S0Off: rollback
    S2FacebookSupervised --> S0Off: rollback
```

Layering follows `.kiro/steering/coding-standards.md`. G3 code lives in `PenguinPlank.Domain.Marketing.Publishing.Live`, `PenguinPlank.Application.Marketing.Publishing.Live`, `PenguinPlank.Infrastructure.Marketing.Publishing.Live`, Owner-only endpoints in `PenguinPlank.Api`, contracts in `PenguinPlank.Contracts`, and the typed client and pages in `PenguinPlank.Web`.

## Reuse of G2 and new components

| G2 facility | Use in G3 | New in G3 |
|---|---|---|
| `PublishingAuditService` and `PublishAuditEntries` (append-only, redacted, indefinite retention) | Stores authorization events, call attempts and denials, evidence records, reviews, rollout decisions' audit lines and warning notices' audit lines | Nothing. No second audit store |
| `ApprovalService` and the Approval_Snapshot (immutable, content hash) | The only content approval. A Post_Authorization and a Controlled_Test authorization bind to its id and hash. Steady state uses it alone | A hook that applies the test content policy when a caption starts with the Test_Label. No new field or UI step |
| Status machine, retry policy, lease and fencing, `ReconcilerService`, outcome-unknown handling | Handle in-flight calls and rehearsal. G3 adds no status | The value `PlatformDisabled` on the G2 `HoldReason` |
| `SchedulerService`, `PublisherService` | Consult the mode policy and re-read the mode before each content-creating call | Calls into the new policies |
| `PublishingRedactor` | Used inside the Evidence_Redactor and for owner-facing messages | The allowlist projection |
| `TokenExpiryPolicy`, certificate warnings, `TokenMonitorService` | Unchanged. Connection state and certificate warnings stay as G2 defines them | `CredentialExpiryWarningPolicy` for the 30, 7 and 1 day Meta token notices |
| Owner-only API conventions, idempotency, ProblemDetails, typed client sender | Reused for the new routes | The routes in this document |
| `IFacebookGateway`, `IInstagramGateway` | Already carry publish, status, quota and recent reads | A cleanup port for the Facebook delete and an existence read, and a read-back port |
| Planner approval panel (G2-F) | Unchanged | Nothing |

New components: the authorization gate and handler, call classification, authorization records and their budgets, post authorization binding, platform mode state and policy, rollout policy and store, observation window policy, controlled test content policy, cleanup policy and ledger, the evidence redactor and formatter, the credential expiry warning policy and its notice store, the Owner-only routes and the Live_Verification_Page.

## Components and Interfaces

### Domain (pure, unit and property tested)

| Type | Behavior |
|---|---|
| `LiveActivityId` and `LiveActivityCatalogue` | The catalogue below as data: for each activity the purpose, `AllowedCallTemplate` list (method, endpoint template constant, resource scope, call class, maximum count), maximum validity, data touched, evidence questions, abort path and cleanup path. A catalogue validation test fails when a call classified as a read or delete is also content-creating, or when an entry lists a content-creating call as allowed under shutdown. |
| `LiveCallClass` | Enum: ContentCreating, DiagnosticRead, CleanupDelete, PermissionRequest, TokenExchange. `LiveCallClassifier.Classify(method, template)` reads the catalogue and returns the class, or NotInCatalogue. |
| `LiveCallDescriptor` | Record: `Method`, `EndpointTemplate`, `Platform`, `TargetFingerprint` (a SHA-256 of the configured identifiers, never the identifiers), `ObjectKind`, `ObjectRef` (an opaque ledger id for delete calls), `ContentFacts` (null unless content-creating): `ApprovalId`, `ContentHash`, `PreparedImageSha256`, `PlannedAtUtc`, `IsControlledTest`. |
| `AuthorizationLimits` | Constant `HardMaximumMinutes = 240`. `EffectiveMaximum(optionMinutes, entryMaximumMinutes)` is the lowest of the three. `ValidateOption(minutes)` fails for a value above 240 or below 15. Options can only lower the maximum. |
| `AuthorizationRecord` and `AuthorizationCallBudget` | Immutable record: id, kind (Activity or Post), activity, calls with `Remaining`, target fingerprint, bound approval id and content hash (post activities and Post_Authorizations), prepared-image SHA-256 and planned time (Post_Authorizations), cleanup deadline (test posts), validity start and end, document reference, `State`. |
| `LiveCallAuthorizationPolicy.Decide` | Inputs: descriptor, active records, `PlatformModeState` for the target platform, current `RolloutDecision`, `StandingCallCatalogue`, publishing flag, now. Output: `LiveCallDecision.Allowed(Via: Authorization(recordId) or Standing)` or `Denied(reason)`. Evaluates in the order of the flowchart: classify, then emergency shutdown, then mode and records. Reasons: NotInCatalogue, EmergencyShutdown, NoAuthorization, Expired, Consumed, Revoked, TargetMismatch, ContentHashMismatch, ValidityExceedsMaximum, ModeTestOnly, NotControlledTest, NoRolloutDecision, NotStanding, PostAuthorizationRequired, PostBindingMismatch(field), WindowOutsideValidity, ObjectNotInLedger. Deletion, permission, exchange, discovery and non-catalogue calls are never `Standing`. A record whose validity is longer than 240 minutes allows nothing. |
| `EmergencyShutdownPolicy.IsUnderShutdown` | True when `PlatformModePolicy.Effective` is Off for the platform, including while the publishing flag is false. Used first by `Decide` and by the Publisher's pre-call re-read. |
| `PostAuthorizationPolicy.Check(record, jobFacts, now)` | Returns Match or `Mismatch(field)` for approval id, destination fingerprint, content hash, prepared-image SHA-256, planned time, or window (now outside the validity, or the planned time outside the window, or a window longer than 240 minutes). `SupervisionRequired(stage, platform)` is true for Facebook in S2FacebookSupervised and Instagram in S3InstagramSupervised. |
| `AuthorizationLedger.Consume` | Returns the record with one count of the matching template reduced, and `Consumed` when all counts are zero. Never returns a negative count. A Post_Authorization has one count per content-creating template of one publication. |
| `StandingCallCatalogue` | The publish-path calls: Facebook photo publish, Page recent posts read, post read-back, Page token read for the configured Page; Instagram `content_publishing_limit` read, container creation, container status read, container publish, recent media read, media read-back; token validity reads (`debug_token`, `me/permissions`). Content-creating standing calls are subject to the shutdown rule and, in a supervision stage, to Post_Authorization. |
| `PlatformMode`, `PlatformModePolicy` | `Effective(ceiling, runtime, publishingEnabled)` returns the lower mode and Off while publishing is disabled. `AllowsJob(effective, isControlledTest)`: Off none, ControlledTestOnly only test jobs, Enabled all. `CanRaise(runtime, target, ceiling, authorizationReference)`. |
| `RolloutStage`, `RolloutEvidence`, `RolloutMinimums`, `RolloutStagePolicy` | `RolloutMinimums` holds `ObservationWindowDays = 7` and `CleanSupervisedPosts = 3` as constants; options can only raise them. `Evaluate(current, requested, evidence, now)` returns allowed or the list of unmet conditions. Up moves go one step only. Down moves always pass. `ModeCap(stage, platform)` returns the highest mode a stage permits. |
| `ObservationWindowPolicy` | `IsComplete(stageStartedUtc, lastDefectResetUtc, windowDays, cleanPostsSinceReset, postsRequired, reviewRecordedUtc, now)`: true only when the window days (at least 7) have passed since the later of the stage start and the last reset, at least the required clean posts (at least 3) have ended since that same point, and a review was recorded after the window ended. |
| `DefectCategory` | DuplicatePost, WrongTime, ContentDiffersFromSnapshot, UnresolvedOutcomeUnknown, UnsurfacedTokenOrPermissionFailure, KillSwitchNotEffective. |
| `ControlledTestContentPolicy` | `IsControlledTest(caption, testLabel)` is true when the caption starts with the label. `Check` requires, for such a caption, no URL, mention, hashtag, price pattern or contact pattern, and an image hash on the approved list. Returns a `Result` naming the violated rule. |
| `TestPostLedgerEntry`, `CleanupState`, `CleanupPolicy` | `IsDeleteAllowed(entry, authorization)` is true only for a ledger entry bound to the authorization whose state is Pending. `Next(state, event)` for the cleanup state machine. `DeadlineFor(publishedAtUtc, cleanupMinutes, validityEndUtc)` returns the earlier of the two times. |
| `CredentialExpiryWarningPolicy.Evaluate(issuedAtUtc, expiresAtUtc, thresholdsDays, alreadyFired, now)` | Returns the notices to fire. A threshold is eligible only when `expiresAt - issuedAt` is greater than that many days. It is due when `now >= expiresAt - threshold`. A due, eligible threshold that has not fired fires once. When several are due at the same evaluation, only the smallest fires and the larger ones are marked superseded. When `expiresAt - issuedAt` is one day or less, one `ShortLived` notice fires and no threshold is eligible. After `expiresAt` nothing fires. |
| `LiveEvidenceRecord`, `LiveEvidenceRedactor.Build`, `LiveEvidenceMarkdownFormatter.Format` | The allowlist projection and the run block formatter. |
| `ErrorCode.LiveAuthorizationRequired = 38` | Appended after `ReconciliationRequired = 37`. Maps to HTTP 409. A pinning test extends the G2 one. |
| `HoldReason.PlatformDisabled` | Appended to the G2-A3 `HoldReason` enum. Not defined here. |

### Application (use cases and ports)

Every use case takes an `ActorContext` and returns `Result` or `Result<T>`. Every I/O method takes a `CancellationToken`.

| Item | Detail |
|---|---|
| `ILiveAuthorizationStore` | `CreateAsync(record, ct)`, `GetActiveAsync(ct)`, `TryConsumeAsync(recordId, template, attemptId, ct)` (one conditional update that reduces the count, returning `NotAvailable` when the count is zero or the record is no longer Active), `RevokeAsync`, `ExpireDueAsync`. |
| `IPlatformModeStore` | `GetAsync(platform, ct)`, `SetRuntimeModeAsync(platform, mode, actor, authorizationRef, ct)` (single committed write). |
| `IRolloutStore` | Current stage, `RolloutDecision` history, evidence flags, defect history. |
| `ITestPostLedgerStore` | Ledger entries and cleanup state. |
| `IPreconditionStore` | The 17 checklist confirmations with dates. |
| `ICredentialWarningStore` | `GetFiredAsync(platform, issueKey, ct)` and `TryRecordAsync(platform, issueKey, thresholdDays, state, ct)` (insert that fails on the unique key, so a second writer cannot duplicate a notice). |
| `IPublishAuditReader` | A narrow read over G2 `PublishAuditEntries` by event type and reference, used to read evidence reviews and attempt counts. G3 reuses the G2 history read where it already exists. |
| `ILiveCallGuard` | `AuthorizeAsync(LiveCallDescriptor, ct)` returns `Result<LiveCallPermit>`. Reads the active records, the runtime mode (uncached), the rollout decision and the clock, calls the policy, consumes on an authorization path in the same unit of work as the audit entry, and writes an audit entry on denial. Fails closed when a store is unavailable. |
| `LiveAuthorizationService` | `RecordActivityAsync` validates against the catalogue (calls, counts, `AuthorizationLimits.EffectiveMaximum`, target, bound approval and hash). `RecordPostAsync(approvalId, destination, window, documentReference)` fills the bound values from the stored approval and prepared image and requires a window of at most 240 minutes that contains the planned time. `RevokeAsync`, `ListAsync`. Owner only. |
| `PlatformModeService` | `SetModeAsync`, `KillSwitchAsync(platform or both)`, `GetEffectiveAsync` (uncached). |
| `RolloutService` | `RecordDecisionAsync(requestedStage, evidenceRefs, authorizationRef)` runs `RolloutStagePolicy`; `RecordDefectAsync` resets the window and the clean-post count; `ReviewWindowAsync`. |
| `PreconditionService` | `ConfirmAsync(item)`, `GetStatusAsync`. |
| `LiveEvidenceService` | `CompleteActivityAsync(activityId, rawResults)` builds the record through `LiveEvidenceRedactor`, writes it through `PublishingAuditService` (split into numbered parts when it exceeds the audit entry length), and returns the formatted run block. `ReviewAsync` writes a review audit entry. |
| `TestPostCleanupService` | `StartCleanupAsync(ledgerId)` verifies `CleanupPolicy`, checks that the verification reads and the rehearsal for the object are recorded or the deadline has arrived, calls `IFacebookCleanupGateway.DeletePostAsync` through the guard, reads the object back and sets Deleted only when it is gone. `RecordManualDeletionAsync`. |
| `ReconciliationRehearsalService` | Seeds a test job in Outcome_Unknown with the remote id withheld against the existing test post, runs the G2 `ReconcilerService`, and returns the outcome and the smallest successful window. Read calls only. Returns Incomplete when the cleanup deadline arrives first. |
| `CredentialWarningService` | Runs `CredentialExpiryWarningPolicy` for the Meta token, records the notices through `ICredentialWarningStore` and the audit service, and feeds the banner and the optional notification. Makes no Live_Call. |
| `MonitoringReadService` | Builds the Monitoring_Panel from stored state. Makes no Live_Call. |
| `IFacebookCleanupGateway` (new port) | `DeletePostAsync(objectRef, pageToken, ct)` and `GetObjectExistsAsync(objectRef, pageToken, ct)`. Real adapter in the G3 gated tasks; fake in tests. |
| `IPublishReadBackGateway` (new port) | `GetFacebookPostAsync(postId)` and `GetInstagramMediaAsync(mediaId)` returning mapped facts only (exists, created time, caption hash, media type). |
| Changes to G2 types | `HoldReason.PlatformDisabled` appended (to the G2-A3 enum). `PublisherService` and `SchedulerService` consult `PlatformModePolicy.AllowsJob` before claiming a job and `PublisherService` re-reads the effective mode immediately before each content-creating call. `ApprovalService.ApproveAsync` applies `ControlledTestContentPolicy` to captions that start with the Test_Label. Real adapters set the `LiveCallDescriptor` on each request. No change to `ApprovalContent` and no change to the Planner approval panel. |

### Infrastructure

- `AuthorizationGateHandler : DelegatingHandler` reads the `LiveCallDescriptor` from `HttpRequestMessage.Options`, calls `ILiveCallGuard`, and returns a synthetic failure response without sending when denied. A request without a descriptor is denied. A request is treated as sent once the guard has allowed it; a kill switch committed after that point does not cancel it and the call follows the G2 outcome rules.
- EF stores for the tables below. `TryConsumeAsync` is a single conditional `UPDATE ... WHERE Remaining > 0 AND State = 'Active'` in the same transaction as the audit entry.
- Real adapters for the two new ports, created in the gated tasks and tested against canned responses.

### API (all `OwnerOnly`, under `/api/v1/social-publishing/live`)

| Route | Notes |
|---|---|
| `GET /status` | Rollout stage, Effective_Mode per platform, preconditions, active authorizations, Test_Post_Ledger, visibility, latest evidence. No token. |
| `POST /authorizations` | Idempotency-Key. Body: activity id, calls, target designation, approval id (controlled tests), document reference, validity end. |
| `POST /authorizations/post` | Idempotency-Key. Body: approval id, destination, validity window, document reference. The server fills the bound values. |
| `POST /authorizations/{id}/revoke` | Idempotency-Key. |
| `PUT /preconditions/{item}` | Records a confirmation. |
| `POST /mode` | Sets a runtime mode. Raising needs an authorization reference. |
| `POST /kill-switch` | Body: platform or all. Idempotency-Key. No other fields. |
| `POST /rollout/decisions` | Requested stage, evidence references. |
| `POST /rollout/defects`, `POST /rollout/window-review` | Defect category; window review. |
| `GET /evidence`, `POST /evidence/{id}/review` | List with formatted run blocks, mark reviewed. |
| `POST /test-ledger/{id}/cleanup`, `POST /test-ledger/{id}/manual-deletion` | Cleanup under an authorization; manual deletion record with time. |
| `POST /rehearsal/run` | Runs the reconciliation rehearsal under an authorization reference. |
| `GET /monitoring` | Monitoring_Panel read model, including credential warnings. |

### Web

| Item | Detail |
|---|---|
| Live_Verification_Page | One Owner-only page, separate from the Planner and from the connection page, with: rollout stage and unmet conditions, platform modes, authorization form and list (activity and post), preconditions checklist, evidence list with the formatted run block and a Copy button, Test_Post_Ledger with Cleanup_Deadlines, supervision screen, monitoring panel. |
| Planner approval panel | Unchanged. No field, button or step is added. A test is recognized by its caption label. |
| Banner | Shown on every Owner page after a Failed, Held or Outcome_Unknown job, a Kill_Switch activation or a credential warning, until acknowledged. |
| Kill_Switch | One button, confirm-free by design, in the Owner header so that it appears on the Planner page, the connection page and the Live_Verification_Page. |
| Layout | Bootstrap markup like other forms, no sideways scroll at 390 px. |

### Configuration

```json
"SocialPublishing": {
  "Facebook":  { "MaximumMode": "Off" },
  "Instagram": { "MaximumMode": "Off" },
  "Live": {
    "TestLabel": "[TEST - please ignore]",
    "AuthorizationMaxMinutes": 240,
    "TestCleanupMinutes": 60,
    "MaxFacebookProbeUploads": 4,
    "ObservationWindowDays": 7,
    "SupervisedPostsRequired": 3,
    "MetaTokenWarningDays": [30, 7, 1]
  }
}
```

Defaults and ranges: modes Off, ControlledTestOnly or Enabled; `AuthorizationMaxMinutes` 15 to 240 (a value above 240 fails startup; the Domain constant is 240 and the option can only lower it); `TestCleanupMinutes` 15 to 120; `MaxFacebookProbeUploads` 1 to 6; `ObservationWindowDays` 7 to 60 (the minimum is a Domain constant); `SupervisedPostsRequired` 3 to 10 (the minimum is a Domain constant); `MetaTokenWarningDays` distinct whole numbers from 1 to 60. Validation fails startup with a message that names the option. Host configuration holds the ceilings. The Owner changes a ceiling only by changing the host configuration and restarting, which is deliberate. The certificate warning days stay in the G2 option `CertificateExpiryWarningDays` (60, 30, 7).

## Data Models

Migration `AddSocialPublishingLive` (additive; not applied to the dev database by any task; the Owner backs up first). Restrict-delete everywhere, with the repo's audit-interceptor conventions. G3 adds no evidence table and no attempt table: both are G2 audit entries.

| Table | Purpose and key columns |
|---|---|
| `LiveAuthorizations` | Id, Kind (Activity or Post), ActivityId, TargetFingerprint, ApprovalId (nullable), ContentHash (nullable), PreparedImageSha256 (nullable), PlannedAtUtc (nullable), CleanupDeadlineUtc (nullable), ValidFromUtc, ValidUntilUtc, DocumentReference, State, CreatedBy, CreatedAtUtc, AbortPath, CleanupPath. Check constraint: `ValidUntilUtc - ValidFromUtc` at most 240 minutes. Trigger: UPDATE allowed only on State; DELETE rejected. |
| `LiveAuthorizationCalls` | AuthorizationId, Method, EndpointTemplate, ResourceScope, MaxCount, Remaining. Trigger: only Remaining may decrease. |
| `PlatformModeStates` | Platform, RuntimeMode, ChangedAtUtc, ChangedBy, AuthorizationRef. One row per platform. |
| `RolloutDecisions` | Append-only: Id, FromStage, ToStage, EvidenceRefs, AuthorizationRef, DecidedBy, DecidedAtUtc. |
| `RolloutDefects` | Append-only: Id, Stage, Platform, Category, RecordedAtUtc, ResolvedAtUtc. |
| `PreconditionConfirmations` | Item, ConfirmedAtUtc, ConfirmedBy, Note (redacted). |
| `TestPostLedger` | Id, AuthorizationId, Platform, ObjectKind, ObjectRefHash, CreatedAtUtc, CleanupDeadlineUtc, CleanupState, CleanupRecordedAtUtc. The remote identifier is stored in the existing G2 `PublishEvidence` or job row, not duplicated here; the ledger links by an opaque id. |
| `CredentialWarningNotices` | Id, Platform, IssueKey (the credential's issue time), ThresholdDays (0 for the short-lived notice), State (Fired or Superseded), AtUtc. Unique index on (Platform, IssueKey, ThresholdDays). Append-only. |
| `PublishAuditEntries` (G2) | Receives G3 audit events (authorization recorded or revoked, call attempt, denial, evidence record, evidence review, rollout decision, defect, mode change, warning notice). No schema change. |
| `PublishJobs` (G2) | `HoldReason` column gains the value `PlatformDisabled` from the G2-A3 enum. No new column. |

The issue time of the Meta token is the time of the G2 connect or renewal. If the G2 connection row does not already store it, task 2.2 adds one nullable `TokenIssuedAtUtc` column to that row.

Not stored anywhere: tokens, app secret, authorization code, raw Meta responses, full URLs, usernames, numeric Page or Instagram identifiers in evidence.

## Live Activity Catalogue

Every row is one or more Owner-gated tasks. "Allowed calls" are upper bounds. A call not listed is denied. IDs in endpoint templates are placeholders. `v27.0` is the Graph version observed in G1 and is read from `GraphApiVersion`. Every authorization is also limited by `AuthorizationLimits` (240 minutes at most); the column "Max validity" is the catalogue entry's own limit.

| Activity | Task | Max validity (min) | Purpose | Allowed calls | Data touched | Evidence | Abort and cleanup |
|---|---|---|---|---|---|---|---|
| LA-00 Preconditions and drill | 4.1, 4.2 | n/a | Confirm readiness, rehearse kill switch and fallback | None to Meta | Owner configuration, a test job in the app | Checklist dates, drill result | Revert stage to S0Off |
| LA-01 Read-only baseline | 4.3 | 60 | Page token route and tasks, Page and Instagram reads, quota, recent-post reads. Run once for the real Page and once for the test Page (a separate authorization each) | `GET debug_token` x1; `GET me/permissions` x1; `GET me/accounts?fields=id,name,tasks` x2; `GET {business}/owned_pages` x1 and `client_pages` x1; `GET {page}?fields=id,instagram_business_account` x2; `GET {page}?fields=access_token` x1; `GET {page}` tasks read x1; `GET {ig}?fields=id` x1; `GET {ig}/content_publishing_limit` x1; `GET {page}/posts?limit=5&fields=id,created_time` x1; `GET {ig}/media?limit=5&fields=id,timestamp` x1 | Nothing created. Tokens stay in the vault | Token types, scopes, Page tasks, route outcome, quota figures, empty or non-empty baselines | Revoke authorization. No cleanup |
| LA-02 Permission request (conditional) | 4.5 | 30 | Only if LA-03 evidence shows `ads_read` or `ads_management` is needed | OAuth dialog x1; code exchange x1; long-lived exchange x1; `GET me/permissions` x1 | Connection scopes | Scopes before and after | Disconnect and reconnect with the previous scopes |
| LA-03 Instagram container test | 4.4 | 90 | Token compatibility part 1, container status behavior, ads necessity, delivery URL fetch | `GET {ig}/content_publishing_limit` x2; `POST {ig}/media` x2 (user token, then Page token only if the first fails with a token or permission error); `GET {container}?fields=status_code` x30 | One container (not published) per attempt, one delivery URL for a test image | Token accepted, status values, ready time, error codes, quota change, ads permission outcome | Revoke the delivery link; the container expires on its own; record the creation time for LA-04 |
| LA-04 Container expiry read | 4.6 | 30 | Observe the status after 24 hours | `GET {container}?fields=status_code` x3 | None | Status at age over 24 hours | None |
| LA-05 Facebook controlled test | 4.7, 4.9 | 120 | One single-photo test post through the production path, read-back, visibility checks, then (after LA-08) delete | Task 4.7: `POST {page}/photos` x1; `GET {post}?fields=id,created_time,message` x2; `GET {page}/posts?limit=5` x1. Task 4.9: `DELETE {post}` x1 | One post on the designated Test_Target | Post exists, caption hash match, visibility checks, delete result, read-back after delete | Delete by the Cleanup_Deadline; if delete fails, manual steps and Cleanup_State Failed |
| LA-06 Facebook format and size probes | 4.10 | 120 | Accepted formats and sizes | `POST {page}/photos` x4; `GET {post}` x4; `DELETE {post}` x4; `GET` read-back x4 | Up to four test posts, test Page only unless the reason is recorded | Accepted or rejected per image, error codes | Delete each before the next |
| LA-07 Instagram controlled test | 4.11, 4.13 | 120 | One single-photo test post: token compatibility part 2, quota counting, read-back, visibility checks, then (after LA-08) manual deletion | Task 4.11: `GET {ig}/content_publishing_limit` x2; `POST {ig}/media` x1; `GET {container}?fields=status_code` x30; `POST {ig}/media_publish` x1; `GET {media}?fields=id,timestamp,caption,media_type` x2; `GET {ig}/media?limit=5` x1. Task 4.13: no call; the Owner deletes in the Instagram app | One media object on the designated Test_Target | Token type accepted, quota_usage change, caption hash match, visibility checks | Manual deletion by the Owner by the Cleanup_Deadline, recorded with the time. No DELETE call is listed |
| LA-08 Reconciliation rehearsal | 4.8 (Facebook), 4.12 (Instagram) | 60 | Can an existing test post be found by fingerprint and window. Runs while the LA-05 or LA-07 post still exists, before its cleanup | Facebook: `GET {page}/posts?limit=25` x3. Instagram: `GET {ig}/media?limit=25` x3; `GET {container}?fields=status_code` x1 | None created | Match count, smallest window, delay to appear | None |
| LA-09 Post-Live-mode confirmation (conditional) | 4.15 | 120 | Re-test visibility after the Owner switched to Live mode | As LA-05 or LA-07 for one platform, with the same cleanup order | One test post | Visibility result | As LA-05 or LA-07 |
| LA-10 First supervised Facebook posts | 5.1 | 240 (per Post_Authorization) | Real scheduled posts under supervision, one Post_Authorization per post | `POST {page}/photos` x1 per Post_Authorization, plus standing reads and `GET {post}` read-back x2 | One real post per authorization | Planned vs actual time, read-back, exactly one object | Kill_Switch; delete only with a separate authorization |
| LA-11 First supervised Instagram posts | 5.3 | 240 (per Post_Authorization) | As LA-10 for Instagram | `POST {ig}/media` x1 and `POST {ig}/media_publish` x1 per Post_Authorization, plus standing reads and read-back | One real post per authorization | As LA-10 | Kill_Switch; manual deletion if needed |
| LA-12 Two-destination partial-failure validation | 5.4 | 240 | Partial-success and no-repeat behavior | Facebook standing calls under the rollout decision (Facebook has left supervision in S3); Instagram under a Post_Authorization; read-back of both objects | One approval with two Destinations | Per-platform states, exactly one object per platform | Kill_Switch |

Call classes in the catalogue: `POST {page}/photos`, `POST {ig}/media` and `POST {ig}/media_publish` are ContentCreating. Every `GET` row is a DiagnosticRead. `DELETE {post}` is CleanupDelete. The OAuth dialog and the code exchange are PermissionRequest, and the long-lived exchange is TokenExchange.

Rules while a platform is under Emergency_Shutdown (Effective_Mode Off):

| Class | Allowed? | Mode and authorization required | Never |
|---|---|---|---|
| ContentCreating | No | Not allowed in any record, standing permission or decision | Allowed by any record |
| DiagnosticRead | Only under LA-01, LA-04 or LA-08 | An Active record that lists the exact template with a remaining count and a matching target | Through the Standing path |
| CleanupDelete | Only under a record that lists it | An Active record, a Pending ledger object bound to that record, the record's validity not passed | Through the Standing path, for an object outside the ledger |
| PermissionRequest and TokenExchange | Only under LA-02 | An Active LA-02 record, in any mode | Content-creating |

Standing calls in LA-10 to LA-12 are allowed by Requirement 1.2(b). Read-back calls are Standing_Calls. For a platform in its supervision stage the content-creating calls need the Post_Authorization of Requirement 25. The Owner records each Post_Authorization on the Live_Verification_Page so that the Owner's approval of the specific post and time is in the audit log.

Documentation re-read task (no live call), before LA-05: the Owner or an agent reads Meta's current Page post and photo references, the Instagram media reference and the Live-mode and review requirements, and records the delete endpoints and permissions, the accepted Facebook image formats and limits as documented, and the Live-mode requirements, each with the page URL and the read date.

## Test content, targets and cleanup

- Test images: created for testing (a plain graphic with the text "Penguin Plank test image"), standard JPEG, within the Instagram limits (G1: JPEG, at most 8 MB, aspect ratio 4:5 to 1.91:1, width 320 to 1440 pixels), listed by SHA-256 in the settings page. A second image above 8 MB and a PNG exist only for the Facebook probes.
- Captions: `[TEST - please ignore] G3 verification <activity id> <date>`. No link, mention, hashtag, price or contact data. The label is what marks the approval as a controlled test.
- Designated test target (Owner decision D1): a separate Facebook test Page and, preferably, a separate Instagram professional test account. The Owner creates and configures them when integration testing starts (precondition P17). Until then nothing is created. The Owner records the target per authorization. If no Instagram test account exists, the Owner records the reason before the Instagram controlled test (open item O1).
- Order for each controlled test: create and publish the test post, read it back, run the visibility checks, run LA-08 against that post, then clean up. The Cleanup_Deadline is the publication time plus `TestCleanupMinutes` (60 by default) and never later than the authorization's validity end, so the post is removed within an hour in the normal case.
- Cleanup: Facebook: a delete call under the LA-05 authorization, then a read that must fail or show the object absent. Instagram: manual deletion in the Instagram app (Owner decision D8). Either way the ledger entry reaches Deleted or ManualDeletionRecorded before the next activity starts.
- If the deadline arrives before LA-08 finishes, the delete proceeds and LA-08 is recorded Incomplete. A new test post for LA-08 needs a new authorization that records why the original was not available.
- A failed deletion blocks the next activity (Requirement 14.7).

## Visibility test method

1. Publish the Controlled_Test post on the designated target.
2. Within the cleanup window, the Owner opens the post's address in a private browser window with no Facebook or Instagram login, and records visible or not visible.
3. Where the Owner has a Facebook or Instagram account with no role on the Meta_App, the Owner opens the post from that account, and records visible or not visible.
4. The Owner records the Visibility_Status. Both checks use the Owner's own devices. The evidence carries only the two answers and the time.
5. The Meta_App stays in Development mode until this testing is complete. If the post is not visible to non-role observers, the Owner takes the Live-mode decision (Owner decision D3, open item O2) after the documentation re-read. Live mode needs the Owner's separate approval, and the Owner performs the switch manually in the Meta dashboard. LA-09 then repeats steps 1 to 4.

## Rollout, monitoring and rollback

- Stages and entry conditions as in Requirement 4. `RolloutStagePolicy` is the single source.
- Mode caps: S0Off none; S1Verification ControlledTestOnly for both; S2FacebookSupervised Facebook Enabled and Instagram ControlledTestOnly; S3InstagramSupervised both Enabled; S4Steady both Enabled.

| Move | Entry conditions (all required) |
|---|---|
| S0Off to S1Verification | Preconditions P1 to P17 signed; Runbooks reviewed; drill recorded |
| S1Verification to S2FacebookSupervised | Facebook controlled test Passed; Facebook rehearsal recorded; Facebook cleanup recorded; visibility recorded; Page token route resolved; evidence reviewed; Live-mode decision recorded, and, if Live mode was approved and switched, the post-switch confirmation passed |
| S2FacebookSupervised to S3InstagramSupervised | Instagram controlled test Passed; Instagram rehearsal and cleanup recorded; publishing-token compatibility recorded; full Facebook Observation_Window (7 days or more) elapsed with zero unresolved defects and the review recorded; at least 3 Clean_Supervised_Posts on Facebook; no Pending or Failed ledger entry |
| S3InstagramSupervised to S4Steady | Full Instagram Observation_Window (7 days or more) elapsed with zero unresolved defects and the review recorded; at least 3 Clean_Supervised_Posts on Instagram; partial-failure validation recorded; Owner sign-off recorded |

- First real scheduled posts (LA-10, LA-11): the Owner approves the post through the normal G2 flow, schedules it at least `MinimumLeadMinutes` ahead, records a Post_Authorization for it on the Live_Verification_Page, opens the supervision screen (caption, image checksum, planned time, Kill_Switch, manual export), watches the Monitoring_Panel at the planned time, confirms the read-back shows one object, and records the Evidence_Record. The Owner repeats this until the platform has three Clean_Supervised_Posts and the seven-day window has completed.
- After a platform leaves its supervision stage, ordinary scheduled posts use the G2 approval alone (Owner decision D2).
- Monitoring: stored state only (Requirement 18). Alerts: quota read time and value, Meta token expiry at 30, 7 and 1 day (and the short-lived notice), Data Protection certificate expiry at 60, 30 and 7 days, Held reasons, Failed jobs, Outcome_Unknown jobs on top, and unresolved failures older than `UnresolvedFailureAttentionDays` (default 7).
- Rollback: Kill_Switch (seconds), `PublishingEnabled=false` (restart), disconnect. A stage move down sets modes to the stage cap. The manual export path never depends on any of these.

## Runbooks (content outline for `docs/social-publishing-runbooks.md`)

1. Reconnect after expiry or invalid token: symptoms, where the screen shows it, connect steps, re-validation, resume held jobs one by one, planned-time-passed rule.
2. Token expiry and renewal: documented lifetimes (G1), the 30, 7 and 1 day warnings and the short-lived notice, what the Owner does at each, and the separate 60, 30 and 7 day certificate warnings.
3. Outcome_Unknown per platform: do not retry; run reconciliation; interpret result (matched, none, ambiguous); manual resolution with the post URL; when to check the platform by hand.
4. Key recovery: both parts of the Key_Recovery_Set, restore order, the rehearsal result link, what fails closed. Marked not ready until the G2 rehearsal result is recorded.
5. Incident response: token leak, accidental public post, account restriction notice, duplicate post, unexpected scheduler behavior.
6. Disable publishing instantly: Kill_Switch, configuration flag, disconnect; what each leaves in place (including that a call already sent is not cancelled and is reconciled).
7. Page Publishing Authorization or two-factor failure: plain-language message, Page settings steps, retest.
8. Manual deletion of a test or erroneous post on each platform.
9. Switch the configured Page ID between a test Page and the real Page: audit, token, tasks verified, switch back.
10. Audit evidence review and retention check: what to review, where, the retention facts from G2.

## Risk register

The risk register is in `requirements.md` and is reviewed at each Rollout_Decision. The mitigations that are code are the gate, the emergency shutdown rule, the modes, the kill switch, the post-specific authorization, the test content policy and the evidence redactor. The others are procedures in the Runbooks.

## Correctness Properties

*A property is a characteristic or behavior that should hold true across all valid executions of a system-essentially, a formal statement about what the system should do. Properties serve as the bridge between human-readable specifications and machine-verifiable correctness guarantees.*

Randomized testing of properties fits the pure G3 policies: the authorization gate, the emergency shutdown rule, the post-specific binding, the authorization budget and validity ceiling, the mode evaluation, the rollout policy, the evidence projection, the test-content policy, the observation window and the credential warning policy. It does not fit the live verification activities (they observe Meta, which is not our code), the Runbooks, the Owner decisions or the UI layout; those use example tests, component tests and Owner-reviewed evidence. After reflection, the identified criteria reduce to eleven properties: the cleanup-binding rule and the target and hash rules fold into the gate property, the stage mode caps fold into the mode property, and the "unreviewed evidence", "controlled test passed", "ledger clean" and "three clean posts" conditions fold into the rollout and window properties. The emergency shutdown and the post-specific binding are separate properties because each is a safety rule that must hold whatever else is true.

### Property 1: Live calls are allowed only through a matching authorization or a permitted standing call

*For any* call descriptor, set of authorization records, platform mode state, rollout decision, publishing-enabled flag and current time, the gate returns Allowed only if one of the following holds: an Active, unexpired record with a remaining count covers the call's method, endpoint template, resource scope and target fingerprint (and, for a post activity, the approval's content hash, and for a delete call, a ledger object bound to that record); or the call is in the standing catalogue, the effective mode of its platform permits the job type, publishing is enabled and a rollout decision exists. A deletion, permission request, token exchange, discovery call or call outside the catalogue is never allowed by the standing path, and an Expired, Consumed or Revoked record never allows a call. Properties 8 and 9 add stricter rules for content-creating calls.

**Validates: Requirements 1.2, 1.3, 1.6, 1.8, 2.4, 7.4, 14.3, 14.9**

### Property 2: Authorization budgets are never exceeded

*For any* authorization record and any sequence of calls that the gate allowed under it, the number of allowed calls per template never exceeds that template's maximum count, no remaining count becomes negative, and the record becomes Consumed exactly when every remaining count is zero.

**Validates: Requirements 1.5, 2.3**

### Property 3: Effective mode is the lowest of the controls, and the kill switch forces Off

*For any* mode ceiling, runtime mode and publishing-enabled flag, the effective mode is Off when publishing is disabled and otherwise the lower of the ceiling and the runtime mode. *For any* effective mode and job, a job runs only when the mode is Enabled, or the mode is ControlledTestOnly and the job's caption starts with the test label. *For any* state, setting the runtime mode to Off makes the effective mode Off, and raising the runtime mode above the ceiling or without an authorization reference is rejected. The stage cap for a rollout stage is never exceeded by the effective mode the system reports.

**Validates: Requirements 3.1, 3.2, 3.4, 3.5, 3.9, 4.9, 4.10**

### Property 4: Rollout moves up one step with evidence and down at any time

*For any* current stage, requested stage, evidence flags and current time, a move up is allowed only when the requested stage is the next stage and every entry condition of that stage holds, including reviewed evidence, passed controlled tests, no Pending or Failed ledger entry, and, for S3InstagramSupervised and S4Steady, the elapsed full observation window with at least seven days and at least three clean supervised posts on the platform of the stage being left (and, for S4Steady, the recorded partial-failure validation and the Owner sign-off). A move down or to the same stage is always allowed, and a denied move returns a non-empty list of the unmet conditions.

**Validates: Requirements 4.2, 4.4, 4.5, 4.6, 4.7, 4.8, 5.7, 13.1, 14.8**

### Property 5: Evidence records contain only allowlisted fields and no secrets

*For any* raw activity result, including results with extra fields and with planted tokens, secrets, authorization codes, numeric identifiers, usernames and URLs in any free-text field, the built evidence record contains only allowlisted fields, the record and its formatted run block contain none of the planted values, and building the record from an already built record leaves it unchanged.

**Validates: Requirements 5.1, 5.2, 5.3, 5.8**

### Property 6: Controlled test content is accepted only when it is labelled, clean and on the approved image list

*For any* caption and image hash, the content policy accepts the pair as a controlled test only when the caption starts with the test label, contains no URL, mention, hashtag, price pattern or contact pattern, and the image hash is on the approved test image list. A caption that does not start with the label is never classified as a controlled test.

**Validates: Requirements 7.1, 7.2**

### Property 7: The observation window completes only after its days, its clean posts and a review, and a defect resets it

*For any* stage start, sequence of defect times, window length (at least seven days), required clean-post count (at least three), clean post completion times, review time and current time, the window is complete only when at least the window length in days has passed since the later of the stage start and the latest defect, at least the required number of clean posts ended since that same point, and a review was recorded after that point. A window length below seven days or a clean-post requirement below three is treated as the minimum. Adding a defect never makes a complete window complete earlier.

**Validates: Requirements 4.13, 17.5, 17.6, 17.8**

### Property 8: An Off platform or a disabled flag allows no content-creating call whatever authorization exists

*For any* content-creating call descriptor, set of authorization records (including Active records and Post_Authorizations that match the call exactly), rollout decision and current time, when the platform's effective mode is Off or the publishing flag is false, the gate denies the call. *For any* sequence in which the effective mode changes between the moment a job is claimed and the moment the content-creating call is made, no content-creating call is allowed once the mode is Off. A diagnostic read is allowed in that state only under an Active record of LA-01, LA-04 or LA-08 that lists the exact template, a cleanup delete only for a Pending ledger object bound to an Active record that lists it, and a permission request or token exchange only under LA-02; none of these is ever content-creating. A call already sent when the mode changes is not cancelled and is handled by the G2 outcome rules.

**Validates: Requirements 3.3, 3.8, 3.13, 3.14, 3.15, 3.16, 3.17, 1.8, 25.9**

### Property 9: A supervised publication needs an authorization bound to that exact post, used once

*For any* supervised job and any set of authorization records, the gate allows a content-creating call for a platform in its supervision stage only when an Active Post_Authorization matches the approval id, destination fingerprint, content hash, prepared-image checksum and planned time of the job and the current time is inside its validity window. Changing any one of those bound values makes the authorization not match. A current time outside the window denies the call. A standing permission without a matching Post_Authorization denies the call. A Post_Authorization allows each content-creating template of one publication once and is Consumed after that, so it cannot authorize a second publication, another approval, another destination or another time.

**Validates: Requirements 25.1, 25.2, 25.3, 25.4, 25.5**

### Property 10: No authorization validity exceeds 240 minutes

*For any* option value, catalogue entry maximum and requested validity, an authorization is accepted only when its validity is not longer than the lowest of 240 minutes, the option value and the entry maximum; an option value above 240 is rejected by validation, so configuration can only lower the maximum; and *for any* stored record whose validity is longer than 240 minutes the gate allows no call under it.

**Validates: Requirements 2.2, 2.10, 2.11, 25.2**

### Property 11: Credential expiry warnings fire once per eligible threshold per issue and never early

*For any* credential issue time, expiry time, threshold set, history of evaluation times and restarts, a threshold fires only when the credential's lifetime at issue exceeded that threshold and the remaining lifetime has reached it; no threshold fires more than once for one credential issue; a credential issued with one day or less of lifetime gets exactly one short-lived notice and no threshold warning; a new issue starts an empty history; nothing fires after expiry; when several thresholds are due at the same evaluation only the smallest fires; and for a fixed issue, the set of due thresholds never shrinks as time increases.

**Validates: Requirements 26.2, 26.3, 26.4, 26.5, 26.6, 26.7**

## Error Handling

| Condition | Behavior |
|---|---|
| Gate denies a call | No request sent. `LiveAuthorizationRequired` (409 at the API when raised by an Owner route). The Audit_Log records the template and reason only. A publisher use case treats it as Held with `PlatformDisabled` and does not set Failed. |
| Effective mode Off or ControlledTestOnly for a normal job | Job Held with `PlatformDisabled`. No Meta call, whatever authorization exists. Shown with the manual export path. |
| Kill_Switch pressed or `PublishingEnabled` set to false between claim and call | The pre-call re-read finds Off. No content-creating call is made. The job is Held with `PlatformDisabled`. |
| Kill_Switch pressed while a content-creating call is in flight | The call is not cancelled. The outcome follows G2 (Published, Failed or PublishingOutcomeUnknown and reconciliation). No further content-creating call for the job; remaining steps are Held with `PlatformDisabled`. |
| Supervised job without a matching Post_Authorization, or an expired window, or a changed bound value | Gate denies. Job Held with `PlatformDisabled`; the gate reason is in the audit entry and shown to the Owner. |
| Authorization expires during an activity | Later calls denied. The activity ends as Aborted with the reason, and cleanup starts. |
| Authorization store unavailable | Fail closed: deny the call and show the Owner a store error. |
| Mode store unavailable | Fail closed: treat the runtime mode as Off. |
| Test post cannot be deleted | Cleanup_State Failed, manual steps shown, the next activity blocked, rollout decision blocked. |
| Cleanup deadline arrives before the rehearsal completes | Cleanup proceeds, the rehearsal is recorded Incomplete. |
| Controlled test caption fails content policy | Approval rejected with the rule named. |
| `AuthorizationMaxMinutes` above 240, or an invalid warning threshold list | Startup fails with a message that names the option. |
| Evidence cannot be built (unexpected field) | The field is dropped; the record is stored without it. Build never throws on unknown fields. |
| Evidence contains an unreviewed record needed for a rollout decision | Decision rejected naming the evidence record. |
| Meta returns a rate-limit response during an activity | Stop the activity, record it, wait, and require a new authorization; no retry loop. |
| Meta returns an account restriction or integrity warning | Activate the Kill_Switch for both platforms, record the incident, follow the incident Runbook. |
| Warning notice insert hits the unique key | Treated as already fired. No second notice. |
| Invalid options | Startup fails with a message that names the option. |

Messages shown to the Owner pass through `PublishingRedactor`. No error carries a token, a URL, an identifier or a raw Meta body.

## Testing Strategy

### Approach

Dual approach: example-based unit tests for specific cases, edge cases and orchestration, and property-based tests for the eleven properties above. G3 code is tested with fakes only. No automated test contacts Meta. Real-platform behavior is verified by the Owner-gated activities and their reviewed evidence records, which are the acceptance evidence for those requirements.

### Property-based tests

- Library: CsCheck (already in `tests/UnitTests`). No hand-written property framework.
- Minimum 100 iterations per property. Each property is one test.
- Each test carries a comment `Feature: social-publishing-g3, Property N: <title>`.
- Time-dependent properties use `FakeTimeProvider` or take time as an input.

| Property | Generator notes |
|---|---|
| 1 | Descriptors over method, template (standing, non-standing, deletion, unknown), platform, target fingerprint, object ref; records with random states, validity, remaining counts and hashes; mode and rollout combinations; publishing flag. Oracle: an independent, simpler in-test predicate for "covered by a record" and "standing and permitted". |
| 2 | Random budgets and call sequences; replay through `AuthorizationLedger.Consume` and `Decide`. |
| 3 | All combinations of ceiling, runtime, enabled flag, job caption with and without the label; random stage. |
| 4 | Random evidence flag records, stage pairs, clean-post counts and dates. Oracle: table of entry conditions written separately from the policy. |
| 5 | Random raw results with extra fields, and secret-shaped strings (`EAA...`, `IG...`, `access_token=...`, numeric ids, `@name`, URLs) inserted into free text. |
| 6 | Random captions with and without label, with forbidden patterns inserted; random hash lists. |
| 7 | Random defect times, clean post times and review times around the window boundary, with window lengths and post counts below the minimums. |
| 8 | Random content-creating descriptors with matching Active records and Post_Authorizations; modes Off or flag false versus other modes; random mode flips between a claim step and a call step in a pure sequence model. Oracle: no content-creating call in any state where the mode is Off. Also the permitted read, delete and exchange cases listed in the property. |
| 9 | A valid supervised job and a matching Post_Authorization, then one bound field changed at a time (approval id, destination, hash, image checksum, planned time); times before, inside and after the window; a second use. Oracle: allowed only for the exact match, inside the window, once. |
| 10 | Random option values (including above 240), entry maximums and requested validities; stored records with random windows. |
| 11 | Random issue and expiry times (lifetimes from minutes to 90 days), threshold sets, evaluation time sequences with repeats and restarts (the fired set is carried forward). Oracle: a simple in-test rule written separately from the policy. |

### Unit tests (examples and edge cases)

- Gate handler: denied call sends nothing to a fake inner handler and writes an audit entry; allowed call consumes once and sends once; request without a descriptor is denied; the fake handler fails the test on any real host.
- Guard reads the runtime mode on every request (store changed between two requests).
- Deterministic kill switch tests with the G2 fake platform: an Active record that matches the call and the mode Off gives no content-creating call; `PublishingEnabled` false gives none; the mode flips between claim and call gives none; the mode flips while a call is held open and that call's outcome follows G2 (Published, Failed, PublishingOutcomeUnknown); an Instagram job with a created container and the mode flipped before publish is Held with `PlatformDisabled`.
- Supervised publication: a Facebook job in S2FacebookSupervised with only the standing permission is Held; with a matching Post_Authorization it publishes once; changing the content hash, image checksum, planned time or destination after authorization is Held; an expired window is Held; a second job cannot reuse a consumed authorization; in S4Steady a job publishes under the G2 approval alone.
- Authorization creation validation: missing field, call outside the catalogue entry, validity at exactly 240 minutes and one minute over, validity over the entry maximum, an option value of 241 failing startup, mismatched approval hash.
- Kill switch: one platform, both platforms, effect on a leased job through the G2 fake platform.
- Scheduler and publisher hold jobs with `PlatformDisabled` and leave a Facebook job untouched when only Instagram is Off.
- Cleanup state machine: Pending to Deleted only after an absent read-back; Failed blocks rollout; a delete for an object outside the ledger is denied; cleanup is not started before the rehearsal is recorded unless the deadline has arrived.
- Rehearsal service: runs against the existing test post, returns Incomplete when the deadline arrives first, and never creates a post.
- Visibility status derivation from observer answers.
- Options validation per option; defaults.
- Error code pinning test extended with `LiveAuthorizationRequired = 38`.
- Monitoring read model with fake stores: warnings at 60, 30 and 7 days for the certificate, the Meta token notices at 30, 7 and 1 day, Outcome_Unknown on top, unresolved failures older than the attention period, no Live_Call.
- Evidence formatter output snapshot for one record.

### Integration tests (real SQL Server, real migration)

Authorization consume under concurrent callers (exactly the budget succeeds), the 240-minute check constraint, triggers (immutable columns, no delete), append-only rollout decisions and warning notices, the unique warning notice key, mode store single-row update, ledger relationships restrict-delete.

### Component tests (bUnit)

The Live_Verification_Page sections render for a fake status; the Kill_Switch button posts the right request; the authorization form blocks submission without a document reference; the post authorization form fills the bound values from the approval; the banner shows and clears on acknowledgement; the Planner approval panel renders exactly as before. UI rendering is not property tested.

### Owner-gated verification

Each live activity ends with a reviewed Evidence_Record. The Exit_Criteria in Requirement 22 are checked by the Owner against those records. Documents (Runbooks, evidence, run blocks) are reviewed by the Owner; there is no automated test for prose.

### Commands

`dotnet build`, `dotnet test` for the relevant projects, and `dotnet format --verify-no-changes`, and the report states what ran.
