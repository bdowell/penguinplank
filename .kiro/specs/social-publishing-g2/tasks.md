# Implementation Plan: Social Publishing G2

## Overview

This plan depends on `docs/meta-publishing-eligibility.md` on branch `docs/g1-meta-publishing-eligibility` (PR #58), which must merge before this G2 branch (`docs/g2-social-publishing-spec`) merges. No task below starts a live Meta call, token generation, extra permission request, upload, test post, scheduling call, Live-mode change or production publish; tasks that would need any of those are isolated in group 7 and are Owner-gated. G2/G3/G4 stay unchecked, publishing and Live mode stay disabled, and all live Meta activity is prohibited without separate Owner authorization.

This plan implements the G2 design in C# on .NET 10, in seven increments (G2-A to G2-G) that each build on the one before. Every task is labelled with its increment, and the sub-tasks of an increment form one or more pull requests. No single implementation PR may cover all of G2. Groups 1 to 6 are built and tested entirely against fakes: no task in them calls Meta, creates a post, uploads media or schedules anything at Meta, and none enables `PublishingEnabled` or Live mode. The default composition registers adapters that fail closed with no network access.

Group 7 (G2-G) holds the real-Meta work. Every task in group 7 is Owner-gated: the executing agent MUST stop and ask the Owner for the named authorization before starting it, and MUST NOT start it otherwise. Live Meta tests of a content type (Facebook photo, Instagram photo, visibility) belong to G3 and are not in this plan.

The merged Social Content Planner is reused, not rebuilt: `SocialDraft`, `SocialPublicFacts`, `SocialFactsComparer`, `SocialStatusPolicy`, `SocialTemplate`, `SocialSourceType`, `SocialAvailabilityService` with `SocialPlanner:StockFreshnessHours`, `ISocialPhotoStore` and `LocalSocialPhotoStore`, `ISocialLibraryPhotoReader`, the event-zone lookup in `SocialEventZone`, the idempotency pipeline and the `OwnerOnly` endpoint pattern. The design section "Implementation increments" lists what each increment reuses and what is new.

### Delivery strategy (2026-12-16, supersedes the increment sequence below)

The remaining work is delivered as working vertical slices; see `.kiro/steering/delivery-and-testing.md`. The increment map below stays as a task index only. Order and the PR each slice becomes:

| PR | What the Owner can use afterwards | Tasks combined |
|---|---|---|
| 1 Prepared images | Pick a planner photo, see the exact JPEG that would be posted for Facebook or Instagram (orientation fixed, metadata stripped, size and ratio checked), crop, pad or replace it, confirm it, download it | 3.1, 3.2 (SkiaSharp gate), 2.5 image half (prepared-image storage), image-only part of 6.3 and 6.1/6.2 |
| 2 Composer | In the existing planner editor: choose Facebook and/or Instagram, edit each caption, and see a platform-style preview with the prepared image | UI only on `SocialDraftEditor`/`ChannelCard`; no new planner |
| 3 Local scheduling and approval | Approve a post for a date and time (Pacific time, DST handled), see it as "Scheduled in Penguin Plank (not sent to Meta)", edit it (which invalidates the approval) | 4.2, 4.3, 4.4, 6.6 (approval panel) |
| 4 Calendar and status | A calendar/list of scheduled content with clear status (local only, due, needs attention, published manually), plus unresolved failures | 6.13 and the planner list/calendar view |
| 5 Meta connection and credential vault | Connect a Meta account and see connection, token expiry and permission health; tokens stored encrypted with the dedicated certificate | 2.4, 5.1, 5.2, 5.3, 5.4, 6.5 (Owner gates 7.2 and 7.3 apply before any real token) |
| 6 Publishing engine | The scheduler publishes due posts through the fake platform, handles failure, unknown outcomes and recovery, with publishing still disabled | 4.1, 4.5 to 4.9, 5.5, remaining 6.x |
| 7 Real adapters | Real Meta adapters verified against canned responses | 7.1 (Owner-gated) |
| 8 Controlled live verification | First real test posts and rollout under the G3 spec | 7.4 to 7.7 and the G3 spec (Owner-gated) |

Simplified testing for these slices: property-test tasks (2.6 to 2.8, 3.3, 3.4, 4.10 to 4.26, 5.6 to 5.9) are replaced by the focused deterministic tests named in each slice (round trip and fail-closed vault, one preparation test per rule, no duplicate post and disabled-publishing scenarios against the fake platform, Owner-only authorization, one browser smoke test). Existing tests stay. Tasks 2.9, 4.27, 5.10, 6.7 to 6.9 become "focused tests for the behaviour added in the PR". Keep tests for database integrity, credential protection, authorization and duplicate-publication safety.

### Increment map

| Increment | Name | PR sequence | Tasks |
|---|---|---|---|
| G2-A | Domain models, policies and error codes | A1 foundation (the first PR), A2 approval, media and options policies, A3 execution and safety policies | 1.1 to 1.6 (A1), 1.7 to 1.19 (A2), 1.20 to 1.33 (A3) |
| G2-B | Persistence and credential protection | B1 ports and fakes, B2 entities and migration, B3 stores, B4 vault and recovery tests | 2.1 to 2.11 |
| G2-C | Image preparation and preview | C1 service and fake, C2 SkiaSharp adapter | 3.1 to 3.6 |
| G2-D | Scheduling, approval and duplicate prevention | D1 gateway ports and fake platform, D2 approval and planner seams, D3 publisher and reconciler, D4 scheduler, delivery and purge | 4.1 to 4.28 |
| G2-E | Platform integrations using fakes | E1 ports and fakes, E2 connection and token monitor, E3 discovery, diagnostic and fail-closed adapters | 5.1 to 5.11 |
| G2-F | UI, diagnostics and recovery | F1 contracts, endpoints and composition, F2 client and connection page, F3 approval panel and history, F4 documentation | 6.1 to 6.14 |
| G2-G | Separately authorized live integration work (Owner-gated) | One task per authorization | 7.1 to 7.7 |

Conventions for every task:

- Follow `.kiro/steering/coding-standards.md`: constructor injection, `TimeProvider`, `Result`, validated options, `CancellationToken` on I/O methods, `_camelCase` private fields, xUnit tests named `Method_Scenario_ExpectedBehavior`.
- Tests are focused and deterministic (see `.kiro/steering/delivery-and-testing.md`). A property test is optional and only worth writing where it adds confidence a deterministic test cannot; the "mandatory" and property-test designations above are superseded by that guidance. Time-dependent tests use `FakeTimeProvider`.
- Do not read, print or store a real token. Do not apply migrations to the dev database. Back up first if the Owner later asks to apply one. Add no package except where task 3.2 says so after its gate.
- Do not duplicate planner code. Reuse the planner types named above; edit planner files only where a task says so.
- Run `dotnet build`, the relevant tests and `dotnet format --verify-no-changes`, and report what ran.

## Tasks

- [x] 1. G2-A: Domain models, policies and error codes
  - [x] 1.1 [G2-A1] Add the six error codes, their API mapping and a pinning test
    - Append `PublishingDisabled = 32`, `ConnectionNotActive = 33`, `ApprovalInvalidated = 34`, `QuotaExhausted = 35`, `PlatformRejected = 36`, `ReconciliationRequired = 37` to `ErrorCode` (`src/PenguinPlank.Domain/Common/ErrorCode.cs`) after `OrderItemInProduction = 31`, without renumbering, each with an XML doc comment.
    - Add the six cases to `ErrorCodeHttpMapping` (`src/PenguinPlank.Api/Errors/ErrorCodeHttpMapping.cs`) with the statuses in the design error code table, and six `InlineData` rows in `tests/UnitTests/Errors/ErrorCodeHttpMappingTests.cs`.
    - Add `tests/UnitTests/Errors/ErrorCodePinningTests.cs` that pins the numeric value, HTTP status and `nameof` string of every existing member (1 to 31). Write and run it against the unchanged enum first.
    - _Requirements: 1.3, 5.9, 13.8, 15.7, 16.3, 17.7, 23.4_

  - [x] 1.2 [G2-A1] Add the publishing enums, `PostIntent`, `PublishingFlags` and `PublishingGatePolicy`
    - In `src/PenguinPlank.Domain/Marketing/Publishing`: `PublishingPlatform`, `PublishContentType` (only `SinglePhoto`), `ApprovalState`, `PublishStatus`, `ConnectionState`, `PostIntent` (Announcement, HappeningNow, Recap), `PublishingFlags` and `PublishingGatePolicy.Evaluate`, which allows publishing only when `PublishingEnabled` is true and names the disabled option otherwise. No Meta app mode logic.
    - Add unit tests that publishing is disabled by default (both flags default to false, so the gate denies a default `PublishingFlags`), the denial message that names the option, and the single-value content type.
    - _Requirements: 1.1, 1.2, 1.3, 1.5, 24.2, 27.1_

  - [x] 1.3 [G2-A1] Add the publication eligibility, container preparation and schedule window policies
    - `PublicationEligibilityPolicy.Evaluate(plannedUtc, now)`: Eligible only when `now >= plannedUtc` (planned instant inclusive), for both platforms, with no container or lead input.
    - `ContainerPreparationPolicy.Evaluate(platform, plannedUtc, now, leadWindow)`: Instagram only, `plannedUtc - leadWindow <= now < plannedUtc` (window start inclusive, planned instant exclusive) and at most 24 hours ahead; `NotApplicable` for Facebook.
    - `ScheduleWindowPolicy.IsLate(now, plannedUtc, tolerance)` using the single late-start tolerance: late only when the delay is strictly greater than the tolerance.
    - Add unit tests (the Owner's boundary tests) in `PublicationEligibilityPolicyTests`, `ContainerPreparationPolicyTests` and `ScheduleWindowPolicyTests`: one second before, exactly at and one second after the planned instant for Facebook and Instagram; Instagram container preparation boundaries (one second before the window start, exactly at the window start, one second before the planned instant, exactly at the planned instant, the 24-hour ceiling); Facebook never using container preparation (`NotApplicable` at every one of those instants); exactly at the late-start tolerance (not late) and immediately beyond it (late); and an inside-the-window case where publication eligibility is still false.
    - _Requirements: 14.1, 14.5, 25.6, 25.7, 26.1, 26.2, 26.6, 26.7_

  - [x] 1.4 [G2-A1] Write property test for publication eligibility (MANDATORY, not optional)
    - **Property 37: Publication eligibility starts at the planned instant**
    - Mandatory in the first PR: this test must be written and passing before A1 is complete.
    - **Validates: Requirements 26.1, 26.2, 26.6**

  - [x] 1.5 [G2-A1] Write property test for the container window and lateness (MANDATORY, not optional)
    - **Property 25: Container window and lateness**
    - Mandatory in the first PR: this test must be written and passing before A1 is complete.
    - **Validates: Requirements 14.1, 14.5**

  - [x] 1.6 [G2-A1] Checkpoint - Ensure all tests pass
    - Ensure all tests pass, ask the user if questions arise.

  - [x] 1.7 [G2-A2] Create `SocialPublishingOptions` and its validation
    - Add the options in `Application.Marketing.Publishing` with the defaults and ranges in the design: both flags false, `FacebookPageId`, `GraphApiVersion`, `RoutePolicy`, `TokenWarningDays`, `MinimumLeadMinutes`, `ContainerLeadMinutes`, the single `LateStartToleranceMinutes` (30, 0 to 360), `SchedulingZone` (validated IANA id, default `America/Los_Angeles`), `DeliveryWindowMinutes`, `MaxAttempts`, `LeaseMinutes`, `SchedulerPollSeconds`, `PreparedImageRetentionDays` (30, 1 to 3650), `PreparedImagePurgeIntervalHours`, `UnresolvedFailureAttentionDays` (7, 1 to 90), image limits and the nested `DataProtection` section (thumbprint, store location and name, previous thumbprints, `CertificateExpiryWarningDays` as a list defaulting to `[60, 30, 7]` with each value 1 to 365 and no duplicates, key ring path, application name).
    - `Validate()` returns `Result` naming the failing option, rejects a Data Protection thumbprint equal to the configured TLS certificate thumbprint, and requires the thumbprint and key ring path when `PublishingEnabled` is true. Define no separate missed-post option.
    - Add example unit tests for defaults and ranges.
    - _Requirements: 1.1, 1.2, 1.7, 4.16, 4.18, 14.2, 14.5, 23.5, 25.1, 25.7, 28.2, 28.10_

  - [x] 1.8 [G2-A2] Create `PublishingRedactor` and `GatewayFailureScrubber`
    - `PublishingRedactor.Redact` extends the behavior of `SyncErrorRedactor`: removes bearer values, `access_token`, `input_token`, `fb_exchange_token`, `client_secret` and `code` values, strings starting `EAA` or `IG` followed by 20 or more characters, and long opaque strings, and reduces URLs to scheme and host.
    - `GatewayFailureScrubber.ToFailure(Exception)` returns a failure message with no URL, header or body.
    - Add example unit tests for each pattern.
    - _Requirements: 3.9, 3.10, 4.6, 4.7_

  - [x] 1.9 [G2-A2] Create `PostIntentMapper` and `StaleContentPolicy`
    - `PostIntentMapper.Applies(SocialSourceType)` is true only for `Event`; `Suggest(eventStartUtc, eventEndUtc, now)` returns a suggestion that is never recorded as chosen. Read the planner's `SocialSourceType` and `SocialTemplate`; add no template.
    - `EventInstants` is (`StartUtc`, exclusive `EndBoundaryUtc`); `Suggest(EventInstants, now)` suggests Announcement for `now < StartUtc`, HappeningNow for `StartUtc <= now < EndBoundaryUtc` and Recap for `now >= EndBoundaryUtc`.
    - `StaleContentPolicy.Evaluate(snapshot, eventInstants, now, availabilityStalenessWindow, checkPoint)` with `StaleCheckPoint` (`ContainerCreation`, `PublishCall`): Announcement stale at or after the start (start exclusive for validity); HappeningNow stale at or after the end boundary and, for a publishing call only, before the start (valid from the start inclusive until the end boundary exclusive); Recap stale before the end boundary for a publishing call only and never stale afterwards because of event times; a snapshot without intent never stale because of event times; availability age beyond the window stale. Include a pure `IntentWindow` check that a planned time lies inside the intent's window.
    - Add unit tests at one second before, exactly at and one second after the event start (Announcement and HappeningNow), the end boundary (HappeningNow and Recap), an active-event HappeningNow case, advance approval of a HappeningNow planned time days ahead, a HappeningNow container created before the start not being blocked, and the restock availability rule.
    - _Requirements: 27.1, 27.2, 27.3, 27.4, 27.5, 27.6, 27.7, 27.8, 27.10, 27.11_

  - [x] 1.10 [G2-A2] Create approval content, hasher, snapshot, fingerprint, invalidation policy and readiness check
    - Add `ApprovalContent` (including `PostIntent?` and the confirmed image remediation), `ApprovalContentHasher` (canonical length-prefixed SHA-256), `ApprovalSnapshot` with no mutator, `InvalidationFingerprint` (holding the planner's `SocialPublicFacts`), `ApprovalInvalidationPolicy.Evaluate` that derives fact-based triggers by calling `SocialFactsComparer.Compare` and mapping its warning codes, and `ApprovalReadiness.Check`.
    - The fingerprint uses only `SocialPublicFacts` fields and draft fields; add a unit test that pins its property names. Add example unit tests for each invalidation trigger (event name, dates, hours, timezone, venue, address, product, stage, availability, source missing) and each readiness rule, including an unconfirmed image, a missing intent for an event source and a planned time outside the intent window (including a HappeningNow time exactly at the start, accepted, and exactly at the end boundary, rejected).
    - _Requirements: 9.5, 10.8, 10.11, 12.1, 12.2, 12.3, 12.6, 12.7, 12.8, 12.12, 12.14, 13.1, 13.2, 13.3, 13.4, 13.5, 13.7, 13.8, 13.9, 13.10, 13.11, 27.1, 27.6_

  - [x] 1.11 [G2-A2] Create the Instagram and Facebook image policies and the remediation policy
    - Add `ImageFacts`, `InstagramImageLimits`, `FacebookImageLimits` (nullable values mean unverified), `InstagramImagePolicy.Check`, `FacebookImagePolicy.Check`, and `ImageRemediationPolicy` with `OfferChoices` (exactly Crop, Pad and Replace for an out-of-range image, none selected), `PlanCrop` and `PlanPad` (validate Owner-supplied parameters, return a plan that satisfies `Check` or a rejection naming the limit). Include no method that chooses parameters for the Owner.
    - Add example unit tests for each limit boundary (8 MB, 320 and 1440 width, 4:5 and 1.91:1, MPO and JPS rejection) and for the three choices.
    - _Requirements: 9.2, 9.3, 9.4, 10.1, 10.2, 10.3, 10.4, 10.10, 10.13_

  - [x]* 1.12 [G2-A2] Write property test for options validation
    - **Property 2: Out-of-range options fail validation by name**
    - **Validates: Requirements 1.7, 4.16, 4.18, 14.5, 25.1, 28.2, 28.10**

  - [x]* 1.13 [G2-A2] Write property test for redaction
    - **Property 6: Redaction removes every planted secret**
    - **Validates: Requirements 3.9, 3.10, 4.2, 4.6, 11.11, 15.11, 18.4**

  - [x]* 1.14 [G2-A2] Write property test for gateway failure scrubbing
    - **Property 7: Gateway failures carry no request detail**
    - **Validates: Requirements 4.7, 7.7**

  - [x]* 1.15 [G2-A2] Write property test for image limits and remediation choices
    - **Property 13: Image limits and remediation choices**
    - **Validates: Requirements 10.1, 10.2, 10.3, 10.4, 10.10, 10.13**

  - [x]* 1.16 [G2-A2] Write property test for Facebook limit evaluation
    - **Property 15: Facebook limit evaluation reports violations and unverified limits**
    - **Validates: Requirements 9.3, 9.4**

  - [x]* 1.17 [G2-A2] Write property test for approval content hash
    - **Property 17: Approval content hash is canonical**
    - **Validates: Requirements 12.1, 12.2, 12.14, 14.7**

  - [x]* 1.18 [G2-A2] Write property test for readiness check
    - **Property 19: Readiness check matches the rules exactly**
    - **Validates: Requirements 9.5, 10.8, 10.11, 12.6, 12.7, 12.8, 27.1, 27.6, 27.11**

  - [x]* 1.19 [G2-A2] Write property test for invalidation policy
    - **Property 20: Invalidation follows the fingerprint**
    - **Validates: Requirements 13.1, 13.2, 13.3, 13.4, 13.5, 13.7, 13.8, 13.9**

  - [x] 1.20 [G2-A3] Create the publish status machine, retry policy and reconciliation matcher
    - Add `PublishEvent`, `PublishStatusMachine.Apply` implementing the transition table in the design (including ClaimForPreparation, ClaimForPublish, ContainerReady, PublishStarted and the lease-expiry events), `PublishAttemptRecord`, `AttemptOutcome`, `PublishRetryPolicy.Decide`, `ReconciliationMatcher.Match` (takes all attempts of one job and destination) and `RepeatAttemptPolicy.Decide` (exactly one automatic repeat per job and destination after a no-match read; `AttemptOutcome.ReconciledNoMatch` records it). Also create the single publishing `HoldReason` enum in `src/PenguinPlank.Domain/Marketing/Publishing/HoldReason.cs` with explicit stable values and the members `PublishingDisabled`, `ConnectionNeedsRenewal`, `QuotaExhausted`, `QuotaReadFailed`, `MissedPost`, `StaleContent`, `ImageChecksumMismatch`, `ApprovalInvalidated`, `OwnerDisconnected` and `RetriesExhausted`; no other task defines it (the later platform-disabled member belongs to G3 task 1.1).
    - Uncertain outcomes always decide `Reconcile`. The history passed to every policy belongs to one job and one destination (`PublishAttemptRecord` carries `JobId` and `Destination`; `AttemptHistoryScope` makes the policies throw on a mixed list). `PublishRetryPolicy.Decide(platform, attempts, last, RetryLimits)` separates preparation attempts (no publish call sent: `RetryPreparation`, own budget) from publication attempts (`RetryPublication` only while no attempt has `ReconciledNoMatch` and the publication budget allows), never restores the single repeat after a later refusal (`HoldRetriesExhausted`), and never retries with an unresolved uncertain attempt or a returned remote post ID. Add the events `PreparationRetry`, `PublicationRefusedRetry`, `PreparationRetriesExhausted` and `PublicationRetriesExhausted` (values 18 to 21), their machine rows, `PublishRetryPolicy.ToEvent` and `PublishStatusMachine.ImpliedHoldReason`. The matcher returns `Ambiguous`, never `NoMatch`, for a stored remote post ID missing from the read and for an in-window post with an unreadable caption. The machine has no clock.
    - Add example unit tests for each table row and for Matched, Ambiguous and NoMatch, and combined-policy tests that drive only the retry, repeat, matcher and status policies (one repeat after a no-match, refusal or timeout on the repeat, preparation versus publication budgets, independent platforms and jobs).
    - _Requirements: 5.6, 5.7, 12.9, 14.6, 17.1, 17.2, 17.3, 17.4, 17.5, 17.6, 17.7, 17.9, 17.10, 17.11, 17.22, 17.23, 17.24, 17.25, 17.26, 17.27, 17.28_

  - [x] 1.21 [G2-A3] Create the lease takeover and fencing policies
    - `AttemptTakeoverPolicy.Decide(attempt, leaseExpiresUtc, now)` returns `LeaseHeld`, `ReRunSafe` (no publish call started) or `OutcomeUnknown` (a Facebook photo post or Instagram container publish started with no recorded outcome, or an inconsistent record with a send-time outcome or a remote post ID and no call start). `FencingPolicy.Accept` is true only when both the fencing token and the attempt id match the job's current values and all four values are initialised (fencing token greater than 0, attempt id not `Guid.Empty`), so matching uninitialised values never authorise an outcome write.
    - Add example unit tests for each decision, including a started publish call with the original worker still running and with the remote request outstanding, and for a container creation that is the only outstanding call.
    - _Requirements: 17.13, 17.17, 17.18, 17.19, 17.20_

  - [x] 1.22 [G2-A3] Create token, quota, delivery, permission, Page task and enabling policies
    - Add `TokenExpiryPolicy` (separate warning and renewal windows, both non-negative with the renewal window not longer than the warning window; warning window default 7 days, renewal window proposed at 1 day until the options task sets it; the warning window keeps the connection Active and publishable with a warning, while the renewal window, an expired token or a token Meta reported invalid is NeedsRenewal with jobs Held as `ConnectionNeedsRenewal`; an unknown expiry is Active unless Meta reported the token invalid; documented in Requirement 5.2 and the design), `PublishQuotaPolicy`, `DeliveryUrlPolicy` (including the purged-image case), `PermissionSetEvaluator` (missing and extra permissions), `PageTaskPolicy` (requires CREATE_CONTENT, MANAGE, MODERATE) and `PublishingEnableGate` (three Owner confirmations plus an Active connection).
    - Contain no 50 or 100 constants. Time is an input. Add example unit tests for boundaries.
    - _Requirements: 3.7, 5.1, 5.2, 5.3, 5.4, 5.10, 6.3, 6.4, 8.6, 11.1, 11.3, 11.5, 16.1, 16.2, 20.2, 28.8_

  - [x] 1.23 [G2-A3] Create the scheduling zone resolver
    - `SchedulingZoneResolver` resolves an Owner-entered local date and time plus the IANA zone id to UTC using the `TimeZoneInfo` approach of `LocalDateConverter.ToStoredInstant` (`src/PenguinPlank.Domain/Common/LocalDateConverter.cs`): reject a spring-forward-gap time, require an explicit first or second occurrence for a fall-back overlap, default the pre-selected choice to the first.
    - Add example unit tests for the 2027-03-14 spring-forward and 2027-11-07 fall-back transitions in `America/Los_Angeles`.
    - _Requirements: 25.1, 25.2, 25.3, 25.4, 25.5_

  - [x] 1.24 [G2-A3] Create the prepared-image purge policy and the evidence record
    - `PreparedImagePurgePolicy.Evaluate(image, references, now, retention)` returns Purgeable only when the image is not purged, every referencing job is terminal (Published or Cancelled) and its terminal time plus retention has passed, and no reference is a Pending approval, an active job, a retry, a `PublishingOutcomeUnknown` job or an unexpired delivery link. Add the `PublishEvidence` record with no reference to the prepared-image record; it records the image MIME type (`image/jpeg` is the only accepted value in the MVP; the container id and post URL are not duplicated there) and its signature ends `..., imageSizeBytes, mimeType, approvedContentHash, publishedAtUtc`. The purge policy retains an image for an Approved approval with no associated job (`ImageReference.ForApproval(ApprovalState, bool hasAssociatedJob)`, `PurgeRetentionReason.ApprovedWithoutJob = 9`), relying on the lifecycle invariant that `ApproveAsync` creates the approval, the evidence row and the job in one transaction (Requirement 28.11; G2-B and G2-D prove it).
    - A `Failed` job is non-terminal for the purge decision until the Owner cancels or resolves it. Add example unit tests for each retained reason (including an uncancelled Failed job) and the Purgeable case.
    - _Requirements: 12.15, 28.2, 28.3, 28.4, 28.5, 28.6, 28.11_

  - [x]* 1.25 [G2-A3] Write property test for the publish status machine
    - **Property 24: Publish status machine**
    - **Validates: Requirements 5.6, 5.7, 12.9, 14.6, 17.11, 17.26, 17.27**

  - [x]* 1.26 [G2-A3] Write property test for retry decisions
    - **Property 28: Retry decisions never repeat an uncertain publish**
    - **Validates: Requirements 17.1, 17.2, 17.6, 17.9, 17.10, 17.22, 17.23, 17.24, 17.25, 17.26, 17.27, 17.28**

  - [x]* 1.27 [G2-A3] Write property test for token expiry evaluation
    - **Property 8: Token expiry evaluation**
    - **Validates: Requirements 5.1, 5.2, 5.3, 5.4, 5.10**

  - [x]* 1.28 [G2-A3] Write property test for quota evaluation
    - **Property 27: Quota evaluation uses the platform's numbers**
    - **Validates: Requirements 16.1, 16.2**

  - [x]* 1.29 [G2-A3] Write property test for permission set evaluation
    - **Property 4: Granted-permission evaluation is exact set comparison**
    - **Validates: Requirements 3.7, 8.6**

  - [x]* 1.30 [G2-A3] Write property test for Page task gating
    - **Property 10: Page tasks gate the Facebook connection**
    - **Validates: Requirements 6.3, 6.4**

  - [x]* 1.31 [G2-A3] Write property test for the enabling gate
    - **Property 31: Enabling publishing requires the Owner confirmations**
    - **Validates: Requirements 1.6, 20.2**

  - [x]* 1.32 [G2-A3] Write property test for scheduling-zone DST resolution
    - **Property 33: Scheduling zone resolves DST consistently**
    - **Validates: Requirements 25.1, 25.2, 25.3, 25.4, 25.5**

  - [x] 1.33 [G2-A3] Checkpoint - Ensure all tests pass
    - Ensure all tests pass, ask the user if questions arise.

- [ ] 2. G2-B: Persistence and credential protection
  - [x] 2.1 [G2-B1] Define store, vault and secret-source ports and in-memory fakes
    - Add `IPublishingApprovalStore`, `IPublishJobStore` (`TryClaimAsync` returning a claim with a new fencing token and attempt id, `TryTakeOverExpiredLeaseAsync`, and outcome, remote-id and status writes that take the claim and return `LeaseLost` on a stale token), `IPreparedImageStore`, `IPreparedImagePurgeStore`, `IPublishEvidenceStore`, `IDeliveryLinkStore`, `IPublishAuditLog`, `IMetaConnectionStore`, `ITokenVault` (with `SecretToken` whose `ToString()` is `[redacted]`, never shown by the debugger display or serialized, `ProtectAsync`, `UnprotectAsync`, `CheckHealthAsync` returning a typed `VaultStatus`, and an explicit `InitialiseAsync` that is refused when an installation already exists, Owner decision D7) and `ISecretSource`. Every I/O method takes a `CancellationToken`; no `IQueryable`, EF Core, SQL, `HttpContext` or Data Protection type appears. `IPublishingApprovalStore.ApproveAsync` is one atomic operation that inserts the Pending approval, the job and the evidence row and then moves the approval to Approved (D3), with withdraw and invalidate operations and reads. `IPublishJobStore` also has `TryClaimForReconciliationAsync`, `RecordPublishCallStartedAsync` (call start and `PublishStarted` together), `RecordRemoteIdsAsync` (durable and independent of image retention, with the post URL), `RecordOutcomeAsync` (attempt outcome and status event together), `RecordReconciledNoMatchAsync` (attempt outcome and `ReconcileNoMatch` together, `RepeatBudgetSpent` when spent) and an attempt history read scoped to one job and destination; the takeover carries the expected token, attempt id and row version. `IPreparedImagePurgeStore` loads the references and purges or marks purged only while the policy result still holds.
    - Add in-memory fakes in the test project, with a job store that applies the claim and fencing check atomically and changes status only through `PublishStatusMachine`, failure injection that proves a failed composite write leaves no partial state, an approval store that enforces the Pending, job, Approved sequence and refuses deleting or reassigning a required job, purge and evidence stores, an append-only audit log, plus `FakeTokenVault` (explicit initialisation, health states, fail closed, fake tokens only). Write the store contract tests as abstract base classes that take a store harness, so the G2-B3 EF stores and the G2-B4 vault run the same tests.
    - Add unit tests that the fakes honor fencing, lease, takeover, repeat-budget, atomicity and vault fail-closed rules, including CsCheck properties of at least 1000 samples.
    - _Requirements: 4.2, 4.3, 17.13, 17.17, 23.1, 23.6_

  - [x] 2.2 [G2-B2] Create entities, EF configuration, migration and SQL triggers
    - Add entities and configurations for `MetaConnections`, `PublishApprovals` (including intent, local planned time, zone id, remediation and confirmation columns), `PublishJobs` (fencing token, lease, hold reason, `FailedAtUtc`), `PublishAttempts` (fencing token, publish-call-started and outcome-recorded times), `PreparedImages` (nullable `PurgedAtUtc`), `PublishEvidence`, `DeliveryLinks`, `PublishAuditEntries` as in the design.
    - Every foreign key is restrict-delete with no cascade. `PublishEvidence` has no foreign key to `PreparedImages`. Add the filtered unique index for one live approval per draft and platform, triggers that reject UPDATE of immutable approval columns and DELETE on approvals, UPDATE or DELETE on audit entries, DELETE on `PreparedImages` and any `PreparedImages` UPDATE other than setting `PurgedAtUtc` once, and DELETE on `PublishEvidence` and UPDATE of its image columns.
    - Generate the migration `AddSocialPublishing`. Do not apply it to the dev database.
    - `PublishEvidence` stores the image MIME type (a check constraint allows only `image/jpeg` in the MVP) and does not duplicate the container id or post id, which stay on `PublishAttempts` (`RemoteContainerId`, `RemotePostId`). The post URL is stored, not derived (Owner decision D1, 2026-12-14): add the nullable `PublishJobs.RemotePostUrl`, kept independently of prepared-image retention. The design data model is aligned with the merged Domain types (D2): attempt `Destination`, job `TerminalAtUtc`, evidence `ApprovedContentHash`, `RemotePublicationId` and `ImageMimeType`, `ApprovedAtUtc` and the others listed in `docs/social-publishing-persistence.md`. Enums are strings with named check constraints and bounded lengths, the entities are Infrastructure `Stored*` classes, and renaming an enum member is a data migration (D4). A trigger rejects an approval inserted as Approved and a change to Approved without an existing job and evidence row, and the job of an Approved approval is never deleted or reassigned (D3). The migration is a proposal until the Owner approves the schema; any permission script is optional, reviewed separately and never applied automatically (D5).
    - _Requirements: 12.3, 12.15, 14.3, 17.13, 17.17, 18.3, 23.7, 28.6_

  - [x] 2.3 [G2-B3] Implement the EF stores
    - Implement the approval, job, connection, prepared-image purge, evidence, delivery link and audit stores. `TryClaimAsync` and `TryTakeOverExpiredLeaseAsync` are single conditional updates that increment the fencing token (the takeover also requires the observed attempt id and row version); every outcome, remote-id and status write is conditional on the fencing token and attempt id, and the composite operations of the B1 ports (`ApproveAsync`, `RecordPublishCallStartedAsync`, `RecordOutcomeAsync`, `RecordReconciledNoMatchAsync`) are each one transaction. The purge store re-reads references inside its transaction and holds the lock that serialises new references while the delete callback runs; an exception from the callback rolls back and propagates. `RecordOutcomeAsync` re-checks `OutcomeEventPairing` against the stored attempt (publish call started, remote post id present) and returns `Invalid` without changing state. `ApplyOwnerEventAsync` increments the fencing token. No `IQueryable` leaves a store. Preserve restrict-delete conventions. Run the B1 contract test classes (including `PublishOutcomePairingPropertyTests`) against the EF stores. The B1 fault-injection tests (`InMemoryPublishingFaultTests`) and the raw trigger-guard tests (`Database_Raw*`) use in-memory-only hooks and do not run against EF: B3 adds SQL Server versions that fail a step inside each composite transaction and issue the raw statements the triggers must refuse. The B1 ports have no connect-state operation; the single-use connect state hash and expiry are stored by task 5.2 [G2-E2] (`ConnectionService`), which adds its own port or extends `IMetaConnectionStore` and its own contract tests. The in-memory-only fault-injection property (`InMemoryPublishingFaultPropertyTests`) and the raw trigger-model tests do not run against EF and need SQL equivalents.
    - _Requirements: 12.3, 14.3, 14.4, 17.8, 17.13, 17.17, 18.1, 18.2, 18.3, 28.7_

  - [ ] 2.4 [G2-B4] Implement the certificate-protected token vault
    - `DataProtectionTokenVault` with the purpose string `"PenguinPlank.SocialPublishing.MetaTokens.v1"` built on its own `DataProtectionProvider` (separate from the Identity registration), with `PersistKeysToFileSystem`, a stable application name, `ProtectKeysWithCertificate` using the dedicated Data Protection certificate, and `UnprotectKeysWithAnyCertificate` for the configured previous certificates. Load certificates from the Windows store by thumbprint, store location and name, require a private key, refuse the TLS certificate thumbprint, and confirm the exact API overloads against the pinned ASP.NET Core version.
    - Require explicit first-time initialisation (`InitialiseAsync`); an existing installation with missing or unreadable keys fails closed and an initialisation marker alone never permits replacing a missing key ring (D7). The key ring directory is configurable, outside the FileStore root, source control, deployment directories and media backups, with the suggested default `C:\ProgramData\PenguinPlank\DataProtection\SocialPublishing`, validated at startup (D8). Add the pinned `Microsoft.AspNetCore.DataProtection` reference here only, after checking its transitive dependencies (D6). Fail closed when the key ring files, the certificate or its private key are missing or a ciphertext cannot be decrypted: return a failure, never plaintext, never an unhandled exception, and mark the Connection NeedsAttention. Implement `CheckHealthAsync` (probe decrypt without returning plaintext, certificate expiry date, which part is missing). Never use DPAPI, DPAPI-NG or the machine key to protect the key ring.
    - _Requirements: 4.1, 4.2, 4.3, 4.4, 4.8, 4.11, 4.12, 4.13, 4.16, 4.17, 4.18, 4.19, 4.22_

  - [ ] 2.5 [G2-B4] Implement the prepared-image store and the secret source
    - `LocalPreparedImageStore` writes under `publish-prepared` with random keys, separate from the planner photos and `MediaAsset`, following the `LocalSocialPhotoStore` pattern, and deletes bytes for the purge service. `ISecretSource` reads host-protected configuration only.
    - B4 requirement from the G2-B3 review (purge-lock liveness, `docs/social-publishing-persistence.md` section 14.5): the byte-delete callback that the purge service passes to `IPreparedImagePurgeStore.TryPurgeAsync` runs while the SQL store holds an exclusive lock on the prepared-image row, so every reader of that row (reference creators, the delivery-link serve path, `ListCandidatesAsync`) queues behind it and fails with an unexpected `SqlException` once the command timeout (30 s by default) passes. `LocalPreparedImageStore.DeleteContentAsync` and any callback built on it MUST therefore be bounded and cancellable: pass the `CancellationToken` to every file operation, enforce an own deadline shorter than the command timeout (a linked `CancellationTokenSource` with a short timeout), do no network I/O, and return a failed `Result` (not hang) when the deadline passes. A missing file counts as already deleted. Add a test with a callback that outlives its deadline.
    - _Requirements: 4.5, 10.6, 28.4_

  - [ ]* 2.6 [G2-B4] Write property test for the token vault round trip
    - **Property 5: Token vault round trip hides plaintext**
    - **Validates: Requirements 4.1, 4.4**

  - [ ]* 2.7 [G2-B4] Write property test for the token vault fail-closed behavior
    - **Property 32: Token vault fails closed**
    - **Validates: Requirements 4.13, 4.19, 4.22**

  - [ ]* 2.8 [G2-B4] Write property test for certificate rotation
    - **Property 44: Certificate rotation preserves decryptability only while the old certificate is retained**
    - **Validates: Requirements 4.18, 4.19**

  - [ ]* 2.9 [G2-B4] Write unit tests for restart persistence and the automated recovery cycle
    - Using only fake credentials and a test-generated certificate in a temporary directory: restart persistence (new vault instance, same key directory), key rotation, and the recovery cycle. Protect fake tokens, back up BOTH the key-ring files AND the certificate with its private key, wipe, restore both and decrypt successfully; then restore only the key ring, and then only the certificate, and assert fail-closed in both cases.
    - _Requirements: 4.12, 4.14, 4.19, 4.20, 4.21, 4.22_

  - [x]* 2.10 [G2-B3] Write SQL Server integration tests for persistence
    - Use isolated SQL Server and the real migration. Cover the unique and filtered indexes, the immutable-column and append-only triggers, restrict-delete relationships with no cascade, the `PreparedImages` and `PublishEvidence` triggers, concurrent `TryClaimAsync` callers (exactly one wins), a stale fencing token being rejected, restart resume without duplicates, and the purge reference re-check including a failed byte delete.
    - Also prove the approval lifecycle invariant (an Approved approval always has an associated job) with a database constraint or a transaction test, and prove that the fencing conditional update rejects uninitialised values.
    - _Requirements: 12.3, 14.3, 14.4, 17.13, 17.17, 18.3, 23.7, 28.6, 28.7, 28.9, 28.12_

  - [ ] 2.11 [G2-B4] Checkpoint - Ensure all tests pass
    - Ensure all tests pass, ask the user if questions arise.

- [ ] 3. G2-C: Image preparation and preview
  - [ ] 3.1 [G2-C1] Implement `IImageTransformer`, its fake and `MediaPreparationService`
    - Add the `IImageTransformer` port (`ReadFacts`, `Transform` with a `TransformPlan` that always comes from an Owner choice plus the aspect-preserving downscale), `FakeImageTransformer`, and `MediaPreparationService` with `PreviewAsync` (reads the chosen photo only through `ISocialPhotoStore` and `ISocialLibraryPhotoReader`, returns preview bytes and SHA-256, stores nothing) and `ConfirmAsync` (re-renders deterministically, compares the confirmed checksum, and only then stores through `IPreparedImageStore` under a random key). The service never chooses crop or pad parameters and never pre-selects a choice.
    - _Requirements: 10.1, 10.2, 10.3, 10.4, 10.5, 10.6, 10.9, 10.10, 10.11, 10.12, 10.13_

  - [ ] 3.2 [G2-C2] Implement the SkiaSharp image transformer adapter
    - Before adding the SkiaSharp package, verify and record in `docs/social-publishing-image-processing.md` (with the read date): the current exact stable version and its MIT license, the bundled native dependencies and their versions from that release's notes, that the bundled libwebp is at or above 1.3.2 (the CVE-2023-4863 fix), that the repository's security advisories list no open advisory against the pinned version, and the result of `dotnet list package --vulnerable` after adding the package. Confirm Windows Kestrel production compatibility and that CI (`ubuntu-latest`, `.github/workflows/ci.yml`) needs `SkiaSharp.NativeAssets.Linux.NoDependencies` in the test project only, never in `PenguinPlank.Infrastructure`.
    - Implement `IImageTransformer` (read facts including the embedded ICC profile, apply the Owner's crop or pad plus aspect-preserving downscale, convert to sRGB honoring the ICC profile, re-encode to standard JPEG) and test it with small generated fixtures, including an MPO-like file, a PNG with transparency and a wide-gamut ICC-tagged fixture within a stated color tolerance.
    - Enforce decoded-image limits before decoding: read declared pixel dimensions and estimated decoded size from the header, reject anything over a configured maximum, reject animated sources, apply a decode timeout and a bounded concurrency limit.
    - _Requirements: 10.1, 10.2, 10.3, 10.5, 10.7_

  - [ ]* 3.3 [G2-C2] Write property test for deterministic preparation
    - **Property 14: Image preparation is deterministic**
    - **Validates: Requirements 10.7**

  - [ ]* 3.4 [G2-C1] Write property test for Owner-confirmed image binding
    - **Property 42: A prepared image exists only after Owner confirmation**
    - **Validates: Requirements 10.6, 10.11, 10.12, 10.13, 15.1**

  - [ ]* 3.5 [G2-C1] Write unit tests for media preparation
    - Cover the three remediation choices with none pre-selected, no output before a choice, an unconfirmed approval leaving no stored image, a checksum mismatch storing nothing, the photo being read only through the planner stores, an in-range photo needing only normalization, an aspect-preserving downscale and JPEG re-encode keeping the aspect ratio with no automatic crop or pad, and the stored image being byte-identical to the confirmed preview.
    - _Requirements: 10.4, 10.9, 10.10, 10.11, 10.12, 10.13_

  - [ ] 3.6 [G2-C2] Checkpoint - Ensure all tests pass
    - Ensure all tests pass, ask the user if questions arise.

- [ ] 4. G2-D: Scheduling, approval and duplicate prevention
  - [ ] 4.1 [G2-D1] Define the publishing gateway ports and `FakeMetaPlatform`
    - Add `IFacebookGateway` (`PublishPhotoAsync` with bytes and caption only, no scheduled-time parameter; `ListRecentPostsAsync`), `IInstagramGateway` (`GetPublishingLimitAsync`, `CreateContainerAsync`, `GetContainerStatusAsync`, `PublishContainerAsync`, `ListRecentMediaAsync`), `PlatformFailure`, `PublishReceipt`, `RemotePost`.
    - Add `FakeMetaPlatform` with an in-memory remote post store, a call recorder, programmable faults (timeout after acceptance, error before acceptance, rate limit, invalid token, read failure), a configurable quota, and the ability to hold a call open until released so a test can expire a lease while the original worker is running. Add a unit test that the Facebook request type has no scheduled-time member.
    - _Requirements: 14.2, 15.10, 23.1, 23.3, 24.5_

  - [ ] 4.2 [G2-D2] Implement `ApprovalService` and extract the event-zone lookup
    - `PreviewReadinessAsync`, `ApproveAsync` (idempotent through the existing idempotency pipeline, optimistic concurrency, requires the Owner-confirmed `PostIntent` for an event source and the confirmed image checksum, resolves the local time through `SchedulingZoneResolver`, creates the snapshot, the `PublishEvidence` row and a Held-or-Scheduled job in one transaction), `WithdrawAsync`, `EvaluateInvalidationAsync`, `GetAsync`, `ListAsync`. Require acknowledgement of every current warning and write audit entries.
    - Extract the lookup in the internal `SocialEventZone` (event zone, business zone, UTC) into a small public pure function that `SocialEventZone` calls, and use it to resolve event start and end instants; where the event end is absent use the next local midnight in the event's timezone after the start as the exclusive end boundary, so the result is an `EventInstants` pair. `ApproveAsync` validates the planned time against the intent window (via `ApprovalReadiness`), allowing advance approval of a correctly scheduled post. Do not copy the lookup.
    - Add a transaction test proving the lifecycle invariant: a failure after the approval row is written leaves no Approved approval without a job (the purge policy relies on it and still fails closed).
    - _Requirements: 2.3, 2.5, 10.8, 10.11, 12.1, 12.2, 12.5, 12.6, 12.7, 12.8, 12.9, 12.10, 12.11, 12.13, 12.14, 12.15, 13.1, 13.7, 13.8, 13.11, 18.1, 18.2, 24.3, 25.2, 25.3, 25.4, 27.1, 27.6, 27.8, 27.11, 28.11, 28.12_

  - [ ] 4.3 [G2-D2] Implement `PlannerStatusBridge`
    - Apply a Published outcome to only the matching channel of the draft through `SocialStatusPolicy` and `ISocialDraftStore`. Block manual status recording for a channel that has an open approval.
    - _Requirements: 15.6, 19.5, 19.6_

  - [ ] 4.4 [G2-D2] Hook invalidation into planner draft mutations
    - Call `ApprovalService.EvaluateInvalidationAsync` after a successful caption save, photo change, date change, refresh or status change in `SocialDraftService`, without changing existing planner behavior or tests.
    - _Requirements: 13.1, 13.2, 13.3, 13.4, 13.5, 19.1_

  - [ ] 4.5 [G2-D4] Implement `MediaDeliveryService`
    - Issue a link with a 256-bit random token (store only the SHA-256), serve exactly one prepared image, return the identical 404 for an unknown, expired, revoked or purged link or when publishing is disabled, revoke links on terminal states, and record served counts without the token.
    - _Requirements: 11.1, 11.2, 11.3, 11.4, 11.5, 11.6, 11.7, 11.8, 11.9, 11.10, 11.11, 11.12, 28.8_

  - [ ] 4.6 [G2-D3] Implement `PublisherService`
    - `RunAsync` takes a claim: gate check, snapshot load, `PublicationEligibilityPolicy` for publishing calls (or `ContainerPreparationPolicy` for container creation), invalidation and `StaleContentPolicy` checks (check point `ContainerCreation` before a container, `PublishCall` before a publishing call), a check that the stored prepared-image bytes hash to the snapshot checksum (mismatch: Held with `ImageChecksumMismatch`, no call), connection check, Instagram quota read, delivery link, container creation and bounded status polling, publish, commit the remote ID in its own write, status machine, planner bridge, link revocation, audit. Re-check publication eligibility with `TimeProvider` immediately before every publishing call. Facebook publishes by direct upload.
    - Unreadable prepared image (G2-B3 follow-up, section 14.5 of the persistence document): a job can be created for an image whose bytes are already gone (a purge deleted them and its commit failed, before the recovery mark). The store does not touch that job. `RunAsync` must treat a prepared image that cannot be opened, is purged, or does not hash to the snapshot checksum as one case: hold the job with `HoldReason = ImageChecksumMismatch` (design error table, Requirement 15.1) before any container creation or publishing call, never publish and never retry it as a transient error. Add a test with an image record whose bytes are missing.
    - Commit the attempt record and `PublishCallStartedAtUtc` before the publishing call, under the claim's fencing token. Every write carries the claim; a `LeaseLost` result stops the worker. Treat every outcome where Meta may have accepted the call as `PublishingOutcomeUnknown`, never `Failed`, and never auto-retry it. Keep each Destination independent. Hold with `StaleContent` when stale and record the rule. Show Page Publishing Authorization and two-factor failures in plain words. Reject carousel, Reel and video as unsupported.
    - `RetryAsync` and `ResolveManuallyAsync` take Idempotency-Keys. Pass `CancellationToken` to every gateway call.
    - Obligations carried from G2-A3 (one transaction for call start and `PublishStarted`, guarded `OwnerRetry` and `PermanentFailure`, where a retryable failure runs, gateway classification): see design.md, "Application-layer obligations carried from G2-A3", items 1, 2, 6 and 7.
    - _Requirements: 1.3, 5.4, 13.6, 14.9, 15.1, 15.2, 15.3, 15.4, 15.5, 15.6, 15.7, 15.8, 15.9, 15.10, 15.11, 16.3, 16.4, 16.5, 17.1, 17.2, 17.3, 17.8, 17.9, 17.10, 17.11, 17.12, 17.14, 17.16, 17.17, 26.1, 26.5, 27.3, 27.4, 27.5, 27.7, 27.9, 27.11_

  - [ ] 4.7 [G2-D3] Implement `ReconcilerService`
    - Read remote state through the gateway for the job's platform, apply `ReconciliationMatcher`, apply the status event, and allow exactly one repeated attempt only when the read succeeded and found no match. Keep the job `PublishingOutcomeUnknown` (returning `ReconciliationRequired`) when the read fails or is ambiguous. Match a remote identifier that a stale worker appended to the audit log.
    - Obligations carried from G2-A3 (atomic `ReconciledNoMatch` record with `ReconcileNoMatch` after `RepeatAttemptPolicy.Decide`, complete reconciliation read, Requirement 17.4 Confirmed-method gate): see design.md, "Application-layer obligations carried from G2-A3", items 3, 4 and 5.
    - _Requirements: 17.4, 17.5, 17.6, 17.7, 17.21_

  - [ ] 4.8 [G2-D4] Implement `SchedulerService` with lease takeover
    - `TickAsync` evaluates tokens, runs lease takeover through `AttemptTakeoverPolicy` (an outstanding or unknown publish call becomes `PublishingOutcomeUnknown` and goes to reconciliation; otherwise the job returns to Scheduled), then runs two separate queries: publication due (both platforms, `PublicationEligibilityPolicy`, claim for publish) and container preparation due (Instagram only, `ContainerPreparationPolicy`, claim for preparation, container id committed and the job left Scheduled). Jobs past the single `LateStartToleranceMinutes` are Held with `MissedPost`. Two concurrent instances cannot both claim a job. Time comes only from `TimeProvider`. Make no scheduling call to Meta.
    - _Requirements: 1.4, 14.1, 14.3, 14.4, 14.5, 14.6, 14.8, 14.10, 17.13, 17.17, 17.18, 17.19, 17.20, 25.6, 26.1, 26.3, 26.4_

  - [ ] 4.9 [G2-D4] Implement `PreparedImagePurgeService`
    - `PurgeDueAsync` lists candidates, runs `PreparedImagePurgePolicy` against references re-read inside the purge transaction, deletes the bytes through `IPreparedImageStore`, then sets `PurgedAtUtc`. A failed byte delete leaves the record unpurged. It never touches the planner photo store or media library and never changes `PublishEvidence`.
    - Purge recovery (G2-B3 follow-up, `docs/social-publishing-persistence.md` section 14.5): a purge whose byte delete succeeded but whose commit failed leaves an unpurged record with missing bytes. Before listing new candidates the service finds unpurged records whose bytes the file store reports absent and calls `MarkPurgedAsync(request, PurgeMarkMode.BytesConfirmedMissing, ct)` with a fresh `AuditEntryId`. Only this caller uses that mode, and only after the file store reported the content absent; the store marks the record purged even when a reference was created in the window and appends a system audit entry.
    - _Requirements: 28.2, 28.3, 28.4, 28.5, 28.6, 28.7_

  - [ ]* 4.10 [G2-D3] Write property test for disabled publishing
    - **Property 1: Disabled publishing makes no Meta call**
    - **Validates: Requirements 1.3, 1.4**

  - [ ]* 4.11 [G2-D4] Write property test for delivery URL servability
    - **Property 16: Delivery URL servability**
    - **Validates: Requirements 11.1, 11.3, 11.4, 11.5, 28.8**

  - [ ]* 4.12 [G2-D2] Write property test for snapshot immutability under edits
    - **Property 18: Snapshots survive draft edits**
    - **Validates: Requirements 12.3, 12.4**

  - [ ]* 4.13 [G2-D3] Write property test for invalidation stopping content creation
    - **Property 21: Invalidation stops content creation**
    - **Validates: Requirements 13.6**

  - [ ]* 4.14 [G2-D2] Write property test for idempotent approval and manual actions
    - **Property 22: Approve and manual actions are idempotent**
    - **Validates: Requirements 12.11, 17.12**

  - [ ]* 4.15 [G2-D3] Write property test for destination independence
    - **Property 23: Destinations are independent**
    - **Validates: Requirements 12.13, 15.4, 15.5, 15.6**

  - [ ]* 4.16 [G2-D3] Write property test for remote ID persistence
    - **Property 26: Remote ID is committed before the next step**
    - **Validates: Requirements 15.2**

  - [ ]* 4.17 [G2-D3] Write property test for reconciliation matching
    - **Property 29: Reconciliation matching**
    - **Validates: Requirements 17.3, 17.4, 17.5, 17.6, 17.7, 17.28**

  - [ ]* 4.18 [G2-D4] Write property test for no duplicate remote post
    - **Property 30: No duplicate remote post**
    - **Validates: Requirements 14.4, 17.1, 17.2, 17.3, 17.14, 17.19**

  - [ ]* 4.19 [G2-D4] Write property test for the single late-start tolerance
    - **Property 34: One tolerance gates automatic start and missed-post recovery**
    - **Validates: Requirements 14.5, 25.6, 25.7**

  - [ ]* 4.20 [G2-D3] Write property test for stale content by post intent
    - **Property 35: Stale content is decided by post intent**
    - **Validates: Requirements 27.2, 27.3, 27.4, 27.5, 27.7, 27.8, 27.9, 27.10, 27.11**

  - [ ]* 4.21 [G2-D3] Write property test for already-Published Destinations never repeating
    - **Property 36: Published Destinations are never repeated by the other Destination's outcome**
    - **Validates: Requirements 17.16**

  - [ ]* 4.22 [G2-D4] Write property test for early publication and container independence
    - **Property 38: Nothing publishes early, and container preparation never triggers Facebook publication**
    - **Validates: Requirements 26.1, 26.3, 26.4, 26.5, 26.6, 26.7**

  - [ ]* 4.23 [G2-D3] Write property test for stale precedence over the tolerance
    - **Property 39: Stale content takes precedence over the late-start tolerance**
    - **Validates: Requirements 25.8**

  - [ ]* 4.24 [G2-D4] Write property test for lease takeover
    - **Property 40: Lease takeover never repeats a potentially successful publication**
    - **Validates: Requirements 17.18, 17.19, 17.20, 17.27**

  - [ ]* 4.25 [G2-D4] Write property test for fencing
    - **Property 41: A stale fencing token cannot record an outcome**
    - **Validates: Requirements 17.17, 17.18, 17.21**

  - [ ]* 4.26 [G2-D4] Write property test for the purge decision and evidence survival
    - **Property 43: Purge never removes a referenced image and never removes evidence**
    - **Validates: Requirements 28.2, 28.3, 28.5, 28.7, 28.11**

  - [ ]* 4.27 [G2-D4] Write unit tests for approval, publisher, reconciler, scheduler, delivery and purge
    - Cover the order of checks, failure message mapping per failure kind, quota exhausted and read failed Held jobs, unsupported content type, late start Held as MissedPost, manual resolution needing an https URL, `CancellationToken` propagation, an event-zone extraction test, an active-event HappeningNow approval, event detail edits invalidating the approval, and a stale job inside the tolerance being blocked.
    - Add the boundary tests with `FakeTimeProvider` for BOTH Facebook and Instagram at one second before, exactly at and one second after the planned instant, the Instagram container window start and planned-instant boundaries, a job exactly at the late-start tolerance (starts) and one second beyond (Held as MissedPost), and a test that Instagram container preparation inside its window does not trigger Facebook publication.
    - Add the event-window tests: a missing event end resolving to the next local midnight (including across a daylight saving change), approve and publish boundary tests one second before, exactly at and one second after each Intent_Window boundary, advance approval of a HappeningNow post days ahead, and a prepared image whose bytes no longer match the snapshot checksum being held without a call.
    - Add the lease tests with a fake gateway and fake clock: lease expiry while the original worker is still running, lease expiry while a remote publishing request is outstanding (accepted and not yet accepted), takeover with no publish call started, and takeover with only container creation outstanding.
    - _Requirements: 13.3, 14.9, 15.1, 15.7, 15.8, 15.9, 15.10, 16.3, 16.4, 16.6, 17.6, 17.15, 17.18, 17.19, 17.20, 25.6, 25.8, 26.6, 26.7, 27.6, 27.8, 27.11_

  - [ ] 4.28 [G2-D4] Checkpoint - Ensure all tests pass
    - Ensure all tests pass, ask the user if questions arise.

- [ ] 5. G2-E: Platform integrations using fakes
  - [ ] 5.1 [G2-E1] Define Meta connect, token and Page ports, route policies and fakes
    - Add `IMetaConnectGateway`, `IMetaTokenInspector`, `IMetaPageGateway`, `TokenGrant`, `TokenFacts`, `MetaRoutePolicy`, `FacebookLoginRoutePolicy` (MVP permissions only, route marked provisional) and `InstagramLoginRoutePolicy`, with `FakeMetaConnectGateway`, `FakeMetaTokenInspector` and `FakeMetaPageGateway`.
    - Add unit tests that the MVP permission list equals the four approved permissions and that no future-feature permission is present.
    - _Requirements: 3.1, 3.2, 3.5, 3.13, 8.1, 8.2, 8.3, 23.1_

  - [ ] 5.2 [G2-E2] Implement `ConnectionService`
    - Start connect (random single-use state, hash and expiry stored), complete connect (verify state, exchange, verify scopes with `PermissionSetEvaluator`, save through `ITokenVault`, record scopes, type, issue and expiry, audit), status, disconnect (delete ciphertext, hold unpublished jobs, audit) and Owner confirmations (account type, Page Publishing Authorization, two-factor).
    - Every method takes `ActorContext` and returns `Forbidden` for a non-Owner. Return no token in any model. Show the vault health state and treat a missing key-ring part as NeedsAttention.
    - _Requirements: 2.3, 3.3, 3.4, 3.5, 3.6, 3.7, 3.8, 3.11, 3.12, 4.22, 20.1, 20.3_

  - [ ] 5.3 [G2-E2] Implement `TokenMonitorService`
    - Evaluate each platform with `TokenExpiryPolicy` and `TimeProvider`, set `ConnectionState`, raise the advance warning, hold jobs on NeedsRenewal, handle an invalid-token signal from any gateway failure, apply the resume-by-Owner rules, refresh on the Instagram Login route when due, and warn when the Data Protection certificate crosses each `CertificateExpiryWarningDays` threshold (60, 30 and 7 days by default) before expiry.
    - _Requirements: 4.18, 5.1, 5.2, 5.3, 5.4, 5.5, 5.6, 5.7, 5.8, 5.9, 5.10_

  - [ ] 5.4 [G2-E3] Implement `PageDiscoveryService`, `DiagnosticService` and `DiagnosticSummaryBuilder`
    - Run the five ordered strategies as `IPageDiscoveryStrategy` objects; skip any strategy that needs a live call with NotRun unless an Owner authorization reference is supplied; verify Page tasks with `PageTaskPolicy`; produce `PageDiscoveryReport`.
    - `DiagnosticService` is disabled by default, takes no token input, calls only read-only gateway methods and builds `DiagnosticSummary` through the pure allowlist projector; it writes an audit entry per run.
    - _Requirements: 6.1, 6.2, 6.3, 6.4, 6.5, 6.8, 6.9, 7.1, 7.2, 7.3, 7.4, 7.5, 7.6, 7.7, 7.8_

  - [ ] 5.5 [G2-E3] Implement the fail-closed Meta adapters
    - Register adapters for every Meta port that return a `PublishingDisabled` style failure, make no network access and construct no `HttpClient`. These are the default registration.
    - _Requirements: 1.8, 1.9, 23.8_

  - [ ]* 5.6 [G2-E2] Write property test for connect state handling
    - **Property 3: Connect state is single-use and bound**
    - **Validates: Requirements 3.3**

  - [ ]* 5.7 [G2-E2] Write property test for renewal holding jobs
    - **Property 9: Renewal holds every unpublished job**
    - **Validates: Requirements 5.5**

  - [ ]* 5.8 [G2-E3] Write property test for authorization-gated discovery
    - **Property 11: No live discovery without authorization**
    - **Validates: Requirements 6.8, 7.8**

  - [ ]* 5.9 [G2-E3] Write property test for the diagnostic summary
    - **Property 12: Diagnostic summary is an allowlist projection**
    - **Validates: Requirements 6.9, 7.5, 7.6, 7.9**

  - [ ]* 5.10 [G2-E3] Write unit tests for connection, token monitor, discovery and diagnostic
    - Cover disconnect, scope-missing NeedsAttention, Forbidden for Staff, the disabled diagnostic, the Page link and tasks, the five-item report, the certificate expiry warnings at 60, 30 and 7 days (one second before, at and after each threshold, with `FakeTimeProvider`) and a missing key-ring part.
    - _Requirements: 2.3, 3.7, 3.11, 4.22, 6.5, 7.1, 7.2_

  - [ ] 5.11 [G2-E3] Checkpoint - Ensure all tests pass
    - Ensure all tests pass, ask the user if questions arise.

- [ ] 6. G2-F: UI, diagnostics and recovery
  - [ ] 6.1 [G2-F1] Add contracts
    - Add request and response DTOs under `PenguinPlank.Contracts` for connection status (including vault health, the certificate expiry date and its crossed warning threshold, and the unresolved-failure attention count and oldest age), connect start, confirmations, diagnostic and discovery requests, approval review (remediation choices, intent suggestion), image preview, approve (intent, remediation, confirmed checksum), withdraw, job actions, audit entries and history. No token, secret, authorization code or raw Meta field exists in any contract. Add a test that scans contract property names for forbidden words.
    - _Requirements: 3.6, 4.2, 7.3, 10.10, 10.11, 18.5, 27.1_

  - [ ] 6.2 [G2-F1] Add the Owner-only endpoints and the public delivery route
    - Add the routes in the design under `/api/v1/social-publishing` using the planner's `OwnerOnly` group pattern, with Idempotency-Key and `If-Match` where specified, ProblemDetails mapping and the connect callback. Add `POST /drafts/{draftId}/image-preview` (rate limited, `Cache-Control: no-store`, stores nothing) and `GET /media-delivery/{token}` as the only public route, rate limited, 404 when publishing is disabled.
    - _Requirements: 2.1, 2.2, 2.4, 2.5, 2.7, 3.3, 10.10, 10.11, 11.10, 11.12, 21.2_

  - [ ] 6.3 [G2-F1] Wire the composition root and hosted services
    - Bind and validate `SocialPublishing` options at startup, register stores, services, fail-closed adapters (default), the vault with its certificate and key ring configuration, and the image transformer. Add `PublishSchedulerHostedService` and `PreparedImagePurgeHostedService` following the existing hosted-service pattern. The scheduler does nothing while `PublishingEnabled` is false; purging does not depend on the flag.
    - _Requirements: 1.1, 1.2, 1.4, 1.7, 14.3, 23.5, 23.8, 28.7_

  - [ ] 6.4 [G2-F2] Add the typed client and its fake
    - Add `IPublishingApiClient` and `PublishingApiClient` over `ApiRequestSender`, register them in `ApiClientServiceCollectionExtensions`, and add `FakePublishingApiClient` for tests.
    - _Requirements: 2.6_

  - [ ] 6.5 [G2-F2] Add the Meta connection page and navigation entry
    - Add `/marketing/publishing/connection` inside `OwnerOnly`: flags read from the server, state per platform, expiry warning with date, the Data Protection certificate expiry warning at 60, 30 and 7 days, the vault health state with a "run recovery first" message, Owner confirmations, visibility status with its notice, Connect and Disconnect, and the "Meta connection needs renewal" state. Use Bootstrap form markup. Show no token.
    - _Requirements: 2.6, 4.22, 5.2, 5.9, 20.1, 20.2, 21.4_

  - [ ] 6.6 [G2-F3] Add the approval panel, image remediation and history page
    - Add a per-channel approval panel to `SocialDraftEditor` (photo choice, planned time with the fall-back occurrence choice, intent selection with the event-timing suggestion, the three image remediation choices with none selected and an interactive crop with preview, padding with a colour selector, replacement, a confirm step for the final preview, review, warning acknowledgement, Approve, Withdraw, status and history) and a `/marketing/publishing/history` page. Keep the manual export controls visible in every state and show the visibility notice before the first publish approval.
    - _Requirements: 2.6, 10.4, 10.10, 10.11, 12.7, 12.8, 18.5, 19.1, 19.2, 19.3, 19.4, 21.5, 25.4, 27.1_

  - [ ]* 6.7 [G2-F1] Write integration tests for the API
    - Cover the auth matrix on every route (anonymous 401, Staff 403, Owner success), the delivery route (expiry, revocation, purged image, one file only, headers, rate limit, disabled), Idempotency-Key replay, image preview storing nothing, the sentinel test that no order, buyer, cost or note text reaches a snapshot, and that the default composition performs no network access.
    - _Requirements: 1.8, 2.1, 2.2, 2.4, 2.5, 2.7, 10.11, 11.4, 11.6, 11.7, 11.8, 11.10, 11.12, 12.12, 28.8_

  - [ ]* 6.8 [G2-F3] Write bUnit component tests
    - Cover the connection page states, the approval review and acknowledgement, the three remediation choices with none selected, intent selection, invalidation display, manual export visible while disabled, failed, held and unknown, and Staff blocked.
    - _Requirements: 2.6, 5.9, 10.10, 12.7, 12.8, 19.2, 19.3, 19.4, 21.4, 21.5, 27.1_

  - [ ]* 6.9 [G2-F3] Write one Playwright browser test against fakes
    - Approve a draft, see Held (publishing disabled), edit the caption, see the approval Invalidated, and confirm the manual export still works. No Meta call, and 390 px layout has no sideways scroll.
    - _Requirements: 12.5, 13.1, 19.2_

  - [ ] 6.10 [G2-F4] Write `docs/social-publishing.md` and the recovery documentation
    - Cover purpose, scope and MVP, the disabled-by-default flags and what enabling needs, the configuration reference (the single `LateStartToleranceMinutes`, retention values, `UnresolvedFailureAttentionDays`, the dedicated certificate thumbprint option, the `CertificateExpiryWarningDays` list `[60, 30, 7]`, timezone), the Data Protection certificate lifecycle (creation with RSA 3072 and three-year validity, store location, thumbprint configuration, private-key ACL for the service identity and authorized recovery administrators, expiry monitoring, rotation of the certificate itself with the previous certificate retained through `UnprotectKeysWithAnyCertificate`), and the Key_Recovery_Set backup (BOTH the key-ring files and the certificate with its private key) to a dedicated encrypted off-host location separate from routine database and media backups, with a daily change check, a backup after key generation, rotation and certificate replacement and before host migration, and the Recovery_Credential (PFX password) kept by the Owner in a password manager separate from the backup. Record that the actual backup destination is a configuration item completed before production deployment.
    - The recovery, restore and host-migration procedures MUST require BOTH the encrypted key-ring files AND the certificate with its private key, MUST state that neither alone is sufficient, and MUST NOT describe recovery from the key ring alone, DPAPI, regenerated keys or re-protection with the machine key. Add a clean-environment rehearsal checklist using fake credentials, and the reconnect procedure for the case where recovery fails.
    - Add a pointer in `docs/runbook-deployment-backup-restore.md` stating that the Key_Recovery_Set is backed up outside the routine set and restored before the application starts. Also document the scheduling timezone and DST handling, the late-start tolerance and "Needs Owner decision: missed", post intent and the stale rules, image remediation and Owner confirmation, retention and purge, the Owner-gated activity table and the known limitations. State explicitly that approving the token-store architecture does not authorize storing a real Meta credential (Req 4.15). Reference `docs/social-publishing-image-processing.md` for the SkiaSharp findings.
    - _Requirements: 1.1, 1.2, 4.4, 4.15, 4.16, 4.17, 4.18, 4.19, 4.20, 4.21, 4.22, 10.4, 20.1, 21.1, 24.4, 25.1, 25.6, 27.2, 28.1, 28.2_

  - [ ]* 6.11 [G2-F4] Write the repository secret scan test
    - Fail when source, configuration or fixtures contain a token-like string or a `client_secret=` literal.
    - _Requirements: 4.5_

  - [ ] 6.12 [G2-F4] Record the documentation re-read results
    - Read the cited Meta pages (documentation only, no Meta API call). Record in `docs/social-publishing.md`, with the read date: whether `pages_show_list` is needed for photo posts, whether `ads_management` or `ads_read` apply to a portfolio-held Page role, the Facebook photo format, size and count limits and `url` fetch conditions, or mark each as unresolved with the G3 test that resolves it. If a limit is found, set it in the `FacebookLimits` option defaults.
    - _Requirements: 8.4, 8.5, 9.1, 21.1_

  - [ ] 6.13 [G2-F3] Surface unresolved Failed jobs for Owner attention
    - Add the pure `UnresolvedFailurePolicy.Evaluate(failedAtUtc, now, attentionDays)`, which returns true only when the Failed job's age is strictly greater than `UnresolvedFailureAttentionDays` (default 7). Add the query and the status fields (count and oldest age, no secrets) to the connection status response, and show them on the connection page and the history page with a link to the job's retry, cancel and mark-as-published actions. A job that is retried, cancelled or resolved is no longer surfaced. Set `FailedAtUtc` when a job becomes Failed and clear it on retry.
    - Add unit tests with `FakeTimeProvider` at one second before, exactly at and one second after the threshold, a custom threshold, and a bUnit test that the attention notice appears and disappears.
    - _Requirements: 28.2, 28.10_

  - [ ] 6.14 [G2-F4] Final checkpoint - Ensure all tests pass
    - Ensure all tests pass, ask the user if questions arise.

- [ ] 7. G2-G: Owner-gated real-Meta work (stop and ask before each task; never auto-executed)
  - [ ] 7.1 [G2-G] OWNER-GATED: Implement real Meta adapters against canned responses
    - Authorization needed: the Owner confirms the provisional route (Facebook Login) and tells you to start. No Live_Call is made.
    - Implement the Meta port adapters with `HttpClient`, header-based tokens where Meta supports them, the exception scrubber, no URL logging and a guard that refuses to send unless `PublishingEnabled` or the diagnostic switch is true. Test with a fake `HttpMessageHandler` that returns documented response shapes and fails the test if any real host is contacted. Register them only when the Owner sets a named option; the default stays fail-closed.
    - _Requirements: 1.9, 3.9, 3.10, 4.7, 22.3, 22.6, 23.8_

  - [ ] 7.2 [G2-G] OWNER-GATED: Rehearse key recovery on a clean environment with fake credentials
    - Authorization needed: the Owner starts the rehearsal and names the clean environment and an encrypted off-host storage location for the rehearsal backup (the production backup destination is configured before production deployment and is checked in task 7.3). No Meta call and no real credential are involved.
    - Following `docs/social-publishing.md`, protect fake tokens with a dedicated test certificate, back up BOTH the encrypted key-ring files AND the certificate with its private key to the dedicated off-host location with the Recovery_Credential held separately, then restore both on the clean environment and verify decryption; also confirm that restoring only the key ring, or only the certificate, fails closed. Record the date, environment and result in `docs/social-publishing.md`. This record is the gate for task 7.3.
    - _Requirements: 4.10, 4.19, 4.20, 4.21, 4.22_

  - [ ] 7.3 [G2-G] OWNER-GATED: Confirm the certificate and authorize storing the first real token
    - Authorization needed: the Owner confirms the dedicated Data Protection certificate (not the TLS certificate; RSA 3072, three-year validity), its thumbprint, store location and private-key ACL, the key ring location, that the production backup destination is configured with the daily change check, and that the PFX password is held in a password manager separate from the backup; confirms the rehearsal of task 7.2 is recorded; and then, separately, approves storing the first real token. Approving the architecture in task 2.4 and this task's rehearsal step does NOT by itself authorize storing a real credential (Req 4.15); that is this task's own, later authorization.
    - Apply the migration only after the Owner backs up the database and instructs it. Confirm that a stored value is ciphertext and that logs contain no token.
    - _Requirements: 4.1, 4.4, 4.10, 4.15, 4.16, 4.17, 22.3_

  - [ ] 7.4 [G2-G] OWNER-GATED LIVE: Run the Owner-authorized Page discovery investigation
    - Authorization needed: the Owner approves the permission request (including `business_management` for strategy 1) and each live read, in writing, before the run. Record the authorization reference in the audit log.
    - Run the five items through `PageDiscoveryService` using the Owner-only route, with no token typed or printed. Add a dated run block to `docs/meta-publishing-eligibility.md` naming the confirmed cause or stating it stays unconfirmed, with no IDs, tokens or usernames, and record the Facebook route decision in `docs/social-publishing.md`. The Instagram route stays PROVISIONAL unless this evidence and the publishing-token evidence settle it.
    - _Requirements: 3.13, 6.2, 6.5, 6.6, 6.7, 6.8, 6.9, 6.10, 8.7, 22.3_

  - [ ] 7.5 [G2-G] OWNER-GATED LIVE: First server-side diagnostic run
    - Authorization needed: the Owner approves the run and switches `DiagnosticEnabled` on for it, then off afterwards.
    - Run the diagnostic and record the redacted summary (token type, validity, expiry, scopes, granular scope target counts) in `docs/meta-publishing-eligibility.md`.
    - _Requirements: 7.1, 7.8, 22.3_

  - [ ] 7.6 [G2-G] OWNER-GATED LIVE: Verify token exchange and read access through the connect flow
    - Authorization needed: the Owner approves the exchange and the handling of the app secret by the server.
    - Complete a connect, record the observed token lifetime and that the token works for READ calls. This task verifies token exchange and read access ONLY. It does not establish that any token type is accepted for publishing; publishing-token compatibility stays UNRESOLVED until a separately authorized controlled test (G3). Mark the lifetime as documented only if the exchange is not run.
    - _Requirements: 3.4, 5.11, 22.1, 22.2, 22.3, 22.7_

  - [ ] 7.7 [G2-G] OWNER-GATED: Expose the delivery route on the production host
    - Authorization needed: the Owner approves the security change of a public route.
    - Configure the host and reverse proxy so only `/media-delivery/{token}` is public, with rate limiting, and confirm it returns 404 while `PublishingEnabled` is false. Do not enable publishing.
    - _Requirements: 11.10, 22.3_

## Notes

- Tasks marked with `*` are optional and can be skipped for a faster MVP, but the Owner's G2 acceptance expects every property test to run. The two property tests in the first PR, tasks 1.4 (Property 37) and 1.5 (Property 25), are MANDATORY and carry no `*` marker.
- Group 7 is Owner-gated and never auto-executed. No task in group 7 starts without the named authorization, and none of them enables `PublishingEnabled`, changes Meta app mode, publishes, schedules at Meta or uploads media. Controlled test posts per content type belong to G3.
- Each task references the requirements it satisfies. The traceability table at the end of requirements.md maps each G1 condition to criteria. The 28 requirements in requirements.md are covered by these tasks.
- Property tests validate the 44 correctness properties in design.md. Unit tests cover examples and edge cases. SQL behavior is tested only against real SQL Server.
- Increment pull requests: A1 (tasks 1.1 to 1.6) is the first PR and is defined in the design section "First pull request: G2-A1". Later increments follow the PR sequence in the increment map and none may be merged as a single PR covering all of G2.
- Task 7.6 verifies token exchange and read access only. Publishing-token compatibility is UNRESOLVED until a separately authorized controlled test (G3).
- This plan depends on G1 (`docs/g1-meta-publishing-eligibility`, PR #58) merging before the branch containing this plan merges.

## Task Dependency Graph

```json
{
  "waves": [
    { "id": 0, "tasks": ["1.1", "1.2"] },
    { "id": 1, "tasks": ["1.3"] },
    { "id": 2, "tasks": ["1.4", "1.5"] },
    { "id": 3, "tasks": ["1.6"] },
    { "id": 4, "tasks": ["1.7", "1.8", "1.9", "1.11", "1.20", "1.22", "1.23", "1.24"] },
    { "id": 5, "tasks": ["1.10", "1.21"] },
    { "id": 6, "tasks": ["1.12", "1.13", "1.14", "1.15", "1.16", "1.17", "1.18", "1.19", "1.25", "1.26", "1.27", "1.28", "1.29", "1.30", "1.31", "1.32"] },
    { "id": 7, "tasks": ["1.33"] },
    { "id": 8, "tasks": ["2.1"] },
    { "id": 9, "tasks": ["2.2", "2.4", "2.5"] },
    { "id": 10, "tasks": ["2.3"] },
    { "id": 11, "tasks": ["2.6", "2.7", "2.8", "2.9", "2.10"] },
    { "id": 12, "tasks": ["2.11"] },
    { "id": 13, "tasks": ["3.1", "5.1"] },
    { "id": 14, "tasks": ["3.2", "5.2", "5.3", "5.4", "5.5"] },
    { "id": 15, "tasks": ["3.3", "3.4", "3.5", "5.6", "5.7", "5.8", "5.9", "5.10"] },
    { "id": 16, "tasks": ["3.6"] },
    { "id": 17, "tasks": ["5.11"] },
    { "id": 18, "tasks": ["4.1"] },
    { "id": 19, "tasks": ["4.2", "4.3", "4.5", "4.9"] },
    { "id": 20, "tasks": ["4.4", "4.6", "4.7"] },
    { "id": 21, "tasks": ["4.8"] },
    { "id": 22, "tasks": ["4.10", "4.11", "4.12", "4.13", "4.14", "4.15", "4.16", "4.17", "4.18", "4.19", "4.20", "4.21", "4.22", "4.23", "4.24", "4.25", "4.26", "4.27"] },
    { "id": 23, "tasks": ["4.28"] },
    { "id": 24, "tasks": ["6.1"] },
    { "id": 25, "tasks": ["6.2", "6.4"] },
    { "id": 26, "tasks": ["6.3", "6.5", "6.6"] },
    { "id": 27, "tasks": ["6.7", "6.8", "6.9", "6.10", "6.11"] },
    { "id": 28, "tasks": ["6.12", "6.13"] },
    { "id": 29, "tasks": ["6.14"] },
    { "id": 30, "tasks": ["7.1", "7.2"] },
    { "id": 31, "tasks": ["7.3", "7.7"] },
    { "id": 32, "tasks": ["7.4"] },
    { "id": 33, "tasks": ["7.5"] },
    { "id": 34, "tasks": ["7.6"] }
  ]
}
```
