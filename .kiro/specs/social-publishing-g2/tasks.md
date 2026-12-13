# Implementation Plan: Social Publishing G2

## Overview

This plan depends on `docs/meta-publishing-eligibility.md` on branch `docs/g1-meta-publishing-eligibility` (PR #58), which must merge before this G2 branch (`docs/g2-social-publishing-spec`) merges. No task below starts a live Meta call, token generation, extra permission request, upload, test post, scheduling call, Live-mode change or production publish; tasks that would need any of those are isolated in group 15 and are Owner-gated.

This plan implements the G2 design in C# on .NET 10, in small slices that each build on the one before. Tasks 1 to 14 are built and tested entirely against fakes. No task in 1 to 14 calls Meta, creates a post, uploads media or schedules anything at Meta, and none enables `PublishingEnabled` or Live mode. The default composition registers adapters that fail closed with no network access.

Task 15 holds the real-Meta work. Every task in group 15 is Owner-gated: the executing agent MUST stop and ask the Owner for the named authorization before starting it, and MUST NOT start it otherwise. Live Meta tests of a content type (Facebook photo, Instagram photo, visibility) belong to G3 and are not in this plan.

Conventions for every task:

- Follow `.kiro/steering/coding-standards.md`: constructor injection, `TimeProvider`, `Result`, validated options, `CancellationToken` on I/O methods, `_camelCase` private fields, xUnit tests named `Method_Scenario_ExpectedBehavior`.
- Property tests use CsCheck with at least 100 iterations and a comment `Feature: social-publishing-g2, Property N: <title>`.
- Do not read, print or store a real token. Do not apply migrations to the dev database. Back up first if the Owner later asks to apply one.
- Run `dotnet build`, the relevant tests and `dotnet format --verify-no-changes`, and report what ran.

## Tasks

- [ ] 1. Foundation: options, flags, error codes and redaction
  - [ ] 1.1 Create enums, options, gate policy and new error codes
    - Add `PublishingPlatform`, `PublishContentType` (only `SinglePhoto`), `ApprovalState`, `PublishStatus`, `ConnectionState` in `Domain.Marketing.Publishing`.
    - Add `SocialPublishingOptions` with the defaults and ranges in the design (flags default false) and `Validate()` returning `Result` that names the failing option. Add `PublishingGatePolicy` and `PublishingFlags`.
    - Append `PublishingDisabled = 32`, `ConnectionNotActive = 33`, `ApprovalInvalidated = 34`, `QuotaExhausted = 35`, `PlatformRejected = 36`, `ReconciliationRequired = 37` to `ErrorCode` (`src/PenguinPlank.Domain/Common/ErrorCode.cs`) after the existing `OrderItemInProduction = 31`, without renumbering, each with an XML doc comment. Update `ErrorCodeHttpMapping` (`src/PenguinPlank.Api/Errors/ErrorCodeHttpMapping.cs`) with the HTTP mapping from the design's error code table (32 to 37) and add the six new mapping cases to its exhaustive mapping test.
    - Add a regression test that pins the HTTP status and `nameof` string of every pre-existing `ErrorCode` member (values 1 to 31) so this change cannot alter existing public API behavior.
    - Add unit tests for defaults (both flags false), the gate policy and the new error code mapping.
    - _Requirements: 1.1, 1.2, 1.3, 1.5, 1.7, 23.4, 23.5_

  - [ ] 1.2 Create `PublishingRedactor` and `GatewayFailureScrubber`
    - `PublishingRedactor.Redact` extends the behavior of `SyncErrorRedactor`: removes bearer values, `access_token`, `input_token`, `fb_exchange_token`, `client_secret` and `code` values, strings starting `EAA` or `IG` followed by 20 or more characters, and long opaque strings, and reduces URLs to scheme and host.
    - `GatewayFailureScrubber.ToFailure(Exception)` returns a `PlatformFailure`-ready message with no URL, header or body.
    - Add example unit tests for each pattern.
    - _Requirements: 3.9, 3.10, 4.6, 4.7_

  - [ ]* 1.3 Write property test for options validation
    - **Property 2: Out-of-range options fail validation by name**
    - **Validates: Requirements 1.7**

  - [ ]* 1.4 Write property test for redaction
    - **Property 6: Redaction removes every planted secret**
    - **Validates: Requirements 3.9, 3.10, 4.2, 4.6, 11.11, 15.11, 18.4**

  - [ ]* 1.5 Write property test for gateway failure scrubbing
    - **Property 7: Gateway failures carry no request detail**
    - **Validates: Requirements 4.7, 7.7**

- [ ] 2. Domain rules for approval and media
  - [ ] 2.1 Create approval content, hasher, snapshot, fingerprint, invalidation policy and readiness check
    - Add `ApprovalContent`, `ApprovalContentHasher` (canonical length-prefixed SHA-256), `ApprovalSnapshot` with no mutator, `InvalidationFingerprint`, `ApprovalInvalidationPolicy.Evaluate` and `ApprovalReadiness.Check` in Domain.
    - The fingerprint uses only `SocialPublicFacts` fields and draft fields; add a unit test that pins its property names.
    - Add example unit tests for each invalidation trigger and each readiness rule.
    - _Requirements: 9.5, 10.8, 12.1, 12.2, 12.3, 12.6, 12.7, 12.8, 12.12, 13.1, 13.2, 13.3, 13.4, 13.5, 13.7, 13.8, 13.9, 13.10_

  - [ ] 2.2 Create Instagram and Facebook image policies
    - Add `ImageFacts`, `InstagramImageLimits`, `FacebookImageLimits` (nullable values mean unverified), `InstagramImagePolicy.Check` and `PlanTransform`, and `FacebookImagePolicy.Check`.
    - Add example unit tests for each limit boundary (8 MB, 320 and 1440 width, 4:5 and 1.91:1, MPO and JPS rejection).
    - _Requirements: 9.2, 9.3, 9.4, 10.1, 10.2, 10.3, 10.4_

  - [ ]* 2.3 Write property test for approval content hash
    - **Property 17: Approval content hash is canonical**
    - **Validates: Requirements 12.1, 12.2, 14.7**

  - [ ]* 2.4 Write property test for readiness check
    - **Property 19: Readiness check matches the rules exactly**
    - **Validates: Requirements 9.5, 10.8, 12.6, 12.7, 12.8**

  - [ ]* 2.5 Write property test for invalidation policy
    - **Property 20: Invalidation follows the fingerprint**
    - **Validates: Requirements 13.1, 13.2, 13.3, 13.4, 13.5, 13.7, 13.8, 13.9**

  - [ ]* 2.6 Write property test for Instagram image plan
    - **Property 13: Instagram image plan satisfies the limits**
    - **Validates: Requirements 10.1, 10.2, 10.3, 10.4**

  - [ ]* 2.7 Write property test for Facebook limit evaluation
    - **Property 15: Facebook limit evaluation reports violations and unverified limits**
    - **Validates: Requirements 9.3, 9.4**

- [ ] 3. Domain status machine and timing rules
  - [ ] 3.1 Create the publish status machine, retry policy and reconciliation matcher
    - Add `PublishEvent`, `PublishStatusMachine.Apply` implementing the transition table in the design, `PublishAttemptRecord`, `AttemptOutcome`, `PublishRetryPolicy.Decide` and `ReconciliationMatcher.Match`.
    - Uncertain outcomes decide `Reconcile`. `RetryNow` is only possible without a returned remote ID and below the attempt maximum.
    - Add example unit tests for each table row and for Matched, Ambiguous and NoMatch.
    - _Requirements: 5.6, 5.7, 12.9, 14.6, 17.1, 17.2, 17.3, 17.4, 17.5, 17.7, 17.9, 17.10_

  - [ ] 3.2 Create token, schedule, quota, delivery, permission, Page task and enabling policies
    - Add `TokenExpiryPolicy`, `ScheduleWindowPolicy`, `PublishQuotaPolicy`, `DeliveryUrlPolicy`, `PermissionSetEvaluator` (missing and extra permissions), `PageTaskPolicy` (requires CREATE_CONTENT, MANAGE, MODERATE) and `PublishingEnableGate` (three Owner confirmations plus an Active connection).
    - Contain no 50 or 100 constants. Time is an input.
    - Add example unit tests for boundaries.
    - _Requirements: 3.7, 5.1, 5.2, 5.3, 5.10, 6.3, 6.4, 8.6, 11.1, 11.3, 11.5, 14.1, 14.5, 16.1, 16.2, 20.2_

  - [ ] 3.3 Create scheduling-zone resolution, missed-post and stale-content policies
    - Add `SocialPublishing:SchedulingZone` (default `America/Los_Angeles`) to `SocialPublishingOptions` with IANA validation, and a pure `SchedulingZoneResolver` that resolves an Owner-entered local date/time plus the zone id to UTC using the same `TimeZoneInfo` approach as `LocalDateConverter.ToStoredInstant` (`src/PenguinPlank.Domain/Common/LocalDateConverter.cs`): reject a spring-forward-gap local time, and require an explicit first/second occurrence choice (defaulting to first) for a fall-back-overlap local time.
    - Add `MissedPostGracePolicy.ShouldResumeAutomatically(plannedUtc, recoveredAtUtc, gracePeriod)` and a `StaleContentPolicy.Evaluate(snapshot, now, eventStaleness, availabilityStalenessWindow)` that blocks a content-creating call when the source event has started or the availability snapshot has aged past the configured window, both pure and time supplied only by `TimeProvider`.
    - Add example unit tests including the 2027-03-14 spring-forward and 2027-11-07 fall-back transitions in `America/Los_Angeles`, and boundary cases for the grace period and staleness windows.
    - _Requirements: 25.1, 25.2, 25.3, 25.4, 25.5, 25.6, 25.7, 25.8, 25.9_

  - [ ]* 3.4 Write property test for the publish status machine
    - **Property 24: Publish status machine**
    - **Validates: Requirements 5.6, 5.7, 12.9, 14.6, 17.10**

  - [ ]* 3.5 Write property test for retry decisions
    - **Property 28: Retry decisions never repeat an uncertain publish**
    - **Validates: Requirements 17.1, 17.2, 17.9**

  - [ ]* 3.6 Write property test for reconciliation matching
    - **Property 29: Reconciliation matching**
    - **Validates: Requirements 17.3, 17.4, 17.5, 17.7**

  - [ ]* 3.7 Write property test for token expiry evaluation
    - **Property 8: Token expiry evaluation**
    - **Validates: Requirements 5.1, 5.2, 5.3, 5.10**

  - [ ]* 3.8 Write property test for schedule windows
    - **Property 25: Schedule windows**
    - **Validates: Requirements 14.1, 14.5**

  - [ ]* 3.9 Write property test for quota evaluation
    - **Property 27: Quota evaluation uses the platform's numbers**
    - **Validates: Requirements 16.1, 16.2**

  - [ ]* 3.10 Write property test for delivery URL servability
    - **Property 16: Delivery URL servability**
    - **Validates: Requirements 11.1, 11.3, 11.4, 11.5**

  - [ ]* 3.11 Write property test for permission set evaluation
    - **Property 4: Granted-permission evaluation is exact set comparison**
    - **Validates: Requirements 3.7, 8.6**

  - [ ]* 3.12 Write property test for Page task gating
    - **Property 10: Page tasks gate the Facebook connection**
    - **Validates: Requirements 6.3, 6.4**

  - [ ]* 3.13 Write property test for the enabling gate
    - **Property 31: Enabling publishing requires the Owner confirmations**
    - **Validates: Requirements 1.6, 20.2**

  - [ ]* 3.14 Write property test for scheduling-zone DST resolution
    - **Property 33: Scheduling zone resolves DST consistently**
    - **Validates: Requirements 25.1, 25.2, 25.3, 25.4, 25.5**

  - [ ]* 3.15 Write property test for the missed-post grace period
    - **Property 34: Missed-post grace period gates automatic resume**
    - **Validates: Requirements 25.6**

  - [ ]* 3.16 Write property test for stale-content blocking
    - **Property 35: Stale content blocks publishing until re-approval**
    - **Validates: Requirements 25.7, 25.8, 25.9**

- [ ] 4. Checkpoint - Ensure all tests pass
  - Ensure all tests pass, ask the user if questions arise.

- [ ] 5. Application ports and test fakes
  - [ ] 5.1 Define Application ports, DTOs and route policies
    - Add the interfaces from the design: `IMetaConnectGateway`, `IMetaTokenInspector`, `IMetaPageGateway`, `IFacebookGateway`, `IInstagramGateway`, `ITokenVault` with `SecretToken` (redacted `ToString`, not serializable), `ISecretSource`, `IImageTransformer`, `IPublishingApprovalStore`, `IPublishJobStore` (with `TryClaimAsync`), `IPreparedImageStore`, `IDeliveryLinkStore`, `IPublishAuditLog`, `IMetaConnectionStore`.
    - Add `PlatformFailure`, `PublishReceipt`, `RemotePost`, `TokenGrant`, `TokenFacts`, `MetaRoutePolicy`, `FacebookLoginRoutePolicy` (MVP permissions only) and `InstagramLoginRoutePolicy`.
    - Every I/O method takes a `CancellationToken`. No `IQueryable` in any signature.
    - Add unit tests that the MVP permission list equals the four approved permissions and that no future-feature permission is present.
    - _Requirements: 3.1, 3.2, 3.5, 4.2, 4.3, 8.1, 8.2, 8.3, 23.1, 23.6_

  - [ ] 5.2 Create in-memory fakes in the test project
    - Add `FakeMetaPlatform` implementing `IFacebookGateway` and `IInstagramGateway` with an in-memory remote post store, a call recorder, programmable faults (timeout after acceptance, error before acceptance, rate limit, invalid token, read failure) and a configurable quota.
    - Add `FakeMetaConnectGateway`, `FakeMetaTokenInspector`, `FakeMetaPageGateway`, `FakeTokenVault`, `FakeImageTransformer`, and in-memory implementations of every store (the job store implements the claim with a real atomic check).
    - Add unit tests proving that each fault behaves as documented (for example, timeout after acceptance still stores the remote post).
    - _Requirements: 23.1, 23.3_

- [ ] 6. Connection, token monitoring, Page discovery and diagnostic use cases
  - [ ] 6.1 Implement `ConnectionService`
    - Start connect (random single-use state, hash and expiry stored), complete connect (verify state, exchange, verify scopes with `PermissionSetEvaluator`, save through `ITokenVault`, record scopes, type, issue and expiry, audit), status, disconnect (delete ciphertext, hold unpublished jobs, audit) and Owner confirmations (account type, Page Publishing Authorization, two-factor).
    - Every method takes `ActorContext` and returns `Forbidden` for a non-Owner. Return no token in any model.
    - _Requirements: 2.3, 3.3, 3.4, 3.5, 3.6, 3.7, 3.8, 3.11, 3.12, 20.1, 20.3_

  - [ ] 6.2 Implement `TokenMonitorService`
    - Evaluate each platform with `TokenExpiryPolicy` and `TimeProvider`, set `ConnectionState`, raise the advance warning, hold jobs on NeedsRenewal, handle an invalid-token signal from any gateway failure, support resume-by-Owner rules, and refresh on the Instagram Login route when due.
    - _Requirements: 5.1, 5.2, 5.3, 5.4, 5.5, 5.6, 5.7, 5.8, 5.9, 5.10_

  - [ ] 6.3 Implement `PageDiscoveryService` and `DiagnosticService`
    - Run the five ordered strategies as `IPageDiscoveryStrategy` objects; skip any strategy that needs a live call with NotRun unless an Owner authorization reference is supplied; verify Page tasks with `PageTaskPolicy`; produce `PageDiscoveryReport`.
    - `DiagnosticService` is disabled by default, takes no token input, calls only read-only gateway methods and builds `DiagnosticSummary` through the pure `DiagnosticSummaryBuilder` allowlist projector; it writes an audit entry per run.
    - _Requirements: 6.1, 6.2, 6.3, 6.4, 6.5, 6.8, 6.9, 7.1, 7.2, 7.3, 7.4, 7.5, 7.6, 7.7, 7.8_

  - [ ]* 6.4 Write property test for connect state handling
    - **Property 3: Connect state is single-use and bound**
    - **Validates: Requirements 3.3**

  - [ ]* 6.5 Write property test for renewal holding jobs
    - **Property 9: Renewal holds every unpublished job**
    - **Validates: Requirements 5.5**

  - [ ]* 6.6 Write property test for authorization-gated discovery
    - **Property 11: No live discovery without authorization**
    - **Validates: Requirements 6.8, 7.8**

  - [ ]* 6.7 Write property test for the diagnostic summary
    - **Property 12: Diagnostic summary is an allowlist projection**
    - **Validates: Requirements 6.9, 7.5, 7.6, 7.9**

  - [ ]* 6.8 Write unit tests for connection, token monitor, discovery and diagnostic
    - Cover disconnect, scope-missing NeedsAttention, Forbidden for Staff, the disabled diagnostic, the Page link and tasks, and the five-item report.
    - _Requirements: 2.3, 3.7, 3.11, 6.5, 7.1, 7.2_

- [ ] 7. Media preparation, delivery and approval use cases
  - [ ] 7.1 Implement `MediaPreparationService` and `MediaDeliveryService`
    - Preparation reads one chosen photo only through the planner's photo store and library reader, plans with `InstagramImagePolicy`, transforms through `IImageTransformer`, stores with a random key and SHA-256.
    - Delivery issues a link with a 256-bit random token (store only the SHA-256), serves exactly one prepared image, returns the identical 404 for unknown, expired or revoked links or when publishing is disabled, and revokes links on terminal states.
    - _Requirements: 10.1, 10.2, 10.3, 10.4, 10.5, 10.6, 10.9, 11.1, 11.2, 11.3, 11.4, 11.5, 11.6, 11.7, 11.8, 11.9, 11.10_

  - [ ] 7.2 Implement `ApprovalService`
    - `PreviewReadinessAsync`, `ApproveAsync` (one transaction for snapshot, fingerprint and job; Held job when publishing is disabled; idempotent; optimistic concurrency), `WithdrawAsync`, `EvaluateInvalidationAsync`, `GetAsync`, `ListAsync`. Require acknowledgement of every current warning and write audit entries.
    - Resolve the Owner-entered local planned time and `SocialPublishing:SchedulingZone` to UTC through `SchedulingZoneResolver` (task 3.3) when approving; reject a spring-forward-gap time and require an explicit first/second occurrence choice for a fall-back-overlap time; store the local value, zone id and resolved UTC instant on the snapshot.
    - _Requirements: 2.3, 2.5, 10.8, 12.1, 12.2, 12.5, 12.6, 12.7, 12.8, 12.9, 12.10, 12.11, 12.13, 13.1, 13.7, 13.8, 18.1, 18.2, 24.2, 24.3, 25.2, 25.3, 25.4_

  - [ ] 7.3 Implement `PlannerStatusBridge`
    - Apply a Published outcome to only the matching channel of the draft through `SocialStatusPolicy` and `ISocialDraftStore`. Block manual status recording for a channel that has an open approval.
    - _Requirements: 15.6, 19.5, 19.6_

  - [ ] 7.4 Hook invalidation into planner draft mutations
    - Call `ApprovalService.EvaluateInvalidationAsync` after a successful caption save, photo change, date change, refresh or status change in `SocialDraftService`, without changing the existing planner behavior or tests.
    - _Requirements: 13.1, 13.2, 13.3, 13.4, 13.5, 19.1_

  - [ ]* 7.5 Write property test for deterministic preparation
    - **Property 14: Image preparation is deterministic**
    - **Validates: Requirements 10.7**

  - [ ]* 7.6 Write property test for snapshot immutability under edits
    - **Property 18: Snapshots survive draft edits**
    - **Validates: Requirements 12.3, 12.4**

  - [ ]* 7.7 Write property test for idempotent approval and manual actions
    - **Property 22: Approve and manual actions are idempotent**
    - **Validates: Requirements 12.11, 17.11**

  - [ ]* 7.8 Write unit tests for media and approval
    - Cover rejection with the violated limit, one-photo choice, disabled-flag Held job, withdraw revoking the link, 404 for unknown token, headers, stale version, Forbidden for Staff, a planned time in a spring-forward gap being rejected, and a planned time in a fall-back overlap requiring an explicit occurrence choice.
    - _Requirements: 10.4, 11.4, 11.7, 12.5, 12.9, 12.10, 25.3, 25.4_

- [ ] 8. Scheduler, publisher and reconciler
  - [ ] 8.1 Implement `PublisherService`
    - `RunAsync`: gate check, snapshot load, invalidation re-check, `StaleContentPolicy` re-check (task 3.3), connection check, Instagram quota read, delivery link, container creation and bounded status polling, publish, commit the remote ID in its own write, status machine, planner bridge, link revocation, audit. Facebook publishes by direct upload. Write the `PublishAttempt` record before the content-creating call so a timeout leaves a durable trace (Req 17.2).
    - Map `PlatformFailure` kinds to Failed, Held, PublishingOutcomeUnknown or NeedsRenewal. Treat every outcome where Meta may have already accepted the call (including a timeout) as `PublishingOutcomeUnknown`, never `Failed`, and never auto-retry it as a content-creating call. Keep Facebook's and Instagram's attempt histories and outcomes fully independent per Destination: once a Destination reaches Published, no later outcome on the other Destination causes a repeated call for the already-Published one. Show Page Publishing Authorization and two-factor failures in plain words. Reject carousel, Reel and video as unsupported.
    - `RetryAsync` and `ResolveManuallyAsync` take Idempotency-Keys. Pass `CancellationToken` to every gateway call.
    - _Requirements: 1.3, 5.4, 13.6, 14.9, 15.1, 15.2, 15.3, 15.4, 15.5, 15.6, 15.7, 15.8, 15.9, 15.10, 15.11, 16.3, 16.4, 16.5, 17.1, 17.2, 17.3, 17.8, 17.9, 17.10, 17.11, 17.14, 17.16, 25.7, 25.8, 25.9_

  - [ ] 8.2 Implement `ReconcilerService`
    - Read remote state through the gateway for the job's platform, apply `ReconciliationMatcher`, apply the status event, and allow exactly one repeated attempt only when the read succeeded and found no match. Keep the job Unknown (`PublishingOutcomeUnknown`, returning `ReconciliationRequired` to the Owner) when the read fails or is ambiguous.
    - _Requirements: 17.4, 17.5, 17.6, 17.7_

  - [ ] 8.3 Implement `SchedulerService`
    - `TickAsync`: evaluate tokens, find due jobs, claim each with `TryClaimAsync` under a lease that expires so two concurrently polling scheduler instances cannot both run the same job, run the publisher, mark jobs past the late-start tolerance Held, turn expired claims with no recorded outcome into PublishingOutcomeUnknown. On recovery after downtime, use `MissedPostGracePolicy` (task 3.3) to decide whether a job whose planned time has passed resumes automatically or is set to "Needs Owner decision: missed". Time comes only from `TimeProvider`. Make no scheduling call to Meta.
    - _Requirements: 1.4, 14.1, 14.3, 14.4, 14.5, 14.6, 14.8, 14.10, 17.13, 25.6_

  - [ ]* 8.4 Write property test for disabled publishing
    - **Property 1: Disabled publishing makes no Meta call**
    - **Validates: Requirements 1.3, 1.4**

  - [ ]* 8.5 Write property test for invalidation stopping content creation
    - **Property 21: Invalidation stops content creation**
    - **Validates: Requirements 13.6**

  - [ ]* 8.6 Write property test for destination independence
    - **Property 23: Destinations are independent**
    - **Validates: Requirements 12.13, 15.4, 15.5, 15.6**

  - [ ]* 8.7 Write property test for remote ID persistence
    - **Property 26: Remote ID is committed before the next step**
    - **Validates: Requirements 15.2**

  - [ ]* 8.8 Write property test for no duplicate remote post
    - **Property 30: No duplicate remote post**
    - **Validates: Requirements 14.4, 17.1, 17.2, 17.3, 17.14**

  - [ ]* 8.9 Write property test for already-Published Destinations never repeating
    - **Property 36: Published Destinations are never repeated by the other Destination's outcome**
    - **Validates: Requirements 17.16**

  - [ ]* 8.10 Write unit tests for publisher, reconciler and scheduler
    - Cover the order of checks (including the `StaleContentPolicy` re-check), failure message mapping per failure kind, quota exhausted and read failed Held jobs, unsupported content type, late start Held, claim timeout, manual resolution needing an https URL, CancellationToken propagation, a recovered job within the missed-post grace period resuming automatically, and a recovered job beyond the grace period becoming "Needs Owner decision: missed".
    - _Requirements: 15.1, 15.7, 15.8, 15.9, 15.10, 16.3, 16.4, 16.6, 17.6, 17.15, 25.6, 25.7, 25.8_

- [ ] 9. Checkpoint - Ensure all tests pass
  - Ensure all tests pass, ask the user if questions arise.

- [ ] 10. Infrastructure persistence and adapters
  - [ ] 10.1 Create entities, EF configuration, migration and SQL triggers
    - Add entities and configurations for `MetaConnections`, `PublishApprovals`, `PublishJobs`, `PublishAttempts`, `PreparedImages`, `DeliveryLinks`, `PublishAuditEntries` as in the design, with the filtered unique index for one live approval per draft and platform, the unique job per approval, the unique attempt number, and triggers that reject UPDATE of immutable approval columns, DELETE on approvals, and UPDATE or DELETE on audit entries.
    - Generate the migration `AddSocialPublishing`. Do not apply it to the dev database.
    - _Requirements: 12.3, 14.3, 17.13, 18.3, 23.7_

  - [ ] 10.2 Implement the EF stores
    - Implement the approval, job (including the conditional-UPDATE `TryClaimAsync`), connection, delivery link and audit stores. No `IQueryable` leaves a store. Preserve restrict-delete conventions.
    - _Requirements: 12.3, 14.3, 14.4, 17.8, 17.13, 18.1, 18.2, 18.3_

  - [ ] 10.3 Implement the token vault, secret source and prepared image store
    - `DataProtectionTokenVault` with a dedicated purpose string (`"PenguinPlank.SocialPublishing.MetaTokens.v1"`), separate from Identity's existing Data Protection registration. Configure the key ring to a protected directory outside the repository and database (for example `D:\PenguinPlank\keys\social-publishing`), with a stable Data Protection application name across restarts. Leave the Windows key-protection mechanism (DPAPI, DPAPI-NG or certificate) as a configuration seam decided by the Owner (see design "Remaining decisions requiring Owner input"); implement against `IXmlEncryptor` so the mechanism is a composition-root choice, not a code change. `ISecretSource` reads host-protected configuration only. `LocalPreparedImageStore` writes under `publish-prepared` with random keys, separate from the planner photos and `MediaAsset`.
    - Implement fail-closed behavior: if the key ring is unavailable or a stored ciphertext cannot be decrypted, `ReadAsync` returns a failure (never a plaintext fallback, never an unhandled exception) and the caller marks the Connection as needing reconnect.
    - _Requirements: 4.1, 4.2, 4.3, 4.4, 4.5, 4.8, 4.11, 4.12, 4.13, 10.6_

  - [ ] 10.4 Implement fail-closed Meta adapters
    - Register adapters for every Meta port that return a `PublishingDisabled` style failure, make no network access and construct no `HttpClient`. These are the default registration.
    - _Requirements: 1.8, 1.9, 23.8_

  - [ ] 10.5 Implement the image transformer adapter
    - Before adding the SkiaSharp package, verify and record in `docs/social-publishing-image-processing.md` (with the read date): the current exact stable SkiaSharp version and its MIT license, the bundled native dependencies and their versions from that release's notes/`cgmanifest` (Skia itself, libjpeg-turbo, libpng, zlib, libwebp, freetype/harfbuzz as applicable), that the bundled libwebp is at or above 1.3.2 (the CVE-2023-4863 fix), that the GitHub Security Advisories page for the repository lists no open advisory against the pinned version, and the result of `dotnet list package --vulnerable` after adding the package. Confirm Windows Kestrel production compatibility (auto-included Win32 native asset, x64/arm64, VC runtime) and that CI (`ubuntu-latest`, `.github/workflows/ci.yml`) needs `SkiaSharp.NativeAssets.Linux.NoDependencies` added to the test project only, never to `PenguinPlank.Infrastructure`.
    - Implement `IImageTransformer` (read facts including embedded ICC profile, crop and scale, convert to sRGB honoring the ICC profile, re-encode to standard JPEG) and test it with small generated fixture images, including an MPO-like file, a PNG with transparency, and a wide-gamut/ICC-tagged fixture asserting the sRGB conversion stays within a stated color tolerance instead of silently shifting.
    - Enforce decoded-image limits before decoding: read declared pixel dimensions and estimated decoded byte size from the file header, reject anything over a configured maximum, reject animated sources, and apply a decode timeout and a bounded concurrency limit, to prevent a decompression-bomb-style input from exhausting memory.
    - _Requirements: 10.1, 10.2, 10.3, 10.5_

  - [ ]* 10.6 Write property test for the token vault round trip
    - **Property 5: Token vault round trip hides plaintext**
    - **Validates: Requirements 4.1**

  - [ ]* 10.7 Write property test for the token vault fail-closed behavior
    - **Property 32: Token vault fails closed**
    - **Validates: Requirements 4.13**

  - [ ]* 10.8 Write unit tests for key rotation, restart persistence and decoded-image limits
    - Using only fake credentials: key rotation still decrypts data written under the previous key, a saved token is still readable after a simulated restart (new `DataProtectionTokenVault` instance, same key directory), and oversized, animated or bomb-like fixture images are rejected before full decode.
    - _Requirements: 4.14, 10.1_

  - [ ]* 10.9 Write SQL Server integration tests for persistence
    - Use isolated SQL Server and the real migration. Cover the unique and filtered indexes, the immutable-column and append-only triggers, concurrent `TryClaimAsync` callers (exactly one wins), restart resume without duplicates, and the Staff and Owner access matrix at the store boundary.
    - _Requirements: 12.3, 14.3, 14.4, 17.13, 18.3, 23.7_

- [ ] 11. API, contracts and composition
  - [ ] 11.1 Add contracts
    - Add request and response DTOs under `PenguinPlank.Contracts` for connection status, connect start, confirmations, diagnostic and discovery requests, approval review, approve, withdraw, job actions, audit entries and history. No token, secret, authorization code or raw Meta field exists in any contract. Add a test that scans contract property names for forbidden words.
    - _Requirements: 3.6, 4.2, 7.3, 18.5_

  - [ ] 11.2 Add the Owner-only endpoints and the public delivery route
    - Add the routes in the design under `/api/v1/social-publishing`, all `OwnerOnly`, with Idempotency-Key and `If-Match` where specified, ProblemDetails mapping and the connect callback. Add `GET /media-delivery/{token}` as the only public route, rate limited, 404 when publishing is disabled.
    - _Requirements: 2.1, 2.2, 2.4, 2.5, 2.7, 3.3, 11.10, 11.12, 21.2_

  - [ ] 11.3 Wire the composition root and scheduler host
    - Bind and validate `SocialPublishing` options at startup, register stores, services, fail-closed adapters (default), the token vault with key ring configuration and the image transformer. Add `PublishSchedulerHostedService` following the existing hosted-service pattern, which does nothing while `PublishingEnabled` is false.
    - _Requirements: 1.1, 1.2, 1.4, 1.7, 14.3, 23.5, 23.8_

  - [ ]* 11.4 Write integration tests for the API
    - Cover the auth matrix on every route (anonymous 401, Staff 403, Owner success), the delivery route (expiry, revocation, one file only, headers, rate limit, disabled), Idempotency-Key replay, the sentinel test that no order, buyer, cost or note text reaches a snapshot, and that the default composition performs no network access.
    - _Requirements: 1.8, 2.1, 2.2, 2.4, 2.5, 2.7, 11.4, 11.6, 11.7, 11.8, 11.10, 11.12, 12.12_

- [ ] 12. Web
  - [ ] 12.1 Add the typed client and its fake
    - Add `IPublishingApiClient` and `PublishingApiClient` over `ApiRequestSender`, register them in `ApiClientServiceCollectionExtensions`, and add `FakePublishingApiClient` for tests.
    - _Requirements: 2.6_

  - [ ] 12.2 Add the Meta connection page and navigation entry
    - Add `/marketing/publishing/connection` inside `OwnerOnly`: flags read from the server, state per platform, expiry warning with date, Owner confirmations, visibility status with its notice, Connect and Disconnect, and the "Meta connection needs renewal" state. Use Bootstrap form markup. Show no token.
    - _Requirements: 2.6, 5.2, 5.9, 20.1, 20.2, 21.4_

  - [ ] 12.3 Add the approval panel and history page
    - Add a per-channel approval panel to `SocialDraftEditor` (photo choice, planned time, review, warning acknowledgement, Approve, Withdraw, status and history) and a `/marketing/publishing/history` page. Keep the manual export controls visible in every state and show the visibility notice before the first publish approval.
    - _Requirements: 2.6, 12.7, 12.8, 18.5, 19.1, 19.2, 19.3, 19.4, 21.5_

  - [ ]* 12.4 Write bUnit component tests
    - Cover the connection page states, the approval review and acknowledgement, invalidation display, manual export visible while disabled, failed, held and unknown, and Staff blocked.
    - _Requirements: 2.6, 5.9, 12.7, 12.8, 19.2, 19.3, 19.4, 21.4, 21.5_

  - [ ]* 12.5 Write one Playwright browser test against fakes
    - Approve a draft, see Held (publishing disabled), edit the caption, see the approval Invalidated, and confirm the manual export still works. No Meta call, and 390 px layout has no sideways scroll.
    - _Requirements: 12.5, 13.1, 19.2_

- [ ] 13. Documentation and safeguards
  - [ ] 13.1 Write `docs/social-publishing.md`
    - Cover purpose, scope and MVP, the disabled-by-default flags and what enabling needs, configuration reference, the token store architecture (Data Protection, the chosen Windows key-protection mechanism) with its key rotation, key backup, key recovery and host migration procedures and revocation/reconnect behavior, the Owner checklist (account type, Page Publishing Authorization, two-factor), the manual fallback, the scheduling timezone and DST handling, the missed-post grace period and "Needs Owner decision: missed" behavior, the stale-content re-approval rules, the Owner-gated activity table and the known limitations. State explicitly that approving the token-store architecture does not authorize storing a real Meta credential (Req 4.15).
    - Reference `docs/social-publishing-image-processing.md` (produced by task 10.5) for the SkiaSharp version, license and native-dependency findings, rather than duplicating them.
    - _Requirements: 1.1, 1.2, 4.4, 4.15, 20.1, 21.1, 24.4, 25.1, 25.6, 25.7, 25.8_

  - [ ]* 13.2 Write the repository secret scan test
    - Fail when source, configuration or fixtures contain a token-like string or a `client_secret=` literal.
    - _Requirements: 4.5_

  - [ ] 13.3 Record the documentation re-read results
    - Read the cited Meta pages (documentation only, no Meta API call). Record in `docs/social-publishing.md`, with the read date: whether `pages_show_list` is needed for photo posts, whether `ads_management` or `ads_read` apply to a portfolio-held Page role, the Facebook photo format, size and count limits and `url` fetch conditions, or mark each as unresolved with the G3 test that resolves it. If a limit is found, set it in the `FacebookLimits` option defaults.
    - _Requirements: 8.4, 8.5, 9.1, 21.1_

- [ ] 14. Final checkpoint - Ensure all tests pass
  - Ensure all tests pass, ask the user if questions arise.

- [ ] 15. Owner-gated real-Meta work (stop and ask before each task)
  - [ ] 15.1 OWNER-GATED: Implement real Meta adapters against canned responses
    - Authorization needed: the Owner confirms the route (Facebook Login) and tells you to start. No Live_Call is made.
    - Implement the Meta port adapters with `HttpClient`, header-based tokens where Meta supports them, the exception scrubber, no URL logging and a guard that refuses to send unless `PublishingEnabled` or the diagnostic switch is true. Test with a fake `HttpMessageHandler` that returns documented response shapes and fails the test if any real host is contacted. Register them only when the Owner sets a named option; the default stays fail-closed.
    - _Requirements: 1.9, 3.9, 3.10, 4.7, 22.3, 22.6, 23.8_

  - [ ] 15.2 OWNER-GATED LIVE: Run the Owner-authorized Page discovery investigation
    - Authorization needed: the Owner approves the permission request (including `business_management` for strategy 1) and each live read, in writing, before the run. Record the authorization reference in the audit log.
    - Run the five items through `PageDiscoveryService` using the Owner-only route, with no token typed or printed. Add a dated run block to `docs/meta-publishing-eligibility.md` naming the confirmed cause or stating it stays unconfirmed, with no IDs, tokens or usernames, and record the Facebook route decision in `docs/social-publishing.md`.
    - _Requirements: 6.2, 6.5, 6.6, 6.7, 6.8, 6.9, 6.10, 8.7, 22.3_

  - [ ] 15.3 OWNER-GATED LIVE: First server-side diagnostic run
    - Authorization needed: the Owner approves the run and switches `DiagnosticEnabled` on for it, then off afterwards.
    - Run the diagnostic and record the redacted summary (token type, validity, expiry, scopes, granular scope target counts) in `docs/meta-publishing-eligibility.md`.
    - _Requirements: 7.1, 7.8, 22.3_

  - [ ] 15.4 OWNER-GATED LIVE: Run the longer-lived token exchange through the connect flow
    - Authorization needed: the Owner approves the exchange and the handling of the app secret by the server.
    - Complete a connect, record the observed token lifetime and the token type accepted for the reads, and mark the lifetime as documented only if the exchange is not run.
    - _Requirements: 3.4, 5.11, 22.1, 22.2, 22.3_

  - [ ] 15.5 OWNER-GATED: Confirm the token store and store the first real token
    - Authorization needed: the Owner confirms the Windows key-protection mechanism (DPAPI, DPAPI-NG or certificate), the key ring location and the backup procedure; confirms the key recovery procedure was rehearsed at least once using only fake credentials (task 10.8); and then, separately, approves storing the first real token. Approving the architecture in task 10.3 and this task's rehearsal step does NOT by itself authorize storing a real credential (Req 4.15); that is this task's own, later authorization.
    - Apply the migration only after the Owner backs up the database and instructs it, then store the connected token and confirm that the stored value is ciphertext and that logs contain no token.
    - _Requirements: 4.1, 4.4, 4.10, 4.15, 22.3_

  - [ ] 15.6 OWNER-GATED: Expose the delivery route on the production host
    - Authorization needed: the Owner approves the security change of a public route.
    - Configure the host and reverse proxy so only `/media-delivery/{token}` is public, with rate limiting, and confirm it returns 404 while `PublishingEnabled` is false. Do not enable publishing.
    - _Requirements: 11.10, 22.3_

## Notes

- Tasks marked with `*` are optional and can be skipped for a faster MVP, but the Owner's G2 acceptance expects every property test to run.
- Group 15 is Owner-gated. No task in group 15 starts without the named authorization, and none of them enables `PublishingEnabled`, changes Meta app mode, publishes, schedules at Meta or uploads media. Controlled test posts per content type belong to G3.
- Each task references the requirements it satisfies. The traceability table at the end of requirements.md maps each G1 condition to criteria.
- Property tests validate the 36 correctness properties in design.md. Unit tests cover examples and edge cases. SQL behavior is tested only against real SQL Server.
- This plan depends on G1 (`docs/g1-meta-publishing-eligibility`, PR #58) merging before the branch containing this plan merges.

## Task Dependency Graph

```json
{
  "waves": [
    { "id": 0, "tasks": ["1.1"] },
    { "id": 1, "tasks": ["1.2", "2.1", "2.2", "3.1", "3.2", "3.3"] },
    { "id": 2, "tasks": ["1.3", "1.4", "1.5", "2.3", "2.4", "2.5", "2.6", "2.7", "3.4", "3.5", "3.6", "3.7", "3.8", "3.9", "3.10", "3.11", "3.12", "3.13", "3.14", "3.15", "3.16"] },
    { "id": 3, "tasks": ["4"] },
    { "id": 4, "tasks": ["5.1"] },
    { "id": 5, "tasks": ["5.2"] },
    { "id": 6, "tasks": ["6.1", "6.2", "6.3", "7.1", "7.3"] },
    { "id": 7, "tasks": ["7.2", "8.1", "8.2"] },
    { "id": 8, "tasks": ["7.4", "8.3"] },
    { "id": 9, "tasks": ["6.4", "6.5", "6.6", "6.7", "6.8", "7.5", "7.6", "7.7", "7.8", "8.4", "8.5", "8.6", "8.7", "8.8", "8.9", "8.10"] },
    { "id": 10, "tasks": ["9"] },
    { "id": 11, "tasks": ["10.1", "11.1"] },
    { "id": 12, "tasks": ["10.2", "10.3", "10.4", "10.5", "11.2"] },
    { "id": 13, "tasks": ["10.6", "10.7", "10.8", "10.9", "11.3", "12.1"] },
    { "id": 14, "tasks": ["11.4", "12.2", "12.3", "13.1"] },
    { "id": 15, "tasks": ["12.4", "12.5", "13.2", "13.3"] },
    { "id": 16, "tasks": ["14"] },
    { "id": 17, "tasks": ["15.1"] },
    { "id": 18, "tasks": ["15.2"] },
    { "id": 19, "tasks": ["15.3"] },
    { "id": 20, "tasks": ["15.4"] },
    { "id": 21, "tasks": ["15.5", "15.6"] }
  ]
}
```
