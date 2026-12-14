# Implementation Plan: Social Publishing G3

## Overview

G3 makes real publishing to the Owner's Facebook Page and Instagram professional account happen, safely, under Owner control. This plan depends on G1 (`docs/meta-publishing-eligibility.md`) and on G2 (`.kiro/specs/social-publishing-g2`): G2 increments A to F must be merged and verified on fakes, and the outcomes of G2 tasks 7.1 to 7.7 must be recorded, before any gated task in groups 4 to 6 starts. Code groups 1 and 2 can start once G2 increments A to F are merged. Every G3 code task also depends on the G2-A3 `HoldReason` enum (G2 task 1.20) being merged: G3 does not create or redefine `HoldReason`, and task 1.1 appends only `PlatformDisabled` to that enum.

Approving this specification authorizes no implementation and no live Meta activity.

The plan has six groups:

- Group 1 (G3-A) adds the pure Domain policies: the authorization gate with its emergency shutdown rule, post-specific authorization binding, the authorization validity ceiling, publishing modes, rollout stages, the observation window, test-content and cleanup rules, the credential expiry warning policy and the evidence redactor.
- Group 2 (G3-B) adds the ports, persistence, the HTTP gate handler, application services, the Owner-only API, and the web controls (kill switch, authorization, rollout, evidence, monitoring) on a separate Live verification page. It is tested against fakes and reuses the G2 audit service, approval snapshot and scheduler.
- Group 3 (G3-C) writes the operating guide, the evidence document, the runbooks and the documentation re-read. It makes no Meta call.
- Group 4 (G3-D) is the Owner-gated verification stage and the controlled test posts. Each test post is verified, reconciled and only then cleaned up.
- Group 5 (G3-E) is the Owner-gated staged rollout: seven days and three clean supervised posts per platform before that platform's supervised stage is left.
- Group 6 (G3-F) is the Owner-gated closeout: audit review, retention check, exit criteria and the completion decision.

Groups 1 to 3 make no Meta call, create no post, upload nothing, request no permission and do not apply a migration. Every task in groups 4 to 6 is Owner-gated: the executing agent MUST stop and ask the Owner for the named authorization before starting it, and MUST NOT start it otherwise. No live call is made in any task that is not marked OWNER-GATED LIVE.

This plan edits no file under `Steering/`. Marking G3 complete in `Steering/Penguin-Plank-Kiro-Spec.md` is a separate Owner decision (task 6.3 records the decision; the edit is a separate pull request).

### Gate protocol for every OWNER-GATED LIVE task

1. The Owner writes the authorization as an entry in `docs/social-publishing-g3-evidence.md` (activity id, exact allowed calls and counts, target, data touched, evidence to record, abort and cleanup path, validity end of at most 240 minutes and no longer than the activity's own maximum) and commits or saves it before the run.
2. The Owner records the matching Authorization_Record through the Owner-only route, with the document reference (for a supervised real post, a Post_Authorization bound to that post). The agent confirms the record is Active and stops if it is not.
3. The agent runs only the calls in the record. A denied call is a stop, not something to work around. If the platform's mode is Off or publishing is disabled, no content-creating call runs, whatever record exists.
4. The agent builds the Evidence_Record through the evidence service and gives the Owner the formatted run block. The Owner reviews it and pastes it into the evidence document (and into `docs/meta-publishing-eligibility.md` where the task says so).
5. Cleanup runs by the Cleanup_Deadline and its result is recorded, after the verification reads and the reconciliation rehearsal for that object. A failed cleanup stops the plan.
6. The agent revokes any unused authorization remainder.

No token, app secret, authorization code, Delivery_URL token, numeric Page or Instagram identifier, username or raw Meta response is typed, printed, committed or pasted at any step.

### Conventions for code tasks

- Follow `.kiro/steering/coding-standards.md`: constructor injection, `TimeProvider`, `Result`, validated options, `CancellationToken` on I/O methods, `_camelCase` private fields, xUnit tests named `Method_Scenario_ExpectedBehavior`.
- Property tests use CsCheck (already in `tests/UnitTests`) with at least 100 iterations and a comment `Feature: social-publishing-g3, Property N: <title>`. Time-dependent tests use `FakeTimeProvider`.
- No test contacts Meta. Fake `HttpMessageHandler` instances fail the test if a real host is contacted.
- Do not apply a migration to the dev database. Back up first if the Owner asks to apply one. Add no package.
- Reuse the G2 types named in the design (audit service, approval snapshot, status machine, reconciler, redactor, scheduler); add no second audit store and no second approval concept. Edit G2 files only where a task says so. Do not change the Planner approval panel.
- Run `dotnet build`, the relevant tests and `dotnet format --verify-no-changes`, and report what ran.

## Tasks

- [ ] 1. G3-A: Domain policies for the authorization gate, modes, rollout, warnings and evidence
  - [ ] 1.1 [G3-A] Add the error code, enums, constants and the hold reason value
    - Append `LiveAuthorizationRequired = 38` to `ErrorCode` (`src/PenguinPlank.Domain/Common/ErrorCode.cs`) after `ReconciliationRequired = 37`, with an XML doc comment, its case in `ErrorCodeHttpMapping` (409) and an `InlineData` row; extend `ErrorCodePinningTests` to pin 38 and keep 1 to 37 unchanged.
    - In `PenguinPlank.Domain.Marketing.Publishing.Live` add `PlatformMode` (Off, ControlledTestOnly, Enabled; ordered), `RolloutStage` (S0Off to S4Steady; ordered), `LiveCallClass` (ContentCreating, DiagnosticRead, CleanupDelete, PermissionRequest, TokenExchange), `CleanupState`, `DefectCategory` and `LiveCallDecisionReason`. Add the constants `AuthorizationLimits.HardMaximumMinutes = 240` and `RolloutMinimums` (`ObservationWindowDays = 7`, `CleanSupervisedPosts = 3`).
    - Append the single value `PlatformDisabled` to the existing `HoldReason` enum established by G2-A3 (G2 task 1.20; existing values `MissedPost`, `StaleContent`, `ImageChecksumMismatch` and the rest per the G2 design). Do not define a second `HoldReason` and do not add another hold reason.
    - Add unit tests for the enum ordering, the constants and the pinned error code.
    - _Requirements: 2.2, 3.1, 3.3, 4.13, 24.4_

  - [ ] 1.2 [G3-A] Implement the live call authorization policy, shutdown rule, post binding, catalogues and budget ledger
    - Add `LiveCallDescriptor` (with `ContentFacts`), `LiveCallClassifier`, `AuthorizationRecord`, `AuthorizationCallBudget`, `StandingCallCatalogue`, `LiveActivityCatalogue` (the design catalogue as data, LA-00 to LA-12, with call classes and maximum validity), `AuthorizationLimits.EffectiveMaximum` and `ValidateOption`, `EmergencyShutdownPolicy`, `PostAuthorizationPolicy` (`Check`, `SupervisionRequired`), `LiveCallAuthorizationPolicy.Decide` and `AuthorizationLedger.Consume`.
    - `Decide` is a pure function of the descriptor, active records, mode state, rollout decision, publishing flag and `now`, evaluated in the design's order: classify, then emergency shutdown (an Off platform denies every content-creating call before any record is read), then mode and records. During a platform's supervision stage a content-creating call needs a matching Post_Authorization (approval id, destination fingerprint, content hash, prepared-image checksum, planned time, window) and a standing permission alone is denied. Deletion, permission, exchange, discovery and non-catalogue calls are never allowed by the standing path. A diagnostic read under shutdown needs an Active LA-01, LA-04 or LA-08 record that lists it; a cleanup delete needs a Pending ledger object bound to an Active record that lists it. A record whose validity exceeds 240 minutes allows nothing.
    - Add example unit tests for each denial reason and each allow path, for the catalogue entries' call counts against the design table, and a catalogue validation test that no read or delete is also content-creating.
    - _Requirements: 1.2, 1.3, 1.5, 1.6, 1.7, 1.8, 2.2, 2.3, 2.4, 2.9, 2.11, 3.3, 3.13, 3.14, 3.15, 3.16, 7.4, 14.3, 14.9, 25.1, 25.2, 25.3, 25.4, 25.5, 25.9_

  - [ ] 1.3 [G3-A] Implement the platform mode, rollout stage and observation window policies
    - Add `PlatformModePolicy` (`Effective`, `AllowsJob`, `CanRaise`), `RolloutEvidence` and `RolloutStagePolicy` (`Evaluate`, `ModeCap`) with the entry conditions of Requirement 4 (the full seven-day window and at least three clean posts for S2 to S3 on Facebook and for S3 to S4 on Instagram, plus the partial-failure verification and Owner sign-off for S4Steady) and the unmet-conditions list, and `ObservationWindowPolicy.IsComplete` (days since the later of the stage start and the last defect, clean posts since that point, review recorded after the window; the minimums are the Domain constants and options can only raise them).
    - Add example unit tests for each stage's entry conditions, one-step-up, any-step-down, each mode cap, and a window of six days 23 hours versus seven days with two versus three clean posts.
    - _Requirements: 3.1, 3.2, 3.4, 3.9, 4.1, 4.2, 4.3, 4.4, 4.5, 4.6, 4.7, 4.8, 4.9, 4.10, 4.11, 4.13, 13.1, 14.8, 17.5, 17.6, 17.8_

  - [ ] 1.4 [G3-A] Implement the controlled test content, cleanup and visibility rules
    - Add `ControlledTestContentPolicy` (`IsControlledTest` by the label prefix, and `Check`: no URL, mention, hashtag, price or contact pattern; image hash on the approved list), `CleanupPolicy` (`IsDeleteAllowed`, `Next` state machine, `DeadlineFor`) and `VisibilityStatusPolicy.Derive` from observer results.
    - Add example unit tests for each rule and each cleanup transition, and for a deadline that is capped by the authorization validity end.
    - _Requirements: 7.1, 7.2, 12.2, 14.1, 14.4, 14.5, 14.6, 14.7, 14.9, 14.10_

  - [ ] 1.5 [G3-A] Implement the evidence record, redactor and formatter
    - Add `LiveEvidenceRecord` (allowlisted fields only), `LiveEvidenceRedactor.Build` (copies only allowlisted fields; removes bearer values, `access_token`, `input_token`, `fb_exchange_token`, `client_secret`, authorization codes, `EAA` and `IG` prefixed strings of 20 or more characters, Delivery_URL tokens, long opaque strings, numeric identifiers, usernames and URLs from free text) and `LiveEvidenceMarkdownFormatter.Format` (a dated run block). Reuse the G2 `PublishingRedactor` patterns where they apply.
    - Add example unit tests for each pattern and a snapshot test of one formatted block.
    - _Requirements: 5.1, 5.2, 5.3, 5.4, 5.6_

  - [ ] 1.6 [G3-A] Implement the credential expiry warning policy
    - Add `CredentialExpiryWarningPolicy.Evaluate(issuedAtUtc, expiresAtUtc, thresholdsDays, alreadyFired, now)`: a threshold is eligible only when the lifetime from issue to expiry is greater than the threshold; it is due when `now >= expiresAt - threshold`; a due, eligible, unfired threshold fires once; when several are due at the same evaluation only the smallest fires and the larger ones are marked superseded; a lifetime of one day or less gives one `ShortLived` notice and no threshold; nothing fires after expiry. The policy is pure and does not change the G2 `TokenExpiryPolicy` or the G2 certificate warnings (60, 30, 7).
    - Add example unit tests: a 60-day token (30, 7 and 1 day warnings in order), a 10-day token (no 30-day warning), a 3-day token (only the 1-day warning), a 1-hour token (one short-lived notice, no threshold), a monitor that was down so that 30 and 7 are both due (only 7 fires), a renewal that starts a new issue, and a re-evaluation that does not repeat a notice.
    - _Requirements: 18.3, 26.1, 26.2, 26.3, 26.4, 26.5, 26.6, 26.7, 26.8_

  - [ ]* 1.7 [G3-A] Write property test for the authorization gate
    - **Property 1: Live calls are allowed only through a matching authorization or a permitted standing call**
    - **Validates: Requirements 1.2, 1.3, 1.6, 1.8, 2.4, 7.4, 14.3, 14.9**

  - [ ]* 1.8 [G3-A] Write property test for authorization budgets
    - **Property 2: Authorization budgets are never exceeded**
    - **Validates: Requirements 1.5, 2.3**

  - [ ]* 1.9 [G3-A] Write property test for effective mode and the kill switch
    - **Property 3: Effective mode is the lowest of the controls, and the kill switch forces Off**
    - **Validates: Requirements 3.1, 3.2, 3.4, 3.5, 3.9, 4.9, 4.10**

  - [ ]* 1.10 [G3-A] Write property test for rollout moves
    - **Property 4: Rollout moves up one step with evidence and down at any time**
    - **Validates: Requirements 4.2, 4.4, 4.5, 4.6, 4.7, 4.8, 5.7, 13.1, 14.8**

  - [ ]* 1.11 [G3-A] Write property test for evidence redaction
    - **Property 5: Evidence records contain only allowlisted fields and no secrets**
    - **Validates: Requirements 5.1, 5.2, 5.3, 5.8**

  - [ ]* 1.12 [G3-A] Write property test for controlled test content
    - **Property 6: Controlled test content is accepted only when it is labelled, clean and on the approved image list**
    - **Validates: Requirements 7.1, 7.2**

  - [ ]* 1.13 [G3-A] Write property test for the observation window
    - **Property 7: The observation window completes only after its days, its clean posts and a review, and a defect resets it**
    - **Validates: Requirements 4.13, 17.5, 17.6, 17.8**

  - [ ]* 1.14 [G3-A] Write property test for the emergency shutdown
    - **Property 8: An Off platform or a disabled flag allows no content-creating call whatever authorization exists**
    - **Validates: Requirements 3.3, 3.8, 3.13, 3.14, 3.15, 3.16, 3.17, 1.8, 25.9**

  - [ ]* 1.15 [G3-A] Write property test for post-specific authorization
    - **Property 9: A supervised publication needs an authorization bound to that exact post, used once**
    - **Validates: Requirements 25.1, 25.2, 25.3, 25.4, 25.5**

  - [ ]* 1.16 [G3-A] Write property test for the authorization validity ceiling
    - **Property 10: No authorization validity exceeds 240 minutes**
    - **Validates: Requirements 2.2, 2.10, 2.11, 25.2**

  - [ ]* 1.17 [G3-A] Write property test for credential expiry warnings
    - **Property 11: Credential expiry warnings fire once per eligible threshold per issue and never early**
    - **Validates: Requirements 26.2, 26.3, 26.4, 26.5, 26.6, 26.7**

  - [ ]* 1.18 [G3-A] Write unit tests for the Domain edge cases
    - Cover validity at exactly 240 minutes and one minute over, a record at its validity end, mode combinations at each stage cap, the observation window at exactly seven days, a Post_Authorization at the first and last minute of its window, and the cleanup transitions for a failed delete.
    - _Requirements: 2.2, 4.9, 4.10, 14.7, 17.8, 25.4_

  - [ ] 1.19 [G3-A] Checkpoint - Ensure all tests pass
    - Ensure all tests pass, ask the user if questions arise.

- [ ] 2. G3-B: Application services, persistence, gate handler, API and web controls
  - [ ] 2.1 [G3-B] Add the G3 options, ports and in-memory fakes
    - Add `SocialPublishingLiveOptions` (`TestLabel`, `AuthorizationMaxMinutes`, `TestCleanupMinutes`, `MaxFacebookProbeUploads`, `ObservationWindowDays`, `SupervisedPostsRequired`, `MetaTokenWarningDays`) and the per-platform `MaximumMode` options with the defaults and ranges in the design, validated at startup with a message that names the option (an `AuthorizationMaxMinutes` above 240, a window below 7, a post count below 3 and an invalid warning list all fail startup).
    - Define `ILiveAuthorizationStore` (including the conditional `TryConsumeAsync`), `IPlatformModeStore`, `IRolloutStore`, `ITestPostLedgerStore`, `IPreconditionStore`, `ICredentialWarningStore`, `IPublishAuditReader` (reuse the G2 history read if it exists), `ILiveCallGuard`, `IFacebookCleanupGateway` and `IPublishReadBackGateway`, each with a `CancellationToken` on every I/O method and no `IQueryable`, and in-memory fakes in the test project (the fake authorization store applies the consume atomically). There is no evidence store and no attempt store: evidence and attempts are G2 audit entries.
    - Add unit tests for option defaults and ranges and for the fakes' budget and mode behavior.
    - _Requirements: 2.10, 3.1, 3.12, 24.2, 24.3, 24.5, 24.7, 26.9, 27.3_

  - [ ] 2.2 [G3-B] Create entities, EF configuration and the migration
    - Add the entities and configurations for `LiveAuthorizations` (with the 240-minute check constraint and the Post_Authorization columns), `LiveAuthorizationCalls`, `PlatformModeStates`, `RolloutDecisions`, `RolloutDefects`, `PreconditionConfirmations`, `TestPostLedger` and `CredentialWarningNotices` (unique on platform, issue key and threshold). Restrict-delete everywhere. Add the triggers in the design (immutable authorization columns except state, only remaining counts decrease, append-only decisions and notices). Add no evidence table and no attempt table. Add a nullable `TokenIssuedAtUtc` to the G2 connection row only if G2 does not already store the token issue time.
    - Generate the migration `AddSocialPublishingLive`. Do not apply it to the dev database.
    - _Requirements: 2.2, 2.5, 24.6, 26.4, 27.4_

  - [ ] 2.3 [G3-B] Implement the EF stores
    - Implement the stores. `TryConsumeAsync` is one conditional update (`Remaining > 0` and state Active) in the same transaction as the audit entry. The mode store updates one row per platform in a single committed write. `ICredentialWarningStore.TryRecordAsync` inserts and treats a unique-key violation as already fired. No `IQueryable` leaves a store.
    - _Requirements: 1.5, 3.5, 3.6, 24.6, 26.4_

  - [ ] 2.4 [G3-B] Implement the live call guard and the HTTP gate handler
    - `LiveCallGuard.AuthorizeAsync` reads active records, the runtime mode (uncached), the rollout decision and `TimeProvider`, calls the policy, consumes on an authorization path in the same unit of work as the G2 audit entry, and writes a denial audit entry with the template and reason only. Fail closed when a store is unavailable.
    - `AuthorizationGateHandler : DelegatingHandler` reads the `LiveCallDescriptor` from `HttpRequestMessage.Options`, denies a request with no descriptor, and returns a synthetic failure without sending when the guard denies. Add `AddLiveCallGuard(IHttpClientBuilder)` for use by every real Meta `HttpClient` registered by G2 task 7.1, and a test that enumerates the Meta clients in the composition root and fails if one lacks the handler.
    - Add unit tests with a fake inner handler: denied sends nothing, allowed sends once and consumes once, missing descriptor denied, an Active record with the mode Off sends nothing for a content-creating call, mode changed between two requests is honored, and a test that fails if a real host is contacted.
    - _Requirements: 1.1, 1.4, 1.5, 1.9, 1.10, 3.7, 3.13, 24.8_

  - [ ] 2.5 [G3-B] Implement the application services
    - Implement `LiveAuthorizationService` (validates against the catalogue, `AuthorizationLimits.EffectiveMaximum`, target and bound approval hash; `RecordPostAsync` fills the Post_Authorization bound values from the stored approval and prepared image and requires a window of at most 240 minutes that contains the planned time; Owner only), `PlatformModeService` (`SetModeAsync`, `KillSwitchAsync` for one platform or both, `GetEffectiveAsync`), `RolloutService` (decisions, defects, window review; a defect resets the window and the clean-post count), `PreconditionService`, `LiveEvidenceService` (build through the redactor, write through the G2 `PublishingAuditService`, return the formatted block, review), `TestPostCleanupService` (delete under `CleanupPolicy` only after the rehearsal is recorded or the deadline has arrived, read back, Deleted only when absent, manual deletion record), `ReconciliationRehearsalService` (against the existing test post: seed a test job in Outcome_Unknown with no remote id, run the G2 `ReconcilerService`, report the match and the smallest window, return Incomplete when the deadline arrives first, create no post) and `CredentialWarningService` (runs the warning policy for the Meta token, records notices). Every use case takes an `ActorContext` and returns a Forbidden Result for a non-Owner.
    - Add unit tests with fakes for each service, including a non-Owner actor, an expired authorization, a Post_Authorization with a changed bound value, a rehearsal that finds exactly one match, none and more than one, a cleanup that waits for the rehearsal, a cleanup that proceeds at the deadline, and warning notices that do not repeat after a restart.
    - _Requirements: 2.1, 2.2, 2.3, 2.4, 2.5, 2.6, 2.7, 2.8, 3.5, 3.6, 3.9, 4.2, 5.4, 5.7, 12.2, 14.4, 14.5, 14.6, 14.7, 14.10, 15.1, 15.2, 15.3, 15.4, 15.7, 15.8, 25.6, 26.4_

  - [ ] 2.6 [G3-B] Integrate modes, shutdown and supervision with the scheduler, publisher and approvals
    - `SchedulerService` and `PublisherService` consult `PlatformModePolicy.AllowsJob` before claiming a job and hold the job with `PlatformDisabled` when it is not allowed, leaving the other platform's job untouched. `PublisherService` re-reads the effective mode and the publishing flag immediately before each content-creating call (photo upload or publish, container creation, container publish), not only at claim time, and a gate denial holds the job with `PlatformDisabled` and never sets Failed. A call already sent is not cancelled and follows the G2 outcome rules. Apply `ControlledTestContentPolicy` in `ApprovalService.ApproveAsync` for captions that start with the Test_Label (no new field on `ApprovalContent`, no change to the Planner approval panel). Real adapters set the `LiveCallDescriptor`, including the content facts, on every request they build.
    - Add deterministic unit tests with the G2 fake platform: an Active matching record with the mode Off yields no content-creating call; publishing flag off yields none; the mode flips between claim and call yields none; the mode flips while a call is held open and that call's outcome follows G2; an Instagram container created and the mode then flipped yields Held, with no publish call; Off holds both platforms; ControlledTestOnly runs only a labelled job; Instagram Off with Facebook Enabled publishes Facebook only; resume after restore is one job at a time; a supervised job with only a standing permission is Held, with a matching Post_Authorization it publishes once, with any changed bound value or an expired window it is Held, and a consumed authorization cannot be reused; in S4Steady a job publishes under the G2 approval alone; a labelled caption with a link is rejected.
    - _Requirements: 3.3, 3.4, 3.8, 3.10, 3.13, 3.17, 7.1, 7.2, 13.3, 21.5, 25.1, 25.3, 25.4, 25.5, 25.7, 25.10, 27.1, 27.5_

  - [ ] 2.7 [G3-B] Implement the monitoring read model
    - `MonitoringReadService` builds the Monitoring_Panel from stored state only: Effective_Mode, Connection_State, Meta token warnings from the stored notices (30, 7 and 1 day and the short-lived notice), certificate warnings at 60, 30 and 7 days from the G2 state, last quota read, Held jobs by reason, Failed jobs, Outcome_Unknown jobs first with the oldest age, unresolved failures older than `UnresolvedFailureAttentionDays`, rollout stage, window end and clean-post count. It makes no Live_Call.
    - Add unit tests with fake stores for each warning threshold and for the no-Live_Call rule.
    - _Requirements: 16.5, 18.1, 18.2, 18.3, 18.4, 18.5, 18.7, 18.8, 26.1_

  - [ ] 2.8 [G3-B] Add the Owner-only API, contracts and composition
    - Add the routes in the design under `/api/v1/social-publishing/live` (status, authorizations including `authorizations/post`, revoke, preconditions, mode, kill switch, rollout decisions, defects, window review, evidence and review, test ledger cleanup and manual deletion, rehearsal run, monitoring) with Idempotency-Key on mutations, `OwnerOnly` policy, request validation and ProblemDetails mapping including `LiveAuthorizationRequired`. Add the contracts in `PenguinPlank.Contracts` and register the services in the composition root. The default composition registers no real Meta adapter and no Mode_Ceiling above Off.
    - Add endpoint tests: 401 anonymous, 403 Staff, validation problems (including a validity above 240 minutes), idempotent replay, no token in any response, and the default composition makes no Live_Call.
    - _Requirements: 1.9, 2.2, 2.7, 2.8, 3.11, 24.4, 25.6_

  - [ ] 2.9 [G3-B] Add the typed client and the Live verification page
    - Add the typed API client methods and a separate Owner-only Live verification page with: rollout stage with unmet conditions and the clean-post count, platform modes with Kill_Switch buttons for each platform and for both, the activity and post authorization forms (the post form fills the bound values from the approval and asks only for the window and the document reference), preconditions checklist, evidence list with the formatted run block and a Copy button, Test_Post_Ledger with Cleanup_Deadlines, supervision screen and monitoring panel. Add the banner shown after a Failed, Held or Outcome_Unknown job, a Kill_Switch activation or a credential warning until acknowledged, and the Kill_Switch in the Owner header so it appears on the Planner and connection pages. Do not change the Planner approval panel. Keep the manual export path visible in every state.
    - _Requirements: 3.11, 6.1, 12.4, 13.8, 17.3, 18.6, 19.2, 19.6, 25.6, 27.1, 27.2_

  - [ ]* 2.10 [G3-B] Write unit tests for the guard, handler and services edge cases
    - Cover an authorization expiring between two calls, a revoked record, two concurrent consumers against the fake store, a store failure failing closed, and the mode store failure treating the mode as Off.
    - _Requirements: 1.6, 3.7, 24.6_

  - [ ]* 2.11 [G3-B] Write SQL Server integration tests for persistence
    - Use isolated SQL Server and the real migration. Cover concurrent `TryConsumeAsync` callers (exactly the budget succeeds), the 240-minute check constraint, the triggers (immutable columns, remaining counts only decrease, append-only decisions and notices), the unique warning notice key, the single-row mode update, and restrict-delete relationships with no cascade.
    - _Requirements: 1.5, 2.2, 24.6, 26.4_

  - [ ]* 2.12 [G3-B] Write component tests for the web controls
    - bUnit tests: the Kill_Switch button posts the right request, the authorization form blocks submission without a document reference, the post authorization form fills the bound values, the banner shows and clears on acknowledgement, the Kill_Switch appears in the Owner header, the Planner approval panel renders exactly as before, and the manual export path stays visible when a platform is Off.
    - _Requirements: 3.11, 18.6, 19.2, 25.6, 27.1_

  - [ ] 2.13 [G3-B] Checkpoint - Ensure all tests pass
    - Ensure all tests pass, ask the user if questions arise.

- [ ] 3. G3-C: Operating guide, evidence document and runbooks (no Meta call)
  - [ ] 3.1 [G3-C] Write the G3 operating guide
    - Create `docs/social-publishing-g3.md`: purpose and scope, the stages and their entry conditions (seven days and three clean posts per platform), the Live Activity Catalogue as an Owner-readable table (calls, counts, data touched, evidence, abort and cleanup), the emergency shutdown rules (what is blocked, which reads and deletes remain possible and under what authorization), the authorization entry template and the 240-minute limit, the post-specific authorization for supervised posts, the test image and caption rules, the visibility test method, the cleanup procedure per platform with the order verify, reconcile, then delete, the supervised post procedure, the defect definition, the exit criteria and the G4 boundary. State that approving this document does not authorize any live call, and that routine scheduling in S4Steady uses the G2 approval alone.
    - _Requirements: 1.1, 2.1, 2.2, 2.9, 3.13, 3.14, 3.15, 7.1, 7.3, 12.1, 14.1, 14.10, 17.3, 17.7, 22.1, 22.5, 25.10, 27.5_

  - [ ] 3.2 [G3-C] Create the evidence document
    - Create `docs/social-publishing-g3-evidence.md` with: an authorization entry template with a stable anchor per entry, the run block template, the Owner decisions D1 to D8 recorded as decided on 2026-12-13, the open items O1 to O3 with their default, the condition traceability table (F1 to F6, I1 to I10, Q1 to Q14, each marked pending), the Test_Post_Ledger summary, the open items list and the G4 support list. It contains no identifier, token or username.
    - _Requirements: 2.1, 5.4, 6.8, 22.2, 22.4, 22.6_

  - [ ] 3.3 [G3-C] Write the runbooks
    - Create `docs/social-publishing-runbooks.md` with the ten runbooks in the design outline: reconnect, token expiry (30, 7 and 1 day warnings and the short-lived notice; certificate 60, 30, 7), Outcome_Unknown per platform, key recovery (marked not ready until the G2 rehearsal result is recorded), incident response (token leak, accidental public post, account restriction notice, duplicate post), disabling publishing instantly (Kill_Switch, configuration flag, disconnect; a call already sent is not cancelled and is reconciled), Page Publishing Authorization or two-factor failure, manual deletion of a test or erroneous post, switching the Page ID between a test Page and the real Page, and the audit evidence review and retention check.
    - _Requirements: 19.3, 20.1, 20.2, 20.3, 20.6, 20.7, 26.1_

  - [ ] 3.4 [G3-C] Record the Meta documentation re-read
    - Read the current public Meta pages for: Facebook Page post and photo deletion and permissions, accepted Facebook image formats and limits, Instagram media deletion (whether an official delete operation exists and its permissions; the plan stays manual unless one is documented and verified), Instagram container status values and expiry, `content_publishing_limit` and the Live-mode and review requirements. Record in `docs/social-publishing-g3.md` each answer with the page URL, the read date and a status of Confirmed, Unresolved or Conflict, and update the catalogue entries LA-05 to LA-07 where a delete endpoint is or is not documented. This reads public documentation only and calls no Meta API.
    - _Requirements: 11.5, 12.7, 14.2, 14.3, 14.4_

  - [ ] 3.5 [G3-C] Add cross-references
    - Add a short section to `docs/social-publishing.md` (created by G2 task 6.14) and to `docs/social-content-planner.md` that links the G3 guide, the evidence document and the runbooks, and states that publishing stays off until the Rollout_Stage is raised by the Owner and that everyday planner steps are unchanged. Do not edit `Steering/Penguin-Plank-Kiro-Spec.md` or `docs/meta-publishing-eligibility.md`.
    - _Requirements: 19.6, 22.3, 27.1_

  - [ ] 3.6 [G3-C] Checkpoint - Ensure all tests pass
    - Ensure all tests pass, ask the user if questions arise.

- [ ] 4. G3-D: Owner-gated verification and controlled test posts (stop and ask before each task; never auto-executed)
  - [ ] 4.1 [G3-D] OWNER-GATED (no Meta call): Sign the preconditions checklist and copy the Owner decisions
    - Authorization needed: the Owner confirms each item P1 to P17 of the preconditions checklist, with the date. The Owner copies decisions D1 to D8 (recorded 2026-12-13) into the evidence document and acknowledges the open items O1 to O3. P17 is the precondition of the first live task (task 4.3): at this point, and not before, the Owner creates and configures the separate Facebook test Page and records whether a separate Instagram professional test account exists (open item O1). The Owner also backs up the database and instructs the migration `AddSocialPublishingLive` to be applied.
    - Calls allowed: none. Data touched: configuration (host ceilings stay Off) and the checklist records. Evidence: the checklist confirmations and decisions in `docs/social-publishing-g3-evidence.md`. Abort: leave the stage at S0Off.
    - Stop if any G2 task 7 outcome is recorded as blocked, and name the G3 activities that depend on it.
    - _Requirements: 6.1, 6.2, 6.3, 6.4, 6.5, 6.6, 6.7, 6.8, 6.9, 6.10, 6.11, 6.12, 7.3, 20.7_

  - [ ] 4.2 [G3-D] OWNER-GATED (no Meta call): Instant-disable and manual-fallback drill
    - Authorization needed: the Owner starts the drill on the host.
    - Calls allowed: none to Meta. With a held test job and every mode Off, the Owner activates the Kill_Switch for each platform and for both, confirms the job is Held with `PlatformDisabled`, confirms that an Active test authorization that lists a content-creating call still does not send a request to a fake endpoint through the gate handler, confirms the Planner's copy caption, photo download and Business Suite link work, and records the result and the elapsed time. Then move the stage to S1Verification only if the Owner records the Rollout_Decision.
    - Abort: set the stage to S0Off.
    - _Requirements: 3.11, 3.13, 4.3, 19.1, 19.2, 19.3, 19.4, 19.5_

  - [ ] 4.3 [G3-D] OWNER-GATED LIVE (read-only): LA-01 Read-only baseline
    - Precondition: checklist item P17 is confirmed (the separate Facebook test Page exists and is configured).
    - Authorization needed: the Owner records an Authorization_Record for LA-01 with the document reference and a validity of at most 60 minutes. Run it once for the real Page and once for the test Page, each under its own authorization and each recorded in the audit log (switching the Page ID follows the Runbook).
    - Calls allowed (maximum counts per run): `GET debug_token` x1; `GET me/permissions` x1; `GET me/accounts?fields=id,name,tasks` x2; `GET {business}/owned_pages` x1 and `client_pages` x1; `GET {page}?fields=id,instagram_business_account` x2; `GET {page}?fields=access_token` x1; `GET {page}` tasks read x1; `GET {ig}?fields=id` x1; `GET {ig}/content_publishing_limit` x1; `GET {page}/posts?limit=5&fields=id,created_time` x1; `GET {ig}/media?limit=5&fields=id,timestamp` x1. No permission request, no post, no container.
    - Data touched: nothing is created. Tokens stay in the vault. Evidence: token types and scopes, whether a Page token was obtained and by which strategy, the Page tasks, whether the cause of the empty `me/accounts` result is confirmed or stays unconfirmed, the Instagram link, `quota_total`, `quota_duration` and `quota_usage` compared with the G1 block, and the baseline post and media counts. Record a dated run block in `docs/meta-publishing-eligibility.md` and the Facebook route decision in `docs/social-publishing.md`. If the Page tasks lack a required task, record NeedsAttention and stop all Facebook activities.
    - Abort and cleanup: revoke the authorization. No cleanup.
    - _Requirements: 1.2, 3.14, 5.1, 6.12, 8.1, 8.2, 8.3, 8.4, 8.5, 16.1, 16.3, 16.4_

  - [ ] 4.4 [G3-D] OWNER-GATED LIVE (creates an unpublished container): LA-03 Instagram container test
    - Authorization needed: the Owner records an Authorization_Record for LA-03 naming the test target (the separate Instagram test account where it exists, otherwise the real account with the reason recorded under open item O1), the approved test image hash and caption hash, and a validity of at most 90 minutes; the Owner confirms the delivery route is exposed (G2 task 7.7) and that Instagram Runtime_Mode is ControlledTestOnly (a container is content-creating, so an Off mode blocks this task).
    - Calls allowed (maximum counts): `GET {ig}/content_publishing_limit` x2; `POST {ig}/media` x2 (the Facebook User token first; the Page token only if the first call fails with a token or permission error and the record lists it); `GET {container}?fields=status_code` x30. `media_publish` is not allowed.
    - Data touched: one container per attempt, not published, from the test image through a time-limited delivery URL; one count toward the 400-container daily limit. Evidence: which token type Meta accepted, the status values seen, the polling interval, creation-to-ready time, error code and subcode of any failure, whether `quota_usage` changed, whether a permission error named `ads_management` or `ads_read`, and whether Meta fetched the delivery URL. Record the container creation time for task 4.6. Publishing-token compatibility stays partial until task 4.11.
    - Abort and cleanup: revoke the delivery link and the authorization; the container expires on its own. If the error names a missing ads permission, stop and wait for task 4.5.
    - _Requirements: 3.17, 9.1, 9.3, 9.4, 9.6, 10.1, 10.3, 10.4, 10.5, 16.2_

  - [ ] 4.5 [G3-D] OWNER-GATED LIVE (conditional): LA-02 Request ads permission
    - Run only when task 4.4 recorded that `ads_read` or `ads_management` is needed. Otherwise record "not needed" with the evidence reference and skip.
    - Authorization needed: the Owner names the single permission to request and records an Authorization_Record for LA-02 (validity at most 30 minutes).
    - Calls allowed: the Meta login dialog x1; `code` exchange x1; long-lived exchange x1; `GET me/permissions` x1, through the G2 Connect_Flow. Data touched: the connection's granted scopes only. Evidence: scopes before and after. Abort and cleanup: if the grant fails, disconnect and reconnect with the previous scopes; revoke the authorization.
    - After the grant, repeat task 4.4 with a new authorization to confirm the container call succeeds.
    - _Requirements: 3.16, 9.3, 9.5, 23.3_

  - [ ] 4.6 [G3-D] OWNER-GATED LIVE (read-only, at least 24 hours after task 4.4): LA-04 Container expiry read
    - Authorization needed: the Owner records an Authorization_Record for LA-04 (validity at most 30 minutes), after more than 24 hours have passed since the container creation time recorded in task 4.4.
    - Calls allowed: `GET {container}?fields=status_code` x3. Publishing the container is not allowed.
    - Data touched: none. Evidence: the status Meta returns for the expired container. Abort and cleanup: none.
    - _Requirements: 3.14, 10.2, 10.5_

  - [ ] 4.7 [G3-D] OWNER-GATED LIVE (creates one post, no deletion yet): LA-05 Facebook controlled test post, create and verify
    - Authorization needed: the Owner approves one Controlled_Test approval through the normal G2 flow (labelled caption, test image, planned time at least the minimum lead ahead; no extra field in the approval panel), records the Test_Target (the separate test Page, with `FacebookPageId` pointed at it and the change recorded), sets the Facebook Runtime_Mode to ControlledTestOnly with an authorization reference, and records an Authorization_Record for LA-05 bound to the approval id and snapshot content hash, with a validity of at most 120 minutes that covers publication, verification, task 4.8 and cleanup, and the Cleanup_Deadline (publication time plus `TestCleanupMinutes`, 60 by default). The documentation re-read (task 3.4) must show the delete endpoint and permission; otherwise record manual deletion as the cleanup path. The Facebook mode must not be Off.
    - Calls allowed in this task (maximum counts): `POST {page}/photos` x1 (the production publish path); `GET {post}?fields=id,created_time,message` x2; `GET {page}/posts?limit=5` x1. No delete call yet.
    - Data touched: one post on the designated target, added to the Test_Post_Ledger as Pending with its Cleanup_Deadline. Evidence: the post exists, the caption hash matches the snapshot, the visibility checks of the visibility test method (no login, and a non-role account where available), and the delay from planned time to publish.
    - Abort and cleanup: the post stays in place for task 4.8, then task 4.9 deletes it by the Cleanup_Deadline. If publishing ends as Outcome_Unknown, run the Reconciler reads under this authorization and record the result, then continue with task 4.9. If the Kill_Switch is pressed, no further content-creating call is made.
    - _Requirements: 7.1, 7.4, 7.5, 7.7, 12.1, 13.1, 13.2, 13.3, 13.4, 13.6, 13.7, 14.1, 14.5_

  - [ ] 4.8 [G3-D] OWNER-GATED LIVE (read-only): LA-08 Facebook reconciliation rehearsal on the existing test post
    - Authorization needed: the Owner records an Authorization_Record for LA-08 (validity at most 60 minutes) while the Facebook test post of task 4.7 still exists and before its Cleanup_Deadline. No new post is created for this task.
    - Calls allowed (maximum counts): `GET {page}/posts?limit=25` x3. No post, no second publish and no induced timeout.
    - Data touched: none created; a test job seeded as Outcome_Unknown with its remote id withheld. Evidence: match count, the smallest time window and fingerprint form giving exactly one match, the delay until the post appeared in the read, and the method status Confirmed, Unresolved or Incomplete (if the deadline arrives first). Abort and cleanup: delete the seeded test job. If the original post is gone, a new post needs a new LA-05 authorization that records why.
    - _Requirements: 14.10, 15.1, 15.2, 15.3, 15.4, 15.5, 15.6, 15.7, 15.8_

  - [ ] 4.9 [G3-D] OWNER-GATED LIVE (deletes the test post): LA-05 Facebook controlled test post, cleanup
    - Authorization needed: the LA-05 authorization of task 4.7, still Active and inside its validity; otherwise the Owner deletes the post manually following the Runbook and records ManualDeletionRecorded.
    - Run only after task 4.8 is recorded, or when the Cleanup_Deadline has arrived (in which case task 4.8 is recorded Incomplete).
    - Calls allowed (maximum counts): `DELETE {post}` x1 for the ledger object bound to the record; one read-back that must show the object absent. The delete is allowed even if the Facebook mode is Off, because it creates nothing.
    - Data touched: the one test post. Evidence: the delete result, the read-back after delete and the Cleanup_State. Abort and cleanup: if the delete fails, set Cleanup_State to Failed, follow the manual deletion Runbook and stop. Restore the Facebook Page ID to the real Page if it was changed, and revoke any unused authorization.
    - _Requirements: 3.15, 14.3, 14.5, 14.6, 14.7, 14.9, 14.10_

  - [ ] 4.10 [G3-D] OWNER-GATED LIVE (creates and deletes up to four posts): LA-06 Facebook format and size probes
    - Authorization needed: the Owner records an Authorization_Record for LA-06 naming the test Page as the target (a real-Page target needs a recorded reason), the SHA-256 of each probe image (a standard JPEG within the Instagram limits, a PNG, a JPEG over 8 MB, and one image that `FacebookImagePolicy` rejects), and a validity of at most 120 minutes. Task 4.9 must be recorded first.
    - Calls allowed (maximum counts): `POST {page}/photos` x4; `GET {post}` x4; `DELETE {post}` x4; `GET` read-back x4. No multi-photo upload and no upload by `url` unless the Owner adds one upload by `url` to the authorization.
    - Data touched: up to four test posts. Evidence: accepted or rejected for each image with the Meta error code and subcode, and the proposed values for `SocialPublishing:FacebookLimits` (a proposal only; the Owner decides, open item O3). Abort and cleanup: delete each probe before the next; stop on the first failed delete.
    - _Requirements: 11.1, 11.2, 11.3, 11.4, 11.5, 11.6, 14.5, 14.6, 14.7_

  - [ ] 4.11 [G3-D] OWNER-GATED LIVE (creates one post, no deletion): LA-07 Instagram controlled test post, create and verify
    - Authorization needed: the Owner approves one Controlled_Test approval through the normal G2 flow for the designated Instagram target (the separate test account where it exists, otherwise the real account with the reason and accepted exposure recorded under open item O1), sets the Instagram Runtime_Mode to ControlledTestOnly with an authorization reference, and records an Authorization_Record for LA-07 bound to the approval id and content hash, with a validity of at most 120 minutes that covers publication, verification, task 4.12 and the manual deletion, and the Cleanup_Deadline. Task 4.4 must have recorded the token type that Meta accepted for container creation. The Instagram mode must not be Off.
    - Calls allowed (maximum counts): `GET {ig}/content_publishing_limit` x2; `POST {ig}/media` x1; `GET {container}?fields=status_code` x30; `POST {ig}/media_publish` x1; `GET {media}?fields=id,timestamp,caption,media_type` x2; `GET {ig}/media?limit=5` x1. No delete call: Instagram cleanup is manual (Owner decision D8).
    - Data touched: one media object on the designated target, added to the Test_Post_Ledger as Pending with its Cleanup_Deadline. Evidence: the token type that published (this is the Confirmed publishing-token compatibility), the `quota_usage` change, the caption hash match, the visibility checks, and the delay from planned time to publish.
    - Abort and cleanup: if Meta accepts neither token type, record the Facebook Login route as not working for publishing, stop the Instagram activities and record the Instagram Login route as the candidate for a G2 design change. Otherwise continue with tasks 4.12 and 4.13.
    - _Requirements: 7.1, 7.4, 7.7, 9.1, 9.2, 9.7, 12.1, 13.1, 13.2, 13.3, 13.4, 13.5, 13.6, 13.7, 14.1, 14.4, 14.5, 16.2_

  - [ ] 4.12 [G3-D] OWNER-GATED LIVE (read-only): LA-08 Instagram reconciliation rehearsal on the existing test post
    - Authorization needed: the Owner records an Authorization_Record for LA-08 (validity at most 60 minutes) while the Instagram test post of task 4.11 still exists and before its Cleanup_Deadline. No new post is created for this task.
    - Calls allowed (maximum counts): `GET {ig}/media?limit=25` x3; `GET {container}?fields=status_code` x1. No post, no second publish and no induced timeout.
    - Data touched: none created; a test job seeded as Outcome_Unknown with its remote id withheld. Evidence: match count, the smallest time window and fingerprint form giving exactly one match, the delay until the post appeared in the read, and the method status Confirmed, Unresolved or Incomplete. Abort and cleanup: delete the seeded test job.
    - _Requirements: 14.10, 15.1, 15.2, 15.3, 15.4, 15.5, 15.6, 15.7, 15.8_

  - [ ] 4.13 [G3-D] OWNER-GATED (no Meta call): LA-07 Instagram controlled test post, manual cleanup
    - Authorization needed: the Owner starts the cleanup after task 4.12 is recorded, or when the Cleanup_Deadline has arrived.
    - Calls allowed: none. The Owner deletes the post in the Instagram app and records the deletion time (Cleanup_State ManualDeletionRecorded). No delete call is made unless the documentation re-read has recorded an official Instagram delete operation, a verification of it is recorded and the Owner has approved a catalogue amendment.
    - Data touched: the one test media object. Evidence: the deletion time and the ledger state. Abort and cleanup: if the post cannot be deleted, set Cleanup_State to Failed, follow the manual deletion Runbook and stop. Restore the Instagram configuration if it was changed.
    - _Requirements: 14.4, 14.7, 14.10_

  - [ ] 4.14 [G3-D] OWNER-GATED (no Meta call): Visibility result and Live-mode decision
    - Authorization needed: the Owner records the visibility observations from tasks 4.7 and 4.11, derives the Visibility_Status, and takes the Live-mode decision (stay in Development mode with a limited audience, or approve Live mode with a separate written approval) after reading the re-read record of task 3.4. The Meta_App stays in Development mode until the visibility testing is complete (Owner decision D3, open item O2).
    - Calls allowed: none. If Live mode is approved, the Owner performs the switch manually in the Meta dashboard; the application makes no call that changes the app mode and `LiveModeApproved` is set only after the Owner records approval. Evidence: the status, the decision and the date.
    - _Requirements: 12.2, 12.3, 12.4, 12.5, 12.7, 12.8, 23.4_

  - [ ] 4.15 [G3-D] OWNER-GATED LIVE (conditional): LA-09 Post-Live-mode visibility confirmation
    - Run only when the Owner switched the Meta_App to Live mode in task 4.14. Otherwise record "not applicable".
    - Authorization needed: as for LA-05 (Facebook) or LA-07 (Instagram), for one platform at a time, with a new approval and a new Authorization_Record. The order is create and verify, reconciliation read where useful, then cleanup, as in tasks 4.7 to 4.9 or 4.11 to 4.13.
    - Calls allowed, data touched, evidence and cleanup: as the corresponding activity. Record whether a non-role observer saw the post.
    - _Requirements: 12.1, 12.6, 14.5, 14.10_

  - [ ] 4.16 [G3-D] Checkpoint - Verify evidence and cleanup
    - Confirm that every Evidence_Record from tasks 4.3 to 4.15 is reviewed, the Test_Post_Ledger has no entry Pending or Failed, the traceability table in `docs/social-publishing-g3-evidence.md` is updated for F1 to F6, I1 to I10 and Q1 to Q14, and that no secret appears in any document. Ensure all tests pass, ask the user if questions arise.
    - _Requirements: 5.7, 14.8, 22.4_

- [ ] 5. G3-E: Owner-gated staged rollout (stop and ask before each task; never auto-executed)
  - [ ] 5.1 [G3-E] OWNER-GATED LIVE: Enable Facebook and publish supervised real posts (S2FacebookSupervised)
    - Authorization needed: the Owner records a Rollout_Decision to S2FacebookSupervised citing the reviewed evidence for the entry conditions (Facebook controlled test passed, rehearsal and cleanup recorded, visibility recorded, Page token route resolved), sets `SocialPublishing:Facebook:MaximumMode` to Enabled in host configuration (Instagram stays at ControlledTestOnly or Off), sets the Facebook Runtime_Mode to Enabled with an authorization reference, and for each Supervised_Post approves the post through the normal G2 flow, chooses the planned time and records a Post_Authorization for that post (bound to the approval id, destination, content hash, prepared-image checksum, planned time and a window of at most 240 minutes).
    - Calls allowed: for each post, `POST {page}/photos` x1 under its Post_Authorization, the Facebook standing reads (recent-posts read, Page token read, token validity reads) and `GET {post}` read-back x2. No delete and no discovery call. A standing permission alone does not publish a supervised post.
    - Data touched: the real Page. Evidence per post: planned versus actual time, exactly one remote object, caption and image match the snapshot, any defect. Repeat for each further Supervised_Post, each with its own Post_Authorization, until at least three Clean_Supervised_Posts exist.
    - Abort and cleanup: the Owner stays at the screen with the Kill_Switch; on any defect activate the Kill_Switch, record the defect (which resets the Observation_Window and the clean-post count) and follow the incident Runbook. Delete a post only under a separate authorization.
    - _Requirements: 4.4, 12.6, 17.1, 17.3, 17.4, 17.5, 17.6, 17.7, 25.1, 25.2, 25.5, 25.6_

  - [ ] 5.2 [G3-E] OWNER-GATED (no new Meta call): Facebook observation window review
    - Authorization needed: the Owner reviews the Monitoring_Panel and the Audit_Log for the full window (at least seven days since the stage start or the last defect, with at least three Clean_Supervised_Posts since then) and records the review and the defect count.
    - Calls allowed: none beyond the standing calls of normal publishing. Evidence: the review record. Abort: any open defect resets the window and the plan returns to task 5.1.
    - _Requirements: 4.5, 17.5, 17.6, 17.8, 18.1_

  - [ ] 5.3 [G3-E] OWNER-GATED LIVE: Enable Instagram and publish supervised real posts (S3InstagramSupervised)
    - Authorization needed: the Owner records a Rollout_Decision to S3InstagramSupervised citing the Instagram controlled test, the recorded publishing-token compatibility, the elapsed full Facebook window and at least three Clean_Supervised_Posts on Facebook, sets `SocialPublishing:Instagram:MaximumMode` to Enabled, sets the Instagram Runtime_Mode to Enabled with an authorization reference, and for each Supervised_Post approves the post and records a Post_Authorization for it.
    - Calls allowed: for each post, `POST {ig}/media` x1 and `POST {ig}/media_publish` x1 under its Post_Authorization, the Instagram standing reads (quota read, status read, recent media read, token validity reads) and `GET {media}` read-back x2. Facebook posts in this stage follow the G2 approval alone, because Facebook has left its supervised stage. Evidence per post: as task 5.1, plus container creation-to-ready time and the `quota_usage` change. Repeat until at least three Clean_Supervised_Posts exist on Instagram.
    - Abort and cleanup: as task 5.1; manual deletion of an Instagram post follows the Runbook.
    - _Requirements: 4.5, 17.2, 17.3, 17.4, 17.5, 17.6, 17.7, 16.2, 25.1, 25.2, 25.5, 25.6_

  - [ ] 5.4 [G3-E] OWNER-GATED LIVE: Two-destination partial-failure and no-repeat validation
    - Authorization needed: the Owner approves one approval with both Destinations and the planned times, records a Post_Authorization for the Instagram Destination, and agrees the procedure in advance.
    - Procedure: let Facebook publish at its planned time; before the Instagram planned time activate the Instagram Kill_Switch; confirm Facebook shows Published and Instagram shows Held with `PlatformDisabled`, that no second Facebook call and no Instagram content-creating call was made, and that no combined success is shown; restore the Instagram Runtime_Mode with an authorization reference, record a new Post_Authorization (choosing a new planned time and new approval if the original time passed) and resume the Instagram job individually; confirm Instagram publishes once and no Facebook call is made; read both remote objects back and confirm exactly one Facebook post and one Instagram media object exist.
    - Calls allowed: the standing calls of both platforms, the Instagram content-creating calls under the Post_Authorization, and read-back x2 per platform. No induced Meta failure and no forged timeout. Evidence: per-platform states at each step, the call counts from the audit entries, and the read-back results.
    - Abort and cleanup: Kill_Switch for both platforms on any unexpected behavior; record a defect.
    - _Requirements: 3.8, 3.10, 4.6, 15.4, 15.5, 21.1, 21.2, 21.3, 21.4, 21.5, 21.6, 25.5_

  - [ ] 5.5 [G3-E] OWNER-GATED (no new Meta call): Instagram observation window review
    - Authorization needed: the Owner reviews the Monitoring_Panel and the Audit_Log for the full Instagram window (at least seven days since the stage start or the last defect, with at least three Clean_Supervised_Posts on Instagram since then, and the validation of task 5.4 inside it) and records the review and the defect count.
    - Calls allowed: none beyond the standing calls of normal publishing. Evidence: the review record. Abort: any open defect resets the window and the plan returns to task 5.3.
    - _Requirements: 4.6, 17.5, 17.6, 17.8, 18.1_

  - [ ] 5.6 [G3-E] OWNER-GATED (no new Meta call): Steady-state decision (S4Steady)
    - Authorization needed: the Owner confirms the elapsed Instagram window, at least three Clean_Supervised_Posts per platform and the partial-failure validation of task 5.4, and records a Rollout_Decision to S4Steady with the Owner's written sign-off that scheduling for normal use may start. The Owner records the outcome and Runbook result of any real Outcome_Unknown or permanent failure seen during the stages. From S4Steady, ordinary scheduled posts use the G2 approval alone.
    - Calls allowed: none beyond normal standing calls. Evidence: the review record and the decision. Abort: stay at S3InstagramSupervised and return to task 5.3 for more posts.
    - _Requirements: 4.6, 17.5, 17.8, 21.7, 21.8, 25.10, 27.5_

- [ ] 6. G3-F: Owner-gated closeout (stop and ask before each task; never auto-executed)
  - [ ] 6.1 [G3-F] OWNER-GATED (no Meta call): Audit evidence review and retention check
    - Authorization needed: the Owner starts the review.
    - Review every Owner_Authorization, Post_Authorization, Rollout_Decision, Controlled_Test, Evidence_Record, defect and cleanup record against the audit log, and confirm that no record contains a token, identifier, username or URL. Verify, with the real database, that audit entries are retained, that no purge removes an audit entry or evidence record, and that the prepared-image purge keeps the Publishing_Evidence unchanged. Record the review date and result.
    - _Requirements: 20.4, 20.5_

  - [ ] 6.2 [G3-F] OWNER-GATED (no Meta call): Verify the exit criteria and record the open items
    - Authorization needed: the Owner starts the verification.
    - Check each Exit_Criteria item of Requirement 22.1 against the recorded evidence, complete the traceability table (resolved, not applicable or carried forward, with the evidence reference), list the open items with owners, and list which G4 items the evidence supports (manual export fallback, approval invalidation, token expiry, unsupported formats) without marking any G4 item complete.
    - _Requirements: 22.1, 22.2, 22.4, 22.5, 22.6_

  - [ ] 6.3 [G3-F] OWNER-GATED (no Meta call): Record the G3 completion decision
    - Authorization needed: the Owner decides whether G3 is complete on the evidence of task 6.2 and records the decision and date in `docs/social-publishing-g3-evidence.md`.
    - This task does not edit `Steering/Penguin-Plank-Kiro-Spec.md`. If the Owner decides to check G3 there, that is a separate pull request.
    - _Requirements: 22.3_

  - [ ] 6.4 [G3-F] Final checkpoint - Ensure all tests pass
    - Ensure all tests pass, ask the user if questions arise.

## Notes

- Tasks marked with `*` are optional and can be skipped for a faster MVP, but the Owner's G3 acceptance expects the eleven property tests to run before any gated task starts.
- Groups 4 to 6 are Owner-gated and never auto-executed. Each live task names the authorization it needs, the exact calls and counts, the data it touches, the evidence to record and the abort and cleanup path. A call outside the Authorization_Record is denied by the gate, and an Off platform allows no content-creating call whatever record exists.
- The gated order for the controlled tests is: create and verify, reconcile against the existing post, then clean up (tasks 4.7, 4.8, 4.9 for Facebook and 4.11, 4.12, 4.13 for Instagram). No test post is recreated solely for reconciliation.
- Rollout needs seven days and at least three clean supervised posts on a platform before that platform's supervised stage is left: S2 to S3 uses the Facebook window and posts (tasks 5.1, 5.2); S3 to S4 uses the Instagram window and posts, the partial-failure validation and the Owner sign-off (tasks 5.3 to 5.6).
- Live mode stays disabled until the Owner approves it in task 4.14, and no task changes the Meta app mode.
- Tasks 4.5, 4.15 and any Instagram delete call are conditional and are recorded as not needed when their condition is not met.
- Task 4.6 must run at least 24 hours after task 4.4; other tasks in group 4 can proceed in the meantime only in the listed order.
- Each task references the requirements it satisfies. The traceability table at the end of requirements.md maps G1 conditions to criteria.
- Property tests validate the eleven correctness properties in design.md. Unit tests cover examples and edge cases. SQL behavior is tested only against real SQL Server.
- This plan depends on the G2 spec, on the G2-A3 `HoldReason` enum being merged and on the recorded outcomes of G2 tasks 7.1 to 7.7.

## Task Dependency Graph

```json
{
  "waves": [
    { "id": 0, "tasks": ["1.1"] },
    { "id": 1, "tasks": ["1.2", "1.3", "1.4", "1.5", "1.6"] },
    { "id": 2, "tasks": ["1.7", "1.8", "1.9", "1.10", "1.11", "1.12", "1.13", "1.14", "1.15", "1.16", "1.17", "1.18"] },
    { "id": 3, "tasks": ["1.19"] },
    { "id": 4, "tasks": ["2.1"] },
    { "id": 5, "tasks": ["2.2", "2.4", "2.5"] },
    { "id": 6, "tasks": ["2.3", "2.6", "2.7"] },
    { "id": 7, "tasks": ["2.8"] },
    { "id": 8, "tasks": ["2.9"] },
    { "id": 9, "tasks": ["2.10", "2.11", "2.12"] },
    { "id": 10, "tasks": ["2.13"] },
    { "id": 11, "tasks": ["3.1", "3.2", "3.3", "3.5"] },
    { "id": 12, "tasks": ["3.4"] },
    { "id": 13, "tasks": ["3.6"] },
    { "id": 14, "tasks": ["4.1"] },
    { "id": 15, "tasks": ["4.2"] },
    { "id": 16, "tasks": ["4.3"] },
    { "id": 17, "tasks": ["4.4"] },
    { "id": 18, "tasks": ["4.5"] },
    { "id": 19, "tasks": ["4.6"] },
    { "id": 20, "tasks": ["4.7"] },
    { "id": 21, "tasks": ["4.8"] },
    { "id": 22, "tasks": ["4.9"] },
    { "id": 23, "tasks": ["4.10"] },
    { "id": 24, "tasks": ["4.11"] },
    { "id": 25, "tasks": ["4.12"] },
    { "id": 26, "tasks": ["4.13"] },
    { "id": 27, "tasks": ["4.14"] },
    { "id": 28, "tasks": ["4.15"] },
    { "id": 29, "tasks": ["4.16"] },
    { "id": 30, "tasks": ["5.1"] },
    { "id": 31, "tasks": ["5.2"] },
    { "id": 32, "tasks": ["5.3"] },
    { "id": 33, "tasks": ["5.4"] },
    { "id": 34, "tasks": ["5.5"] },
    { "id": 35, "tasks": ["5.6"] },
    { "id": 36, "tasks": ["6.1"] },
    { "id": 37, "tasks": ["6.2"] },
    { "id": 38, "tasks": ["6.3"] },
    { "id": 39, "tasks": ["6.4"] }
  ]
}
```
