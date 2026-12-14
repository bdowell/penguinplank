# Design Document

## Dependency on G1 and G2

G3 depends on `docs/meta-publishing-eligibility.md` (G1) and `.kiro/specs/social-publishing-g2` (G2), both present on `main`. G2 code is built against fakes in increments A to F, and its group 7 holds the real-Meta work. G3 code starts after G2 A to F is merged; G3 live activities start after the preconditions checklist in `requirements.md` is signed. Research for this design was a read of those documents and the repository; no Meta page was fetched and no call was made. Meta facts below are cited from G1 (read 2026-12-13) and marked as such. Activities that depend on a Meta fact G1 left open carry a documentation re-read task before they run.

## Overview

G2 produces a publishing pipeline that works against fakes and refuses to touch Meta unless publishing is enabled. G3 turns the real adapters on, one platform at a time, under Owner control. The design adds four small mechanisms and a body of procedure:

1. An authorization gate in front of every real Meta request. A call goes out only under a recorded Owner authorization that names the call, or as a standing publish-path call after a recorded rollout decision.
2. Per-platform publishing modes (Off, ControlledTestOnly, Enabled) with an instant kill switch, layered on G2's global `PublishingEnabled`.
3. A rollout stage policy: S0Off, S1Verification, S2FacebookSupervised, S3InstagramSupervised, S4Steady, with evidence-based entry conditions and unconditional rollback.
4. An evidence recorder that builds redacted, allowlisted records and formats them for the Owner to paste into the repository documents.

The remaining work is a Live Activity Catalogue (the exact calls each live task may make), runbooks, and Owner-gated tasks that run the catalogue's activities in a fixed order: read-only baseline, Instagram container test, Facebook controlled test and probes, Instagram controlled test, reconciliation rehearsal, visibility and Live-mode decision, then supervised rollout and a two-destination partial-success validation.

### Hard constraints

- No live call without a recorded authorization or, on the publish path, a recorded rollout decision and a permitting mode.
- Live mode is never switched by code. The Owner switches it in the Meta dashboard if and when the Owner approves.
- Server code writes no repository file. The Owner pastes formatted evidence into documents.
- Every G3 code task is tested against fakes. No automated test contacts Meta.
- Owner-only on the server. No new public route.

### Key decisions

| # | Decision | Rationale | Alternative and when to revisit |
|---|---|---|---|
| D1 | The authorization gate is a pure policy in Domain, enforced by a `DelegatingHandler` that every real adapter's `HttpClient` includes. | The gate sits at the one place every request passes, so a new adapter method cannot bypass it. The decision is unit and property testable. | Gate in each use case. Rejected: easy to miss one call site. |
| D2 | Adapters describe each request with a `LiveCallDescriptor` (method, endpoint template constant, platform, target fingerprint, object kind) passed through `HttpRequestMessage.Options`. The gate never parses URLs. | URLs carry identifiers and sometimes tokens. A template constant is safe to log and compare. | Parse the URI. Rejected: fragile and leaks identifiers into the decision path. |
| D3 | Two ways to allow a call: an Active authorization record that covers it, or a Standing_Call under a permitting mode and a rollout decision. Deletion, permission requests, token exchange, discovery and anything outside the catalogue are never standing. | Normal operation needs hundreds of small calls that cannot each wait for the Owner. Dangerous or rare calls stay individually authorized. | Per-call authorization for everything. Rejected: unusable during steady operation. |
| D4 | Effective mode is the lower of a host-configured ceiling and an Owner-set runtime mode, and Off while G2's `PublishingEnabled` is false. | Raising publishing needs two independent actions (host configuration and an Owner action with an authorization reference). Lowering needs one click. | Single flag. Rejected: one mistaken change could enable publishing. |
| D5 | The kill switch is database-backed and read before every request without caching. | A cached or configuration-based switch could allow a call after the Owner pressed it. | Configuration reload. Rejected: needs a deploy or restart. |
| D6 | Controlled tests use the normal G2 approval, preparation, scheduling and publishing path, flagged as Controlled_Test. | A test through a special path proves little. The flag only narrows what is allowed. | A separate test publisher. Rejected: would not exercise the production path. |
| D7 | Partial-success validation induces the Instagram hold with the kill switch, not a Meta failure. | The behavior under test (never repeat a succeeded platform) is decided in the application. Forcing a platform failure would risk the account for no extra evidence. | Forge timeouts on the live platform. Rejected. |
| D8 | Evidence is built by an allowlist, not by scrubbing raw output. | A scrubber misses a pattern. An allowlist cannot copy a field it does not know. | Scrub-only. Rejected. |
| D9 | Test targets are Owner-designated per activity, with a separate test Page recommended first. | Dev-mode visibility is an app-level behavior in Meta's description, so a test Page answers it without exposing followers. `FacebookPageId` is already an option. | Real accounts only. Allowed when the Owner records the reason (Requirement 7.6). |
| D10 | Instagram test cleanup assumes manual deletion until a documentation re-read shows a supported delete endpoint within the granted permissions. | G1 does not establish an Instagram media delete endpoint. | Depend on an API delete. Rejected without evidence. |
| D11 | Container expiry is observed by a status read after 24 hours, never by publishing. | Publishing a container that has not expired would create a post. | Attempt publish. Rejected. |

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
    participant UI as Owner API
    participant A as LiveAuthorizationService
    participant P as Publisher or activity runner
    participant H as AuthorizationGateHandler
    participant G as LiveCallAuthorizationPolicy
    participant M as Meta
    O->>UI: Record authorization (activity, calls, target, doc reference)
    UI->>A: Create record (Owner only)
    A-->>O: Active until validity end
    P->>H: Request with LiveCallDescriptor
    H->>G: Decide(descriptor, records, modes, rollout, now)
    alt allowed
        H->>H: Consume count and write attempt (one commit)
        H->>M: Send request
        M-->>H: Response
    else denied
        H-->>P: LiveAuthorizationRequired, nothing sent
        H->>H: Audit entry (template and reason only)
    end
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
    S1Verification --> S2FacebookSupervised: Facebook tests passed, cleanup clean, visibility recorded
    S2FacebookSupervised --> S3InstagramSupervised: Instagram test passed, Facebook window elapsed
    S3InstagramSupervised --> S4Steady: partial-success validated, window elapsed, Owner decision
    S4Steady --> S3InstagramSupervised: rollback
    S3InstagramSupervised --> S2FacebookSupervised: rollback
    S2FacebookSupervised --> S1Verification: rollback
    S1Verification --> S0Off: rollback
    S4Steady --> S0Off: rollback
    S3InstagramSupervised --> S0Off: rollback
    S2FacebookSupervised --> S0Off: rollback
```

Layering follows `.kiro/steering/coding-standards.md`. G3 code lives in `PenguinPlank.Domain.Marketing.Publishing.Live`, `PenguinPlank.Application.Marketing.Publishing.Live`, `PenguinPlank.Infrastructure.Marketing.Publishing.Live`, Owner-only endpoints in `PenguinPlank.Api`, contracts in `PenguinPlank.Contracts`, and the typed client and pages in `PenguinPlank.Web`.

## Components and Interfaces

### Domain (pure, unit and property tested)

| Type | Behavior |
|---|---|
| `LiveActivityId` and `LiveActivityCatalogue` | The catalogue below as data: for each activity the purpose, `AllowedCallTemplate` list (method, endpoint template constant, resource scope, maximum count), data touched, evidence questions, abort path and cleanup path. |
| `LiveCallDescriptor` | Record: `Method`, `EndpointTemplate`, `Platform`, `TargetFingerprint` (a SHA-256 of the configured identifiers, never the identifiers), `ObjectKind`, `ObjectRef` (an opaque ledger id for delete calls). |
| `AuthorizationRecord` and `AuthorizationCallBudget` | Immutable record: id, activity, calls with `Remaining`, target fingerprint, bound approval id and content hash (post activities), validity start and end, document reference, `State`. |
| `LiveCallAuthorizationPolicy.Decide` | Inputs: descriptor, active records, `PlatformModeState` for the target platform, current `RolloutDecision`, `StandingCallCatalogue`, now. Output: `LiveCallDecision.Allowed(Via: Authorization(recordId) or Standing)` or `Denied(reason)`. Reasons: NoAuthorization, Expired, Consumed, Revoked, TargetMismatch, ContentHashMismatch, ModeOff, ModeTestOnly, NoRolloutDecision, NotStanding, PublishingDisabled. Deletion, permission, exchange, discovery and non-catalogue calls are never `Standing`. |
| `AuthorizationLedger.Consume` | Returns the record with one count of the matching template reduced, and `Consumed` when all counts are zero. Never returns a negative count. |
| `StandingCallCatalogue` | The publish-path calls: Facebook photo publish, Page recent posts read, post read-back, Page token read for the configured Page; Instagram `content_publishing_limit` read, container creation, container status read, container publish, recent media read, media read-back; token validity reads (`debug_token`, `me/permissions`). |
| `PlatformMode`, `PlatformModePolicy` | `Effective(ceiling, runtime, publishingEnabled)` returns the lower mode and Off while publishing is disabled. `AllowsJob(effective, isControlledTest)`: Off none, ControlledTestOnly only test jobs, Enabled all. `CanRaise(runtime, target, ceiling, authorizationReference)`. |
| `RolloutStage`, `RolloutEvidence`, `RolloutStagePolicy` | `Evaluate(current, requested, evidence, now)` returns allowed or the list of unmet conditions. Up moves go one step only. Down moves always pass. `ModeCap(stage, platform)` returns the highest mode a stage permits. |
| `ObservationWindowPolicy` | `IsComplete(stageStartedUtc, lastDefectResetUtc, windowDays, reviewRecordedUtc, now)`: true only when the window days have passed since the later of the stage start and the last reset, and a review was recorded after the window ended. |
| `DefectCategory` | DuplicatePost, WrongTime, ContentDiffersFromSnapshot, UnresolvedOutcomeUnknown, UnsurfacedTokenOrPermissionFailure, KillSwitchNotEffective. |
| `ControlledTestContentPolicy.Check` | Caption must start with the Test_Label, must contain no URL, mention, hashtag, price pattern or contact pattern, and the image hash must be on the approved test image list. Returns a `Result` naming the violated rule. |
| `TestPostLedgerEntry`, `CleanupState`, `CleanupPolicy` | `IsDeleteAllowed(entry, authorization)` is true only for a ledger entry bound to the authorization whose state is Pending. `Next(state, event)` for the cleanup state machine. |
| `LiveEvidenceRecord`, `LiveEvidenceRedactor.Build`, `LiveEvidenceMarkdownFormatter.Format` | The allowlist projection and the run block formatter. |
| `ErrorCode.LiveAuthorizationRequired = 38` | Appended after `ReconciliationRequired = 37`. Maps to HTTP 409. A pinning test extends the G2 one. |

### Application (use cases and ports)

Every use case takes an `ActorContext` and returns `Result` or `Result<T>`. Every I/O method takes a `CancellationToken`.

| Item | Detail |
|---|---|
| `ILiveAuthorizationStore` | `CreateAsync(record, ct)`, `GetActiveAsync(ct)`, `TryConsumeAsync(recordId, template, attemptId, ct)` (one conditional update that reduces the count and writes the attempt row, returning `NotAvailable` when the count is zero or the record is no longer Active), `RevokeAsync`, `ExpireDueAsync`. |
| `IPlatformModeStore` | `GetAsync(platform, ct)`, `SetRuntimeModeAsync(platform, mode, actor, authorizationRef, ct)` (single committed write). |
| `IRolloutStore` | Current stage, `RolloutDecision` history, evidence flags, defect history. |
| `ITestPostLedgerStore` | Ledger entries and cleanup state. |
| `ILiveEvidenceStore` | Evidence records, reviews. |
| `IPreconditionStore` | The 16 checklist confirmations with dates. |
| `ILiveCallGuard` | `AuthorizeAsync(LiveCallDescriptor, ct)` returns `Result<LiveCallPermit>`. Reads the active records, the runtime mode (uncached), the rollout decision and the clock, calls the policy, consumes on an authorization path, and writes an audit entry on denial. |
| `LiveAuthorizationService` | `RecordAsync` validates against the catalogue (calls, counts, validity maximum, target, bound approval and hash), `RevokeAsync`, `ListAsync`. Owner only. |
| `PlatformModeService` | `SetModeAsync`, `KillSwitchAsync(platform or both)`, `GetEffectiveAsync`. |
| `RolloutService` | `RecordDecisionAsync(requestedStage, evidenceRefs, authorizationRef)` runs `RolloutStagePolicy`; `RecordDefectAsync` resets the window; `ReviewWindowAsync`. |
| `PreconditionService` | `ConfirmAsync(item)`, `GetStatusAsync`. |
| `LiveEvidenceService` | `CompleteActivityAsync(activityId, rawResults)` builds the record through `LiveEvidenceRedactor`, stores it, writes an audit entry and returns the formatted run block. `ReviewAsync`. |
| `TestPostCleanupService` | `StartCleanupAsync(ledgerId)` verifies `CleanupPolicy`, calls `IFacebookCleanupGateway.DeletePostAsync` through the guard, reads the object back and sets Deleted only when it is gone. `RecordManualDeletionAsync`. |
| `ReconciliationRehearsalService` | Seeds a test job in Outcome_Unknown with the remote id withheld, runs the G2 `ReconcilerService`, and returns the outcome and the smallest successful window. Read calls only. |
| `MonitoringReadService` | Builds the Monitoring_Panel from stored state. Makes no Live_Call. |
| `IFacebookCleanupGateway` (new port) | `DeletePostAsync(objectRef, pageToken, ct)` and `GetObjectExistsAsync(objectRef, pageToken, ct)`. Real adapter in the G3 gated tasks; fake in tests. |
| `IPublishReadBackGateway` (new port) | `GetFacebookPostAsync(postId)` and `GetInstagramMediaAsync(mediaId)` returning mapped facts only (exists, created time, caption hash, media type). |
| Changes to G2 types | `HoldReason.PlatformDisabled` appended. `PublisherService` and `SchedulerService` consult `PlatformModePolicy.AllowsJob` before claiming a job. `ApprovalContent` gains a nullable `IsControlledTest` flag that is part of the snapshot hash. Real adapters set the `LiveCallDescriptor` on each request. |

### Infrastructure

- `AuthorizationGateHandler : DelegatingHandler` reads the `LiveCallDescriptor` from `HttpRequestMessage.Options`, calls `ILiveCallGuard`, and returns a synthetic failure response without sending when denied. A request without a descriptor is denied.
- EF stores for the tables below. `TryConsumeAsync` is a single conditional `UPDATE ... WHERE Remaining > 0 AND State = 'Active'` followed by the attempt insert in one transaction.
- Real adapters for the two new ports, created in the gated tasks and tested against canned responses.

### API (all `OwnerOnly`, under `/api/v1/social-publishing/live`)

| Route | Notes |
|---|---|
| `GET /status` | Rollout stage, Effective_Mode per platform, preconditions, active authorizations, Test_Post_Ledger, visibility, latest evidence. No token. |
| `POST /authorizations` | Idempotency-Key. Body: activity id, calls, target designation, approval id, document reference, validity end. |
| `POST /authorizations/{id}/revoke` | Idempotency-Key. |
| `PUT /preconditions/{item}` | Records a confirmation. |
| `POST /mode` | Sets a runtime mode. Raising needs an authorization reference. |
| `POST /kill-switch` | Body: platform or all. Idempotency-Key. No other fields. |
| `POST /rollout/decisions` | Requested stage, evidence references. |
| `POST /rollout/defects`, `POST /rollout/window-review` | Defect category; window review. |
| `GET /evidence`, `POST /evidence/{id}/review` | List with formatted run blocks, mark reviewed. |
| `POST /test-ledger/{id}/cleanup`, `POST /test-ledger/{id}/manual-deletion` | Cleanup under an authorization; manual deletion record with time. |
| `POST /rehearsal/run` | Runs the reconciliation rehearsal under an authorization reference. |
| `GET /monitoring` | Monitoring_Panel read model. |

### Web

| Item | Detail |
|---|---|
| Connection page sections | Rollout stage and unmet conditions, Platform modes with the Kill_Switch buttons (one per platform and one for both), authorization form and list, preconditions checklist, evidence list with the formatted run block and a Copy button, Test_Post_Ledger, monitoring panel. |
| Banner | Shown on every Owner page after a Failed, Held or Outcome_Unknown job or a Kill_Switch activation, until acknowledged. |
| Kill_Switch | One button, confirm-free by design. Reachable from the Planner draft page header and the connection page. |
| Layout | Bootstrap markup like other forms, no sideways scroll at 390 px. |

### Configuration

```json
"SocialPublishing": {
  "Facebook":  { "MaximumMode": "Off" },
  "Instagram": { "MaximumMode": "Off" },
  "Live": {
    "TestLabel": "[TEST - please ignore]",
    "AuthorizationMaxMinutes": 240,
    "TestCleanupMinutes": 15,
    "MaxFacebookProbeUploads": 4,
    "ObservationWindowDays": 7,
    "SupervisedPostsRequired": 3
  }
}
```

Defaults and ranges: modes Off, ControlledTestOnly or Enabled; `AuthorizationMaxMinutes` 15 to 1440; `TestCleanupMinutes` 1 to 120; `MaxFacebookProbeUploads` 1 to 6; `ObservationWindowDays` 1 to 60; `SupervisedPostsRequired` 1 to 10. Validation fails startup with a message that names the option. Host configuration holds the ceilings. The Owner changes a ceiling only by changing the host configuration and restarting, which is deliberate.

## Data Models

Migration `AddSocialPublishingLive` (additive; not applied to the dev database by any task; the Owner backs up first). Restrict-delete everywhere, with the repo's audit-interceptor conventions.

| Table | Purpose and key columns |
|---|---|
| `LiveAuthorizations` | Id, ActivityId, TargetFingerprint, ApprovalId (nullable), ContentHash (nullable), ValidFromUtc, ValidUntilUtc, DocumentReference, State, CreatedBy, CreatedAtUtc, AbortPath, CleanupPath. Trigger: UPDATE allowed only on State; DELETE rejected. |
| `LiveAuthorizationCalls` | AuthorizationId, Method, EndpointTemplate, ResourceScope, MaxCount, Remaining. Trigger: only Remaining may decrease. |
| `LiveCallAttempts` | Append-only: Id, AuthorizationId (nullable), Via (Authorization or Standing), Template, Platform, DecisionReason, AtUtc, StatusClass. No identifiers, no URLs. |
| `PlatformModeStates` | Platform, RuntimeMode, ChangedAtUtc, ChangedBy, AuthorizationRef. One row per platform. |
| `RolloutDecisions` | Append-only: Id, FromStage, ToStage, EvidenceRefs, AuthorizationRef, DecidedBy, DecidedAtUtc. |
| `RolloutDefects` | Append-only: Id, Stage, Platform, Category, RecordedAtUtc, ResolvedAtUtc. |
| `PreconditionConfirmations` | Item, ConfirmedAtUtc, ConfirmedBy, Note (redacted). |
| `LiveEvidenceRecords` | Id, ActivityId, AuthorizationId, StartedAtUtc, EndedAtUtc, RecordJson (allowlisted fields only), ReviewedAtUtc, ReviewedBy. Trigger: no DELETE; UPDATE only of review columns. |
| `TestPostLedger` | Id, AuthorizationId, Platform, ObjectKind, ObjectRefHash, CreatedAtUtc, PlannedCleanupBy, CleanupState, CleanupRecordedAtUtc. The remote identifier is stored in the existing G2 `PublishEvidence` or job row, not duplicated here; the ledger links by an opaque id. |
| `PublishJobs` (G2) | Adds nullable `IsControlledTest` on approvals and the hold reason value `PlatformDisabled`. |

Not stored anywhere: tokens, app secret, authorization code, raw Meta responses, full URLs, usernames, numeric Page or Instagram identifiers in evidence.

## Live Activity Catalogue

Every row is one Owner-gated task. "Allowed calls" are upper bounds. A call not listed is denied. IDs in endpoint templates are placeholders. `v27.0` is the Graph version observed in G1 and is read from `GraphApiVersion`.

| Activity | Task | Purpose | Allowed calls | Data touched | Evidence | Abort and cleanup |
|---|---|---|---|---|---|---|
| LA-00 Preconditions and drill | 4.1, 4.2 | Confirm readiness, rehearse kill switch and fallback | None to Meta | Owner configuration, a test job in the app | Checklist dates, drill result | Revert stage to S0Off |
| LA-01 Read-only baseline | 4.3 | Page token route and tasks, Page and Instagram reads, quota, recent-post reads | `GET debug_token` x1; `GET me/permissions` x1; `GET me/accounts?fields=id,name,tasks` x2; `GET {business}/owned_pages` x1 and `client_pages` x1; `GET {page}?fields=id,instagram_business_account` x2; `GET {page}?fields=access_token` x1; `GET {page}` tasks read x1; `GET {ig}?fields=id` x1; `GET {ig}/content_publishing_limit` x1; `GET {page}/posts?limit=5&fields=id,created_time` x1; `GET {ig}/media?limit=5&fields=id,timestamp` x1 | Nothing created. Tokens stay in the vault | Token types, scopes, Page tasks, route outcome, quota figures, empty or non-empty baselines | Revoke authorization. No cleanup |
| LA-02 Permission request (conditional) | 4.5 | Only if LA-03 evidence shows `ads_read` or `ads_management` is needed | OAuth dialog x1; code exchange x1; long-lived exchange x1; `GET me/permissions` x1 | Connection scopes | Scopes before and after | Disconnect and reconnect with the previous scopes |
| LA-03 Instagram container test | 4.4 | Token compatibility part 1, container status behavior, ads necessity, delivery URL fetch | `GET {ig}/content_publishing_limit` x2; `POST {ig}/media` x2 (user token, then Page token only if the first fails with a token or permission error); `GET {container}?fields=status_code` x30 | One container (not published) per attempt, one delivery URL for a test image | Token accepted, status values, ready time, error codes, quota change, ads permission outcome | Revoke the delivery link; the container expires on its own; record the creation time for LA-04 |
| LA-04 Container expiry read | 4.6 | Observe the status after 24 hours | `GET {container}?fields=status_code` x3 | None | Status at age over 24 hours | None |
| LA-05 Facebook controlled test | 4.7 | One single-photo test post through the production path, read-back, delete | `POST {page}/photos` x1; `GET {post}?fields=id,created_time,message` x2; `GET {page}/posts?limit=5` x1; `DELETE {post}` x1 | One post on the designated Test_Target | Post exists, caption hash match, visibility checks, delete result, read-back after delete | Delete within `TestCleanupMinutes`; if delete fails, manual steps and Cleanup_State Failed |
| LA-06 Facebook format and size probes | 4.8 | Accepted formats and sizes | `POST {page}/photos` x4; `GET {post}` x4; `DELETE {post}` x4; `GET` read-back x4 | Up to four test posts, test Page only unless the reason is recorded | Accepted or rejected per image, error codes | Delete each before the next |
| LA-07 Instagram controlled test | 4.9 | One single-photo test post: token compatibility part 2, quota counting, read-back | `GET {ig}/content_publishing_limit` x2; `POST {ig}/media` x1; `GET {container}?fields=status_code` x30; `POST {ig}/media_publish` x1; `GET {media}?fields=id,timestamp,caption,media_type` x2; `GET {ig}/media?limit=5` x1; `DELETE {media}` x1 only if the re-read found a supported endpoint | One media object on the designated Test_Target | Token type accepted, quota_usage change, caption hash match, visibility checks | Delete within `TestCleanupMinutes` where possible, otherwise manual deletion by the Owner recorded with the time |
| LA-08 Reconciliation rehearsal | 4.10 | Can a post be found by fingerprint and window | `GET {page}/posts?limit=25` x3; `GET {ig}/media?limit=25` x3; `GET {container}?fields=status_code` x1 | None created | Match count, smallest window, delay to appear | None |
| LA-09 Post-Live-mode confirmation (conditional) | 4.12 | Re-test visibility after the Owner switched to Live mode | As LA-05 or LA-07 for one platform | One test post | Visibility result | As LA-05 or LA-07 |
| LA-10 First supervised Facebook post | 5.1 | Real scheduled post under supervision | Standing calls under the rollout decision, plus `GET {post}` read-back x2 | One real post | Planned vs actual time, read-back, exactly one object | Kill_Switch; delete only with a separate authorization |
| LA-11 First supervised Instagram post | 5.3 | As LA-10 for Instagram | Standing calls under the rollout decision, plus read-back | One real post | As LA-10 | Kill_Switch; manual deletion if needed |
| LA-12 Two-destination validation | 5.4 | Partial-success and no-repeat behavior | Standing calls, plus read-back of both objects | One approval with two Destinations | Per-platform states, exactly one object per platform | Kill_Switch |

Standing calls in LA-10 to LA-12 are allowed by Requirement 1.2(b). Read-back calls are Standing_Calls. Each of those tasks still records an Owner_Authorization for the supervised session (no call list beyond the standing set), so that the Owner's approval of the specific post and time is in the audit log.

Documentation re-read task (no live call), before LA-05: the Owner or an agent reads Meta's current Page post and photo references, the Instagram media reference and the Live-mode and review requirements, and records the delete endpoints and permissions, the accepted Facebook image formats and limits as documented, and the Live-mode requirements, each with the page URL and the read date.

## Test content, targets and cleanup

- Test images: created for testing (a plain graphic with the text "Penguin Plank test image"), standard JPEG, within the Instagram limits (G1: JPEG, at most 8 MB, aspect ratio 4:5 to 1.91:1, width 320 to 1440 pixels), listed by SHA-256 in the settings page. A second image above 8 MB and a PNG exist only for the Facebook probes.
- Captions: `[TEST - please ignore] G3 verification <activity id> <date>`. No link, mention, hashtag, price or contact data.
- Designated test target: the Owner records it per authorization. The recommended order is test Page for LA-05 and LA-06, a second test Instagram professional account for LA-07 if the Owner creates one, real accounts for the first supervised posts.
- Cleanup within `TestCleanupMinutes`. Facebook: delete call under the same authorization, then a read that must fail or show the object absent. Instagram: manual deletion in the Instagram app unless LA-07 lists a supported delete endpoint. Either way the ledger entry reaches Deleted or ManualDeletionRecorded before the next activity starts.
- A failed deletion blocks the next activity (Requirement 14.7).

## Visibility test method

1. Publish the Controlled_Test post on the designated target.
2. Within the cleanup window, the Owner opens the post's address in a private browser window with no Facebook or Instagram login, and records visible or not visible.
3. Where the Owner has a Facebook or Instagram account with no role on the Meta_App, the Owner opens the post from that account, and records visible or not visible.
4. The Owner records the Visibility_Status. Both checks use the Owner's own devices. The evidence carries only the two answers and the time.
5. If the post is not visible to non-role observers, the Owner takes the Live-mode decision (D3). If Live mode is approved, the Owner performs the switch in the Meta dashboard after the documentation re-read. LA-09 then repeats steps 1 to 4.

## Rollout, monitoring and rollback

- Stages and entry conditions as in Requirement 4. `RolloutStagePolicy` is the single source.
- Mode caps: S0Off none; S1Verification ControlledTestOnly for both; S2FacebookSupervised Facebook Enabled and Instagram ControlledTestOnly; S3InstagramSupervised both Enabled; S4Steady both Enabled.
- First real scheduled post (LA-10, LA-11): the Owner schedules a post at least `MinimumLeadMinutes` ahead, opens the supervision screen (caption, image checksum, planned time, Kill_Switch, manual export), watches the Monitoring_Panel at the planned time, confirms the read-back shows one object, and records the Evidence_Record.
- Monitoring: stored state only (Requirement 18). Alerts: quota read time and value, Meta token expiry (G2 warning plus the Owner's D5 choice), Data Protection certificate expiry at 60, 30 and 7 days, Held reasons, Failed jobs, Outcome_Unknown jobs on top, and unresolved failures older than `UnresolvedFailureAttentionDays` (default 7).
- Rollback: Kill_Switch (seconds), `PublishingEnabled=false` (restart), disconnect. A stage move down sets modes to the stage cap. The manual export path never depends on any of these.

## Runbooks (content outline for `docs/social-publishing-runbooks.md`)

1. Reconnect after expiry or invalid token: symptoms, where the screen shows it, connect steps, re-validation, resume held jobs one by one, planned-time-passed rule.
2. Token expiry and renewal: documented lifetimes (G1), warning thresholds, what the Owner does at each.
3. Outcome_Unknown per platform: do not retry; run reconciliation; interpret result (matched, none, ambiguous); manual resolution with the post URL; when to check the platform by hand.
4. Key recovery: both parts of the Key_Recovery_Set, restore order, the rehearsal result link, what fails closed. Marked not ready until the G2 rehearsal result is recorded.
5. Incident response: token leak, accidental public post, account restriction notice, duplicate post, unexpected scheduler behavior.
6. Disable publishing instantly: Kill_Switch, configuration flag, disconnect; what each leaves in place.
7. Page Publishing Authorization or two-factor failure: plain-language message, Page settings steps, retest.
8. Manual deletion of a test or erroneous post on each platform.
9. Switch the configured Page ID between a test Page and the real Page: audit, token, tasks verified, switch back.
10. Audit evidence review and retention check: what to review, where, the retention facts from G2.

## Risk register

The risk register is in `requirements.md` and is reviewed at each Rollout_Decision. The mitigations that are code are the gate, the modes, the kill switch, the test content policy and the evidence redactor. The others are procedures in the Runbooks.

## Correctness Properties

*A property is a characteristic or behavior that should hold true across all valid executions of a system-essentially, a formal statement about what the system should do. Properties serve as the bridge between human-readable specifications and machine-verifiable correctness guarantees.*

Randomized testing of properties fits the pure G3 policies: the authorization gate, the authorization budget, the mode evaluation, the rollout policy, the evidence projection, the test-content policy and the observation window. It does not fit the live verification activities (they observe Meta, which is not our code), the Runbooks, the Owner decisions or the UI layout; those use example tests, component tests and Owner-reviewed evidence. After reflection, the identified criteria reduce to seven properties: the cleanup-binding rule and the target and hash rules fold into the gate property, the stage mode caps fold into the mode property, and the "unreviewed evidence", "controlled test passed" and "ledger clean" conditions fold into the rollout property.

### Property 1: Live calls are allowed only through a matching authorization or a permitted standing call

*For any* call descriptor, set of authorization records, platform mode state, rollout decision, publishing-enabled flag and current time, the gate returns Allowed only if one of the following holds: an Active, unexpired record with a remaining count covers the call's method, endpoint template, resource scope and target fingerprint (and, for a post activity, the approval's content hash, and for a delete call, a ledger object bound to that record); or the call is in the standing catalogue, the effective mode of its platform permits the job type, publishing is enabled and a rollout decision exists. A deletion, permission request, token exchange, discovery call or call outside the catalogue is never allowed by the standing path, and an Expired, Consumed or Revoked record never allows a call.

**Validates: Requirements 1.2, 1.3, 1.6, 1.8, 2.4, 7.4, 14.3, 14.9**

### Property 2: Authorization budgets are never exceeded

*For any* authorization record and any sequence of calls that the gate allowed under it, the number of allowed calls per template never exceeds that template's maximum count, no remaining count becomes negative, and the record becomes Consumed exactly when every remaining count is zero.

**Validates: Requirements 1.5, 2.2, 2.3**

### Property 3: Effective mode is the lowest of the controls, and the kill switch forces Off

*For any* mode ceiling, runtime mode and publishing-enabled flag, the effective mode is Off when publishing is disabled and otherwise the lower of the ceiling and the runtime mode. *For any* effective mode and job, a job runs only when the mode is Enabled, or the mode is ControlledTestOnly and the job is a controlled test. *For any* state, setting the runtime mode to Off makes the effective mode Off, and raising the runtime mode above the ceiling or without an authorization reference is rejected. The stage cap for a rollout stage is never exceeded by the effective mode the system reports.

**Validates: Requirements 3.1, 3.2, 3.3, 3.4, 3.5, 3.9, 4.9, 4.10**

### Property 4: Rollout moves up one step with evidence and down at any time

*For any* current stage, requested stage, evidence flags and current time, a move up is allowed only when the requested stage is the next stage and every entry condition of that stage holds (including reviewed evidence, passed controlled tests, no Pending or Failed ledger entry and elapsed observation windows where the stage requires them), a move down or to the same stage is always allowed, and a denied move returns a non-empty list of the unmet conditions.

**Validates: Requirements 4.2, 4.3, 4.4, 4.5, 4.6, 4.7, 4.8, 5.7, 13.1, 14.8**

### Property 5: Evidence records contain only allowlisted fields and no secrets

*For any* raw activity result, including results with extra fields and with planted tokens, secrets, authorization codes, numeric identifiers, usernames and URLs in any free-text field, the built evidence record contains only allowlisted fields, the record and its formatted run block contain none of the planted values, and building the record from an already built record leaves it unchanged.

**Validates: Requirements 5.1, 5.2, 5.3, 5.8**

### Property 6: Controlled test content is accepted only when it is labelled, clean and on the approved image list

*For any* caption and image hash, the content policy accepts the pair only when the caption starts with the test label, contains no URL, mention, hashtag, price pattern or contact pattern, and the image hash is on the approved test image list.

**Validates: Requirements 7.1, 7.2**

### Property 7: The observation window completes only after its days and a review, and a defect resets it

*For any* stage start, sequence of defect times, window length, review time and current time, the window is complete only when at least the window length in days has passed since the later of the stage start and the latest defect, and a review was recorded after that point. Adding a defect never makes a complete window complete earlier.

**Validates: Requirements 17.6, 17.8**

## Error Handling

| Condition | Behavior |
|---|---|
| Gate denies a call | No request sent. `LiveAuthorizationRequired` (409 at the API when raised by an Owner route). The Audit_Log records the template and reason only. A publisher use case treats it as Held with the hold reason and does not set Failed. |
| Effective mode Off or ControlledTestOnly for a normal job | Job Held with `PlatformDisabled`. No Meta call. Shown with the manual export path. |
| Kill_Switch pressed while a job holds a lease | No further content-creating call. A publish call already started completes under the G2 outcome rules (Published, Failed or Outcome_Unknown). |
| Authorization expires during an activity | Later calls denied. The activity ends as Aborted with the reason, and cleanup starts. |
| Authorization store unavailable | Fail closed: deny the call and show the Owner a store error. |
| Mode store unavailable | Fail closed: treat the runtime mode as Off. |
| Test post cannot be deleted | Cleanup_State Failed, manual steps shown, the next activity blocked, rollout decision blocked. |
| Controlled test caption fails content policy | Approval rejected with the rule named. |
| Evidence cannot be built (unexpected field) | The field is dropped; the record is stored without it. Build never throws on unknown fields. |
| Evidence contains an unreviewed record needed for a rollout decision | Decision rejected naming the evidence record. |
| Meta returns a rate-limit response during an activity | Stop the activity, record it, wait, and require a new authorization; no retry loop. |
| Meta returns an account restriction or integrity warning | Activate the Kill_Switch for both platforms, record the incident, follow the incident Runbook. |
| Invalid options | Startup fails with a message that names the option. |

Messages shown to the Owner pass through `PublishingRedactor`. No error carries a token, a URL, an identifier or a raw Meta body.

## Testing Strategy

### Approach

Dual approach: example-based unit tests for specific cases, edge cases and orchestration, and property-based tests for the seven properties above. G3 code is tested with fakes only. No automated test contacts Meta. Real-platform behavior is verified by the Owner-gated activities and their reviewed evidence records, which are the acceptance evidence for those requirements.

### Property-based tests

- Library: CsCheck (already in `tests/UnitTests`). No hand-written property framework.
- Minimum 100 iterations per property. Each property is one test.
- Each test carries a comment `Feature: social-publishing-g3, Property N: <title>`.
- Time-dependent properties use `FakeTimeProvider` or take time as an input.

| Property | Generator notes |
|---|---|
| 1 | Descriptors over method, template (standing, non-standing, deletion, unknown), platform, target fingerprint, object ref; records with random states, validity, remaining counts and hashes; mode and rollout combinations; publishing flag. Oracle: an independent, simpler in-test predicate for "covered by a record" and "standing and permitted". |
| 2 | Random budgets and call sequences; replay through `AuthorizationLedger.Consume` and `Decide`. |
| 3 | All combinations of ceiling, runtime, enabled flag, job flag; random stage. |
| 4 | Random evidence flag records, stage pairs and dates. Oracle: table of entry conditions written separately from the policy. |
| 5 | Random raw results with extra fields, and secret-shaped strings (`EAA...`, `IG...`, `access_token=...`, numeric ids, `@name`, URLs) inserted into free text. |
| 6 | Random captions with and without label, with forbidden patterns inserted; random hash lists. |
| 7 | Random defect times and review times around the window boundary. |

### Unit tests (examples and edge cases)

- Gate handler: denied call sends nothing to a fake inner handler and writes an audit entry; allowed call consumes once and sends once; request without a descriptor is denied; the fake handler fails the test on any real host.
- Guard reads the runtime mode on every request (store changed between two requests).
- Authorization creation validation: missing field, call outside the catalogue entry, validity at exactly the maximum and one minute over, mismatched approval hash.
- Kill switch: one platform, both platforms, effect on a leased job through the G2 fake platform.
- Scheduler and publisher hold jobs with `PlatformDisabled` and leave a Facebook job untouched when only Instagram is Off.
- Cleanup state machine: Pending to Deleted only after an absent read-back; Failed blocks rollout; a delete for an object outside the ledger is denied.
- Visibility status derivation from observer answers.
- Options validation per option; defaults.
- Error code pinning test extended with `LiveAuthorizationRequired = 38`.
- Monitoring read model with fake stores: warnings at 60, 30 and 7 days for the certificate, the token warning, Outcome_Unknown on top, unresolved failures older than the attention period, no Live_Call.
- Evidence formatter output snapshot for one record.

### Integration tests (real SQL Server, real migration)

Authorization consume under concurrent callers (exactly the budget succeeds), triggers (immutable columns, no delete), append-only attempts and rollout decisions, mode store single-row update, ledger relationships restrict-delete.

### Component tests (bUnit)

Connection page sections render for a fake status; the Kill_Switch button posts the right request; the authorization form blocks submission without a document reference; the banner shows and clears on acknowledgement. UI rendering is not property tested.

### Owner-gated verification

Each live activity ends with a reviewed Evidence_Record. The Exit_Criteria in Requirement 22 are checked by the Owner against those records. Documents (Runbooks, evidence, run blocks) are reviewed by the Owner; there is no automated test for prose.

### Commands

`dotnet build`, `dotnet test` for the relevant projects, and `dotnet format --verify-no-changes`, and the report states what ran.
