# Requirements Document

## Dependency on G1 and G2

This document builds on `docs/meta-publishing-eligibility.md` (G1, Owner decision of 2026-12-13: Go with conditions for both platforms) and on `.kiro/specs/social-publishing-g2` (G2). G2 builds every publishing capability against fakes and isolates the real-Meta work in its Owner-gated group 7 (tasks 7.1 to 7.7). G3 starts only after G2 increments A to F are merged and verified on fakes and the outcomes of G2 tasks 7.1 to 7.7 are recorded (see Requirement 6). Condition identifiers F1 to F6, I1 to I10 and Q1 to Q14 are the identifiers in the G1 section "Conditions carried into G2/G3". The G1 results block of 2026-12-13 remains the only evidence gathered against the real accounts so far.

The publishing-specific `HoldReason` enum is established in G2 increment A3 (G2 task 1.20), with the existing values `MissedPost`, `StaleContent` and `ImageChecksumMismatch` and the remaining values per the G2 design. G3 defines no `HoldReason` of its own. G3 task 1.1 appends the single value `PlatformDisabled` to that G2 enum, and every G3 code task depends on the G2-A3 enum being merged.

No requirement in this document is a live Meta call, and no task that implements it makes one. Every live step is a separate Owner-gated task (Requirement 1). Approving this specification authorizes no implementation and no live Meta activity.

## Introduction

Phase G3 of the master spec (`Steering/Penguin-Plank-Kiro-Spec.md`, Phase G and R15) reads: "Implement platform-specific publishing, partial-success reporting and safe retry/reconciliation." G2 supplies the publishing pipeline and proves it on fakes. G3 is the phase in which real publishing to the Owner's Facebook Page and Instagram professional account actually happens, safely and under Owner control.

G3 has six parts:

1. A decision and verification stage that resolves the unresolved G1 and G2 conditions through explicit, Owner-authorized controlled tests.
2. Controlled test posts per content type (Facebook single photo, Instagram single photo), each approved by the Owner before it runs, verified and reconciled while they exist, and then cleaned up.
3. A staged rollout with per-platform kill switches, supervised first real scheduled posts and rollback to the Planner's manual export path at any time.
4. Operational readiness: runbooks, audit evidence review and a retention check.
5. Validation of partial-success reporting and safe retry under production conditions.
6. Exit criteria for marking G3 complete, and a statement of what stays with G4.

G3 adds a small amount of code, all testable against fakes: an authorization gate for live calls with an absolute emergency shutdown, per-platform publishing modes and kill switches, post-specific authorizations for supervised posts, a rollout stage policy, a credential expiry warning policy and an evidence recorder. Everything else is documentation, runbooks and Owner-gated verification. G3 reuses the G2 audit service, approval snapshot, status machine, reconciler, redactor and scheduler instead of duplicating them (Requirement 27).

Hard constraints that apply to every requirement below:

- No live call happens without a recorded, in-scope, unexpired Owner authorization, except the standing publish-path calls that Requirement 1 allows after a recorded rollout decision.
- An Off platform mode or a disabled publishing flag blocks every content-creating call, whatever authorization record exists (Requirement 3).
- No authorization is valid for more than 240 minutes. The limit is a constant in code that configuration can only lower (Requirement 2).
- Live mode stays disabled until the Owner explicitly approves it, and the system contains no code path that changes the Meta app mode.
- Tasks that are not marked Owner-gated make no Meta call, create no post, upload no media and request no permission.
- No token, app secret, authorization code or Delivery_URL token appears in code, tests, documents, logs or evidence.
- The Planner's manual export path stays available at every stage, and routine content creation and scheduling gain no extra step.

## Glossary

- **Publishing_System**: The G2 subsystem that prepares, approves, schedules and publishes planner drafts, extended by G3.
- **Owner**: The authenticated user holding the Owner role. The only role allowed to use the Publishing_System.
- **Planner**: The merged Social Content Planner and its manual export path.
- **Platform**: Facebook or Instagram.
- **HoldReason**: The publishing-specific enum established in G2 task 1.20 (G2-A3). G3 appends `PlatformDisabled` to it and defines no other hold reason.
- **Live_Call**: Any network call to a Meta host, including read-only calls and calls that delete content.
- **Content_Creating_Call**: A Live_Call that uploads image bytes or creates or publishes remote content: the Facebook photo upload and publish (`POST {page}/photos`), the Instagram container creation (`POST {ig}/media`) and the Instagram container publish (`POST {ig}/media_publish`). The classification is catalogue data, not a caller choice.
- **Diagnostic_Read**: A Live_Call with method GET that the catalogue lists as creating nothing, such as a token validity read, a Page or Instagram field read, a quota read, a container status read, a recent posts or media read and a post or media read-back.
- **Cleanup_Delete**: A DELETE call on an object of the Test_Post_Ledger.
- **Live_Activity**: A named, Owner-approvable unit of live work, such as the read-only baseline or the Instagram container test. Each Live_Activity has one entry in the Live_Activity_Catalogue and one or more Owner-gated tasks.
- **Live_Activity_Catalogue**: The versioned list of Live_Activities. Each entry names its identifier, its purpose, its allowed calls (HTTP method, endpoint template, resource scope, call class and maximum count per call), its maximum validity, the data it touches, the evidence it records and its abort and cleanup path.
- **Allowed_Call**: One entry in a Live_Activity's allowed-call list.
- **Owner_Authorization**: The written Owner approval of one Live_Activity, recorded as an Authorization_Record in the Audit_Log and in `docs/social-publishing-g3-evidence.md` before any call of that activity.
- **Authorization_Record**: The stored form of an Owner_Authorization: activity identifier, Allowed_Call list with counts, target designation, bound approval and content hash where a post is involved, validity start, validity end, the document reference and the state (Active, Consumed, Expired or Revoked).
- **Post_Authorization**: An Authorization_Record for one supervised real post, bound to one approval, one destination account, one content hash, one prepared-image checksum, one planned time and one validity window (Requirement 25).
- **Authorization_Gate**: The pure policy and the Live_Call_Guard that decide whether one Live_Call may proceed.
- **Live_Call_Guard**: The component, placed in the HTTP pipeline of every real Meta adapter, that asks the Authorization_Gate for a decision before a request leaves the process and records the outcome.
- **Standing_Call**: A Live_Call on the publish path that G2 defines for normal operation (quota read, container creation, container status read, container publish, Facebook photo publish, reconciliation read, token validity read) and that the Standing_Call_Catalogue lists. A call that deletes content is never a Standing_Call.
- **Platform_Mode**: The per-platform publishing mode: Off, ControlledTestOnly or Enabled. The default is Off.
- **Mode_Ceiling**: The maximum Platform_Mode set in host configuration (`SocialPublishing:Facebook:MaximumMode`, `SocialPublishing:Instagram:MaximumMode`). The default is Off.
- **Runtime_Mode**: The Platform_Mode the Owner has set at run time through the Owner-only route. The Runtime_Mode can be lowered at any time and is raised only by an Owner action that carries an authorization reference.
- **Effective_Mode**: The lower of the Mode_Ceiling and the Runtime_Mode, and Off while `SocialPublishing:PublishingEnabled` is false.
- **Emergency_Shutdown**: The state of a Platform whose Effective_Mode is Off, including every Platform while `SocialPublishing:PublishingEnabled` is false.
- **Kill_Switch**: The Owner-only action that sets a Platform's Runtime_Mode to Off immediately, or sets both Platforms to Off. The Live_Call_Guard reads it before every request, with no caching.
- **Controlled_Test**: A post or container created only to verify behavior. Its caption starts with the Test_Label, it passes the Controlled_Test_Content_Policy at approval and it is covered by a Live_Activity authorization.
- **Test_Label**: The configured caption prefix (`SocialPublishing:Live:TestLabel`, default `[TEST - please ignore]`) that every Controlled_Test caption starts with.
- **Test_Target**: The Facebook Page and, where the Owner has one, the Instagram professional account that the Owner designates for a Controlled_Test. The designation is recorded in the Authorization_Record and is by default a separate test Page and, preferably, a separate test Instagram professional account (Owner decision D1).
- **Cleanup_Deadline**: The time by which a Controlled_Test object must be deleted or recorded as manually deleted: its publication time plus `SocialPublishing:Live:TestCleanupMinutes`, and never later than the validity end of its Authorization_Record.
- **Rollout_Stage**: One of S0Off, S1Verification, S2FacebookSupervised, S3InstagramSupervised and S4Steady.
- **Supervision_Stage**: The Rollout_Stage in which a Platform's real posts need a Post_Authorization: S2FacebookSupervised for Facebook and S3InstagramSupervised for Instagram.
- **Rollout_Decision**: The Owner's recorded decision to move to a Rollout_Stage, with the authorization reference, the date and the evidence that satisfies the stage's entry conditions.
- **Supervised_Post**: A real scheduled post that the Owner watches while it publishes, with the Kill_Switch reachable, during a Supervision_Stage.
- **Clean_Supervised_Post**: A Supervised_Post that ended Published with no defect, counted from the later of the stage start and the latest defect reset.
- **Observation_Window**: The number of days (`SocialPublishing:Live:ObservationWindowDays`, default 7, minimum 7, range 7 to 60) a Supervision_Stage must run with zero unresolved defects before the next stage.
- **Evidence_Record**: The redacted, allowlisted record of one Live_Activity: calls made (method, endpoint template, status class, Meta error code and subcode numbers), observed answers to named questions, cleanup status and the Owner reviewer, stored through the G2 PublishingAuditService.
- **Evidence_Redactor**: The pure function that builds an Evidence_Record from raw results by copying only allowlisted fields and removing tokens, secrets, identifiers, usernames, URLs and long opaque strings.
- **Test_Post_Ledger**: The list of every Controlled_Test remote object (container, Facebook post, Instagram media) with its creation time, Cleanup_Deadline, owner of cleanup and cleanup state.
- **Cleanup_State**: One of NotRequired, Pending, Deleted, ManualDeletionRecorded or Failed.
- **Outcome_Unknown**: The G2 Publish_Status PublishingOutcomeUnknown.
- **Visibility_Status**: One of unknown, role-users-only or public, as defined by G2 Requirement 21.
- **Reconciliation_Rehearsal**: A read-only run of the G2 Reconciler against a real post that the Owner published in a Controlled_Test, run while that post still exists.
- **Credential_Issue**: One issue of a credential, identified by the platform and the issue time (a connect or a renewal). A new issue starts a new warning history.
- **Warning_Threshold**: A number of days before credential expiry at which one warning may fire for one Credential_Issue.
- **Monitoring_Panel**: The Owner-only screen section that shows quota, token and certificate expiry warnings, recent failures, Outcome_Unknown jobs and unresolved failures older than the attention period.
- **Live_Verification_Page**: The Owner-only page that holds the one-time integration verification and administrative workflows of G3 (authorizations, preconditions, evidence, rollout controls, drills, ledger). It is separate from the Planner and its approval panel.
- **Runbook**: A procedure document in `docs/social-publishing-runbooks.md` that the Owner can follow without a developer.
- **Exit_Criteria**: The list in Requirement 22 that must all be true before G3 is marked complete.
- **Meta_App**: The Meta developer app "Penguin Plank Social Planner", in Development mode.

## Requirements

### Requirement 1: No live call without a recorded Owner authorization

**User Story:** As the Owner, I want every real call to Meta to be covered by an approval I recorded in advance, so that nothing touches my accounts that I did not approve.

#### Acceptance Criteria

1. WHEN a real Meta adapter is about to send a request, THE Live_Call_Guard SHALL ask the Authorization_Gate for a decision before the request leaves the process.
2. THE Authorization_Gate SHALL allow a Live_Call only when Requirement 3 does not forbid it and at least one of the following is true: (a) an Authorization_Record in state Active covers the exact call, meaning its method, endpoint template, resource scope and remaining count, and the current time is inside its validity period; or (b) the call is a Standing_Call, the Effective_Mode of the target Platform permits it under Requirement 3, a Rollout_Decision with an authorization reference exists for the current Rollout_Stage, and, for a Content_Creating_Call on a Platform in its Supervision_Stage, a matching Post_Authorization exists under Requirement 25.
3. THE Authorization_Gate SHALL allow a call that deletes content, a call that requests a permission, a token exchange and any call that is not in the Live_Activity_Catalogue only under criterion 1.2(a).
4. IF the Authorization_Gate denies a call, THEN THE Live_Call_Guard SHALL send no request, SHALL return a Result failure with the error code LiveAuthorizationRequired, and SHALL write an Audit_Log entry through the G2 PublishingAuditService that names the denied call template and the reason, without any token or identifier.
5. WHEN a call under criterion 1.2(a) is sent, THE Live_Call_Guard SHALL decrement the remaining count of the matching Allowed_Call in the same unit of work that records the attempt in the Audit_Log, and SHALL set the Authorization_Record to Consumed when every Allowed_Call count is zero.
6. WHEN an Authorization_Record is Expired, Consumed or Revoked, THE Authorization_Gate SHALL deny every call under criterion 1.2(a) for that record.
7. THE Authorization_Gate SHALL be a pure function of the call description, the Authorization_Records, the Effective_Modes, the Rollout_Decisions and the current time supplied by TimeProvider.
8. WHILE `SocialPublishing:PublishingEnabled` is false, THE Authorization_Gate SHALL deny every Content_Creating_Call, and SHALL deny every other call that is not under an Active Authorization_Record that Requirement 3.14, 3.15 or 3.16 permits.
9. THE Publishing_System SHALL register no real Meta adapter in the default composition, and the default registration SHALL fail closed without a Live_Call, as G2 Requirement 23.8 states.
10. THE Authorization_Gate SHALL be tested with fake HTTP handlers that fail the test when any real host is contacted.

### Requirement 2: Owner authorization records

**User Story:** As the Owner, I want to give each live activity a written, time-limited authorization that lists exactly what may be called, so that I know the limits before anything runs.

#### Acceptance Criteria

1. WHEN the Owner records an Owner_Authorization, THE Publishing_System SHALL require the activity identifier from the Live_Activity_Catalogue, the Allowed_Call list taken from that catalogue entry, the Test_Target designation where a post is involved, a validity end, and a document reference to the entry in `docs/social-publishing-g3-evidence.md` that contains the written authorization.
2. THE Publishing_System SHALL define the maximum authorization validity as a constant of 240 minutes in the Domain layer, and SHALL reject an Authorization_Record whose validity period is longer than the lowest of that constant, `SocialPublishing:Live:AuthorizationMaxMinutes` and the maximum validity of its catalogue entry.
3. THE Publishing_System SHALL reject an Authorization_Record that lists a call or a count outside the catalogue entry for its activity.
4. WHERE an activity involves a Controlled_Test post, THE Publishing_System SHALL bind the Authorization_Record to one approval identifier and the content hash of that approval's Approval_Snapshot, and SHALL deny the call when the snapshot hash differs.
5. WHEN the Owner records an Owner_Authorization, THE Publishing_System SHALL write an Audit_Log entry with the actor, the time, the activity identifier, the document reference and the Allowed_Call list.
6. WHEN the Owner revokes an Authorization_Record, THE Publishing_System SHALL set it to Revoked at once and SHALL write an Audit_Log entry.
7. THE Publishing_System SHALL expose the authorization routes only to the Owner, and every route SHALL carry an explicit actor context and respond 401 to an anonymous caller and 403 to Staff.
8. THE Publishing_System SHALL NOT allow an agent, a script or a background service to create an Authorization_Record, and SHALL accept one only through the Owner-only route with the Owner's authenticated session.
9. THE Publishing_System SHALL record in each Authorization_Record the abort and cleanup path of its activity, copied from the catalogue entry.
10. IF `SocialPublishing:Live:AuthorizationMaxMinutes` is set above 240, THEN THE Publishing_System SHALL fail startup with a message that names the option, and the option SHALL only be able to lower the maximum validity.
11. IF a stored Authorization_Record has a validity period longer than 240 minutes, THEN THE Authorization_Gate SHALL deny every call under it.

### Requirement 3: Per-platform publishing modes, emergency shutdown and kill switches

**User Story:** As the Owner, I want to switch each platform on, to test-only, or off independently and instantly, and I want Off to mean that nothing new is created on that platform whatever approvals exist, so that a problem on one platform never forces me to stop the other and I can stop everything in one action.

#### Acceptance Criteria

1. THE Publishing_System SHALL default the Mode_Ceiling and the Runtime_Mode of each Platform to Off.
2. THE Publishing_System SHALL compute the Effective_Mode of a Platform as the lower of its Mode_Ceiling and its Runtime_Mode, ordered Off, ControlledTestOnly, Enabled, and SHALL compute it as Off while `SocialPublishing:PublishingEnabled` is false.
3. WHILE a Platform is under Emergency_Shutdown, THE Authorization_Gate SHALL deny every Content_Creating_Call for that Platform, and THE Scheduler SHALL set each unpublished Publish_Job for that Platform to Held with the HoldReason PlatformDisabled.
4. WHILE the Effective_Mode of a Platform is ControlledTestOnly, THE Publisher SHALL run only Publish_Jobs whose caption starts with the Test_Label and whose approval passed the Controlled_Test_Content_Policy, and SHALL set every other job for that Platform to Held with the HoldReason PlatformDisabled.
5. WHEN the Owner activates the Kill_Switch for one Platform, THE Publishing_System SHALL set that Platform's Runtime_Mode to Off in a committed write that takes effect for the next request of any worker, and SHALL write an Audit_Log entry.
6. WHEN the Owner activates the Kill_Switch for all Platforms, THE Publishing_System SHALL set both Runtime_Modes to Off in one committed write.
7. THE Live_Call_Guard SHALL read the Runtime_Mode before every request and SHALL NOT cache it.
8. WHEN a Kill_Switch is activated or `SocialPublishing:PublishingEnabled` becomes false while a Content_Creating_Call has already been sent, THE Publisher SHALL NOT cancel the call or guess its result, SHALL apply the G2 outcome rules (Published, Failed or PublishingOutcomeUnknown followed by reconciliation), SHALL make no further Content_Creating_Call for that job, and SHALL set a job that still has steps to run to Held with the HoldReason PlatformDisabled.
9. THE Publishing_System SHALL raise a Runtime_Mode only through an Owner-only route that requires an authorization reference, SHALL reject a Runtime_Mode above the Mode_Ceiling, and SHALL write an Audit_Log entry.
10. WHEN the Runtime_Mode of a Platform returns to Enabled, THE Publishing_System SHALL leave every Held job Held until the Owner resumes it individually, as G2 Requirement 5.6 states.
11. THE Kill_Switch SHALL be reachable from the Owner header on the Planner page and on the connection page within one action, and SHALL NOT require a deployment or a restart.
12. THE Publishing_System SHALL validate the options `SocialPublishing:Facebook:MaximumMode` and `SocialPublishing:Instagram:MaximumMode` at startup and SHALL fail startup with a message that names the option when a value is not Off, ControlledTestOnly or Enabled.
13. WHILE a Platform is under Emergency_Shutdown, THE Authorization_Gate SHALL deny every Content_Creating_Call regardless of any Active Authorization_Record, Post_Authorization, Standing_Call permission or Rollout_Decision, and no Live_Activity catalogue entry SHALL list a Content_Creating_Call as allowed while its Platform is under Emergency_Shutdown.
14. WHILE a Platform is under Emergency_Shutdown, THE Authorization_Gate SHALL allow a Diagnostic_Read only when an Active Authorization_Record of the activity LA-01, LA-04 or LA-08 lists the exact read template with a remaining count and the target fingerprint matches, and SHALL NOT allow any read through the Standing_Call path.
15. WHILE a Platform is under Emergency_Shutdown, THE Authorization_Gate SHALL allow a Cleanup_Delete only when an Active Authorization_Record lists the DELETE template for a Test_Post_Ledger object that is bound to that record with Cleanup_State Pending and the current time is inside the record's validity period, and SHALL NOT allow a Cleanup_Delete through the Standing_Call path.
16. THE Authorization_Gate SHALL allow a permission request or a token exchange, in any Effective_Mode, only under an Active Authorization_Record of the activity LA-02, and no such call SHALL create content.
17. WHEN the Publisher is about to make a Content_Creating_Call (a Facebook photo upload or publish, an Instagram container creation or an Instagram container publish), THE Publisher SHALL read the Effective_Mode and the publishing flag again immediately before that call, in addition to the check made when the job was claimed, and SHALL make no call when the Platform is under Emergency_Shutdown or the Effective_Mode does not permit the job.

### Requirement 4: Staged rollout

**User Story:** As the Owner, I want real publishing to start with Facebook under supervision, then Instagram, then normal scheduling, so that each step proves itself before the next.

#### Acceptance Criteria

1. THE Publishing_System SHALL define the Rollout_Stages S0Off, S1Verification, S2FacebookSupervised, S3InstagramSupervised and S4Steady, and SHALL start in S0Off.
2. THE Rollout_Controller SHALL allow a move to the next stage only when the Owner records a Rollout_Decision that names the evidence satisfying the entry conditions of that stage.
3. THE Rollout_Controller SHALL require for S1Verification: the preconditions checklist of Requirement 6 signed by the Owner, and the instant-disable and fallback drill of Requirement 19.1 recorded.
4. THE Rollout_Controller SHALL require for S2FacebookSupervised: the Facebook Controlled_Tests of Requirement 13 passed, the Facebook Reconciliation_Rehearsal recorded, the cleanup of those tests recorded, the Visibility_Status recorded, and the Facebook Page token route resolved as Requirement 8 states.
5. THE Rollout_Controller SHALL require for S3InstagramSupervised: the Instagram Controlled_Test of Requirement 13 passed, the Instagram Reconciliation_Rehearsal and cleanup recorded, the Instagram publishing-token compatibility recorded as Requirement 9 states, the full Observation_Window of S2FacebookSupervised elapsed (at least seven days) with zero unresolved defects and the Owner's review recorded, and at least three Clean_Supervised_Posts on Facebook.
6. THE Rollout_Controller SHALL require for S4Steady: the full Observation_Window of S3InstagramSupervised elapsed (at least seven days) with zero unresolved defects and the Owner's review recorded, at least three Clean_Supervised_Posts on Instagram, the successful partial-failure verification of Requirement 21 recorded, and the Owner's written sign-off that scheduling for normal use may start.
7. THE Rollout_Controller SHALL allow a move to any lower stage, including S0Off, at any time without an evidence condition, and SHALL write an Audit_Log entry.
8. THE Rollout_Controller SHALL NOT skip a stage when moving up.
9. WHILE the Rollout_Stage is S0Off or S1Verification, THE Publishing_System SHALL treat the Effective_Mode of both Platforms as not higher than ControlledTestOnly.
10. WHILE the Rollout_Stage is S2FacebookSupervised, THE Publishing_System SHALL treat the Effective_Mode of Instagram as not higher than ControlledTestOnly.
11. THE Rollout_Controller SHALL be a pure function of the current stage, the requested stage, the recorded evidence flags and the Observation_Window dates, and SHALL receive the current time from TimeProvider.
12. THE Publishing_System SHALL show the current Rollout_Stage, the evidence for it and the next stage's unmet entry conditions on the Live_Verification_Page.
13. THE Publishing_System SHALL define the minimum Observation_Window of seven days and the minimum of three Clean_Supervised_Posts per Platform as constants in the Domain layer, and the options `SocialPublishing:Live:ObservationWindowDays` and `SocialPublishing:Live:SupervisedPostsRequired` SHALL only be able to raise them.

### Requirement 5: Evidence recording without secrets

**User Story:** As the Owner, I want each live step to leave a record I can review later, with nothing in it that could be misused, so that the decisions rest on evidence.

#### Acceptance Criteria

1. WHEN a Live_Activity ends, THE Evidence_Recorder SHALL produce one Evidence_Record that holds the activity identifier, the authorization reference, the start and end times, each call made as a method, an endpoint template with placeholders instead of identifiers, a status class and Meta error code and subcode numbers, the observed answers to the questions named by the catalogue entry, the cleanup state and the Owner reviewer.
2. THE Evidence_Redactor SHALL build each Evidence_Record by copying only allowlisted fields, so that a field that is not on the allowlist cannot appear in the record.
3. THE Evidence_Redactor SHALL remove from every free-text field every value that matches a bearer token, an `access_token`, `input_token`, `fb_exchange_token` or `client_secret` pair, an authorization code, a string that starts with `EAA` or `IG` followed by 20 or more characters, a Delivery_URL token, a long opaque string, a numeric Page, Instagram or app identifier, a username and a full URL.
4. THE Evidence_Recorder SHALL store each Evidence_Record as an entry of the existing G2 Audit_Log through the PublishingAuditService, without a second audit store, and SHALL format it as a dated run block that the Owner pastes into `docs/social-publishing-g3-evidence.md` and, where the activity answers a G1 condition, into `docs/meta-publishing-eligibility.md`.
5. THE Publishing_System SHALL NOT write to a repository file from server code.
6. THE Publishing_System SHALL NOT persist a raw Meta response as evidence, and SHALL persist only the mapped fields of the Evidence_Record.
7. WHEN the Owner reviews an Evidence_Record, THE Publishing_System SHALL record the review date and reviewer in the Audit_Log, and an Evidence_Record that has not been reviewed SHALL block the Rollout_Decision that depends on it.
8. THE Evidence_Redactor SHALL be tested with planted tokens, identifiers, usernames and URLs in every free-text field, and the formatted run block and the stored record SHALL contain none of them.

### Requirement 6: Preconditions checklist

**User Story:** As the Owner, I want a checklist of what must be true before any live verification starts, so that no live step runs on an unfinished foundation.

#### Acceptance Criteria

1. THE Publishing_System SHALL present the preconditions checklist of this document on the Live_Verification_Page and SHALL record the Owner's confirmation of each item with its date.
2. WHILE any preconditions item is unconfirmed, THE Rollout_Controller SHALL deny the move to S1Verification and THE Authorization_Gate SHALL deny the creation of any Authorization_Record other than for the activities that the checklist itself requires (the preconditions sign-off and the drill).
3. THE checklist SHALL require that G2 increments A to F are merged and verified with the fake-based tests passing, and that the outcome of each of G2 tasks 7.1 to 7.7 is recorded as done, not needed or blocked with a reason.
4. THE checklist SHALL require that the key recovery rehearsal of G2 task 7.2 has a recorded successful result, and that the production backup destination for the Key_Recovery_Set is configured with the daily change check.
5. THE checklist SHALL require the Owner confirmations of G2 Requirement 20 (Instagram account type, Page Publishing Authorization, Page two-factor status) to be recorded.
6. THE checklist SHALL require that the Page discovery outcome of G2 task 7.4 is recorded, or that the Owner has accepted the configured Page ID route and recorded that the cause of the empty `me/accounts` result stays unconfirmed.
7. THE checklist SHALL require that the delivery route of G2 task 7.7 is exposed with rate limiting and returns 404 while publishing is disabled.
8. THE checklist SHALL require that the Owner decisions D1 to D8 recorded in this document on 2026-12-13 are copied into `docs/social-publishing-g3-evidence.md`, and that the open items O1 to O3 are acknowledged.
9. THE checklist SHALL require that a current database backup exists and that the migration `AddSocialPublishingLive` is applied only after that backup, on the Owner's instruction.
10. THE checklist SHALL require that the Meta_App is recorded as in Development mode and that no code path changes that mode.
11. THE Publishing_System SHALL treat a G2 task 7 outcome recorded as blocked as a stop condition for every G3 activity that depends on it, and SHALL name the dependent activities.
12. THE checklist SHALL require, before the first live task, that the Owner has created and configured the separate Facebook test Page and has recorded whether a separate Instagram professional test account exists (Owner decision D1), and G3 SHALL NOT create or configure either account before the integration testing stage begins.

### Requirement 7: Controlled test content and targets

**User Story:** As the Owner, I want test posts to be obviously tests and to go only where I chose, so that a test never confuses followers or touches the wrong account.

#### Acceptance Criteria

1. THE Publishing_System SHALL treat an approval as a Controlled_Test when its caption starts with the Test_Label, and SHALL accept such an approval only when the caption and image pass the Controlled_Test_Content_Policy and the image is on the Owner-approved list of test images.
2. THE Controlled_Test_Content_Policy SHALL reject a Controlled_Test caption that contains a link, a mention, a hashtag, a product claim, a price, a customer name or contact data.
3. THE Publishing_System SHALL use only images created for testing, which carry no customer data, no personal data and no product claim, and SHALL record each test image's SHA-256, width, height and size in the Evidence_Record.
4. THE Publishing_System SHALL record the Test_Target designation in the Authorization_Record and SHALL deny a Live_Call whose Page identifier or Instagram account identifier differs from the designated target, without writing either identifier to a log.
5. WHERE the Owner designates a separate test Page for Facebook, THE Publishing_System SHALL use the configured `SocialPublishing:FacebookPageId` of that Page for the duration of the activity and SHALL record the change in the Audit_Log.
6. THE Publishing_System SHALL NOT run a Controlled_Test on a real Page or account while a Test_Target that the Owner designated for that activity is available, unless the Owner records the reason.
7. THE Publishing_System SHALL record for every Controlled_Test the Cleanup_Deadline and the person responsible for cleanup before the first call of the activity.
8. THE Publishing_System SHALL limit each Controlled_Test activity to the number of creating calls named in its catalogue entry.

### Requirement 8: Page token route and Page discovery outcome in production conditions (G1 F1, Q1)

**User Story:** As the Owner, I want the Facebook Page token route confirmed with real evidence, so that Facebook publishing does not rest on an unexplained empty `me/accounts` list.

#### Acceptance Criteria

1. WHEN the Owner authorizes the read-only baseline activity, THE Publishing_System SHALL record whether a Page access token for the configured Page ID was obtained, by which of the five G2 discovery strategies, and which Page tasks the token carries, with no identifier or token in the record.
2. IF the Page tasks cannot be read or lack CREATE_CONTENT, MANAGE or MODERATE, THEN THE Publishing_System SHALL record the Facebook route as NeedsAttention, SHALL name the missing task, and SHALL stop every later Facebook activity.
3. THE Publishing_System SHALL record the cause of the empty `me/accounts` result as confirmed or as still unconfirmed, and WHERE the cause stays unconfirmed SHALL record that the configured Page ID route is the production route.
4. THE Publishing_System SHALL record the Facebook route decision in `docs/social-publishing.md` and in a dated run block of `docs/meta-publishing-eligibility.md`, without identifiers.
5. WHEN the Page link affects Instagram publishing on the Facebook Login route, THE Publishing_System SHALL record that effect and the final Instagram route in the same run block (G1 I10, Q12).

### Requirement 9: Instagram publishing-token compatibility and ads permission necessity (G1 I5, I8, Q5, Q6)

**User Story:** As the Owner, I want to know which token type Instagram publishing accepts and whether the ads permissions are needed, so that the connection stores the right token and asks for no more than it needs.

#### Acceptance Criteria

1. WHEN the Owner authorizes the Instagram container test, THE Publishing_System SHALL create at most one container with the working-assumption token (the Facebook User token) and, only where that call fails with a token or permission error and the authorization lists it, at most one container with the Page token, and SHALL record which token type each call used and which one Meta accepted.
2. THE Publishing_System SHALL record the publishing-token compatibility as Confirmed only after the controlled Instagram post of Requirement 13 has published with the recorded token type, and SHALL record the container-only result as partial evidence until then.
3. IF the container call fails with an error that names a missing `ads_management` or `ads_read` permission, THEN THE Publishing_System SHALL record the permission as needed, SHALL request nothing, and SHALL stop until the Owner authorizes the separate permission-request activity.
4. IF both container calls succeed without those permissions, THEN THE Publishing_System SHALL record `ads_management` and `ads_read` as not needed for the MVP route.
5. WHEN the Owner authorizes a permission request, THE Publishing_System SHALL request only the permission named in the authorization, SHALL perform the reconnect through the G2 Connect_Flow, and SHALL record the granted scopes.
6. IF Meta accepts neither token type, THEN THE Publishing_System SHALL record the Instagram Facebook Login route as not working for publishing, SHALL stop the Instagram activities, and SHALL record the Instagram Login route as the candidate for a G2 design change.
7. THE Publishing_System SHALL store the token type that Meta accepted as the connection's publishing token type and SHALL show it on the connection page.

### Requirement 10: Instagram container behavior (G1 I4, I1)

**User Story:** As the Owner, I want container behavior observed on my own account, so that the scheduler's container timing rests on facts.

#### Acceptance Criteria

1. THE Publishing_System SHALL record, from the container test, the container status values observed, the polling interval used, the elapsed time from creation to the status that permits publishing, and the Meta error code and subcode of any error status.
2. WHEN a container created in the container test is read after more than 24 hours, THE Publishing_System SHALL record the status that Meta returns under a separate read-only authorization, and SHALL NOT attempt to publish the container, because a container that has not expired would create a post.
3. THE Publishing_System SHALL record whether `content_publishing_limit` changes after a container is created without being published.
4. THE Publishing_System SHALL record the observed container creation to ready time and SHALL use it to confirm or correct the default `SocialPublishing:ContainerLeadMinutes` in the G3 evidence, with any option change made by the Owner.
5. THE Publishing_System SHALL create no container that it does not intend to read, and SHALL never publish a container in the container-only activity.

### Requirement 11: Facebook photo constraints (G1 F4, Q10)

**User Story:** As the Owner, I want the accepted Facebook photo formats and sizes observed, so that approved photos do not fail at Meta.

#### Acceptance Criteria

1. THE Publishing_System SHALL record, from controlled uploads on the designated Test_Target, whether Meta accepted each of these images: a standard JPEG within the Instagram limits, a PNG, a JPEG larger than 8 MB and below the next probe size, and one image that the G2 `FacebookImagePolicy` would reject, and SHALL record the Meta error code and subcode for each rejection.
2. THE Publishing_System SHALL limit the format and size probes to at most `SocialPublishing:Live:MaxFacebookProbeUploads` uploads (default 4, range 1 to 6), and SHALL run them only on a Test_Target that is not the Owner's real Page unless the Owner records the reason.
3. THE Publishing_System SHALL delete each probe post under the cleanup rules of Requirement 14 before the next probe starts.
4. THE Publishing_System SHALL record the photo count limit as documented only, because multi-photo Facebook posts are outside the MVP, and SHALL run no multi-photo upload.
5. WHEN the probes complete, THE Publishing_System SHALL propose the values of `SocialPublishing:FacebookLimits` as a change for the Owner to accept, and SHALL NOT change them without the Owner's decision.
6. THE Publishing_System SHALL record whether Meta fetched a photo `url` value without authentication, only where the Owner authorizes one upload by `url`, and SHALL otherwise record the question as not tested because the MVP uploads file bytes.

### Requirement 12: Visibility and Live mode (G1 F2, I7, Q2, Q13)

**User Story:** As the Owner, I want to know whether a post made by the development-mode app can be seen by people who have no role on the app, and I want to decide about Live mode with that evidence.

#### Acceptance Criteria

1. WHEN a Controlled_Test post exists, THE Owner SHALL check its visibility from a browser session that has no login and, where available, from a Facebook or Instagram account that has no role on the Meta_App, and SHALL record each result in the Evidence_Record as visible or not visible, with no URL or username.
2. THE Publishing_System SHALL record the Visibility_Status as public only when a non-role observer saw the post, as role-users-only only when the Owner records that a non-role observer could not see it, and as unknown otherwise.
3. THE Publishing_System SHALL record that the visibility result obtained on a separate test Page applies to the app mode and not to the Page, and SHALL ask the Owner to confirm it on a real account only when the Owner chooses to.
4. THE Publishing_System SHALL keep the Meta_App in Development mode until the visibility testing of the Controlled_Tests is complete, and WHERE the Visibility_Status is role-users-only SHALL present the Owner with the choice of staying in Development mode with a limited audience or approving Live mode, and SHALL record the Owner's decision.
5. WHERE the Owner approves Live mode, THE Publishing_System SHALL record the Owner's separate written approval, SHALL leave the mode change to the Owner to execute manually in the Meta dashboard, and SHALL make no call that changes the app mode.
6. WHERE the Owner has switched the Meta_App to Live mode, THE Publishing_System SHALL require a post-switch visibility confirmation test under a new authorization before the Rollout_Controller allows S2FacebookSupervised.
7. THE Publishing_System SHALL re-read Meta's current requirements for switching to Live mode and for any review, under the documentation re-read task, before the Owner decides, and SHALL record the read date and the source pages.
8. THE Publishing_System SHALL keep `SocialPublishing:LiveModeApproved` false until the Owner records approval, and SHALL contain no automatic switch to Live mode.

### Requirement 13: Controlled test posts per content type

**User Story:** As the Owner, I want one approved test post per content type before that type is enabled, so that I see the real behavior before any customer-facing post.

#### Acceptance Criteria

1. THE Publishing_System SHALL enable no content type on a Platform without a recorded, Owner-approved Controlled_Test of that content type on that Platform whose outcome is Passed.
2. THE Publishing_System SHALL run one Controlled_Test for Facebook single photo and one for Instagram single photo, and SHALL run no Reel, carousel, video or Story test.
3. WHEN the Owner approves a Controlled_Test, THE Publishing_System SHALL use the normal G2 approval, preparation, scheduling and publishing pipeline, so that the test exercises the production path, with the Test_Label identifying the approval as a Controlled_Test and without any added field in the Planner approval panel.
4. WHEN a Controlled_Test post publishes, THE Publishing_System SHALL read the post back, under the authorization, and SHALL record whether the remote object exists, whether its caption matches the snapshot caption hash, and whether its image checksum matches where Meta exposes it.
5. WHEN the Instagram Controlled_Test publishes, THE Publishing_System SHALL read `content_publishing_limit` before and after and SHALL record the change in `quota_usage`.
6. THE Publishing_System SHALL record a Controlled_Test outcome as Passed, Failed or Aborted, with the reason for a Failed or Aborted outcome, and SHALL NOT repeat a failed content-creating call within the same authorization except as the G2 retry rules allow.
7. IF a Controlled_Test ends as Outcome_Unknown, THEN THE Publishing_System SHALL run the G2 Reconciler under the same authorization's read calls and SHALL record whether reconciliation found the post.
8. THE Publishing_System SHALL show the Controlled_Test outcomes on the Live_Verification_Page and SHALL use them for the Rollout_Controller entry conditions.

### Requirement 14: Cleanup and deletion of test content

**User Story:** As the Owner, I want every test post removed promptly and verifiably, after I have finished reading and reconciling it, so that test content does not stay on my accounts.

#### Acceptance Criteria

1. THE Publishing_System SHALL add every container, Facebook post and Instagram media object created by a Controlled_Test to the Test_Post_Ledger with Cleanup_State Pending and its Cleanup_Deadline.
2. THE Publishing_System SHALL verify, in the documentation re-read task and before any test post, which delete endpoints Meta documents for a Facebook Page post and for an Instagram media object and which granted permissions they need, and SHALL record the result.
3. WHERE a documented delete endpoint exists for a Facebook Page post and its permission is already granted, THE Publishing_System SHALL include the delete call in the Allowed_Call list of the activity, so that the cleanup call is itself covered by the Owner_Authorization.
4. THE Publishing_System SHALL treat Instagram test cleanup as manual, SHALL name the Owner steps in the Runbook, and SHALL set the Cleanup_State to ManualDeletionRecorded only when the Owner records the deletion with the time; WHERE the documentation re-read records an official Instagram media delete operation and a verification of it is recorded, THE Publishing_System MAY list that delete call in the catalogue only after the Owner approves a catalogue amendment.
5. WHEN a Controlled_Test post publishes, THE Publishing_System SHALL set its Cleanup_Deadline to the publication time plus `SocialPublishing:Live:TestCleanupMinutes` (default 60, range 15 to 120), not later than the validity end of its Authorization_Record, and SHALL start cleanup no later than the Cleanup_Deadline, and immediately when the test ends Failed or Aborted.
6. WHEN a delete call is made, THE Publishing_System SHALL read the object back under the same authorization and SHALL set the Cleanup_State to Deleted only when the read shows the object is gone.
7. IF a delete call fails, THEN THE Publishing_System SHALL set the Cleanup_State to Failed, SHALL show the Owner the manual steps, and SHALL block the next Live_Activity until the Owner records a resolution.
8. THE Publishing_System SHALL block the Rollout_Decision to the next stage while any Test_Post_Ledger entry has Cleanup_State Pending or Failed.
9. THE Publishing_System SHALL NOT delete any object that is not in the Test_Post_Ledger, and SHALL deny a delete call whose object identifier is not a ledger entry bound to the authorization.
10. THE Publishing_System SHALL start the cleanup of a Controlled_Test object only after the verification reads and the Reconciliation_Rehearsal for that object are recorded, or when the Cleanup_Deadline arrives, whichever is first.

### Requirement 15: Reconciliation feasibility on real data (G1 duplicate-post risk)

**User Story:** As the Owner, I want to know whether a post whose confirmation was lost can be found again on the real platform, so that a timeout after success is resolved without a second post.

#### Acceptance Criteria

1. WHEN a Controlled_Test post exists and its Cleanup_State is Pending, THE Publishing_System SHALL run a Reconciliation_Rehearsal against that existing post under a read-only authorization: it SHALL seed a test job in Outcome_Unknown with the remote identifier withheld, run the Reconciler with the caption fingerprint and a time window around the attempt, and record whether the Reconciler found exactly one match.
2. THE Publishing_System SHALL record, per Platform, the reconciliation method as Confirmed or Unresolved: the container status and recent media read for Instagram, and the recent posts read for Facebook.
3. THE Publishing_System SHALL record the smallest time window and the caption fingerprint form that produced exactly one match, and the delay between publishing and the post appearing in the recent-posts or recent-media read.
4. IF the rehearsal finds no match, more than one match or a read error, THEN THE Publishing_System SHALL record the method as Unresolved for that Platform and SHALL keep the G2 behavior that requires Owner review instead of an automated match.
5. THE Publishing_System SHALL NOT induce a real timeout after success, and SHALL NOT publish a second post to test reconciliation.
6. WHEN a Platform's reconciliation method is recorded Unresolved, THE Rollout_Controller SHALL still allow the stage, and the Runbook SHALL name the manual resolution for Outcome_Unknown on that Platform.
7. THE Publishing_System SHALL run the Reconciliation_Rehearsal for a Platform before the cleanup of that Platform's Controlled_Test post and within the authorized Cleanup_Deadline, and SHALL NOT create a test post solely for the rehearsal while the original post is available.
8. IF the Cleanup_Deadline arrives before the Reconciliation_Rehearsal is complete, THEN THE Publishing_System SHALL proceed with the cleanup, SHALL record the rehearsal as Incomplete, and SHALL allow a new test post for the rehearsal only under a new authorization that records why the original was not available.

### Requirement 16: Publishing limit versus observed quota (G1 I1, Q11)

**User Story:** As the Owner, I want to know what quota Meta actually enforces on my account, so that the limit check uses the real figure.

#### Acceptance Criteria

1. WHEN the Owner authorizes the read-only baseline, THE Publishing_System SHALL record `quota_total`, `quota_duration` and `quota_usage` as Meta returns them, and SHALL compare them with the figures in the G1 results block.
2. WHEN a Controlled_Test publishes on Instagram, THE Publishing_System SHALL record whether `quota_usage` increased by one for that post.
3. THE Publishing_System SHALL record the figure that Meta returned and the figures that Meta's pages state (100 and 50), and SHALL NOT write either figure into code, options or documents as a fixed limit.
4. IF the observed `quota_total` differs from the value recorded on 2026-12-13, THEN THE Publishing_System SHALL record the new value with its date as account-specific and changeable.
5. THE Monitoring_Panel SHALL show the last quota read with its time.

### Requirement 17: Supervised first real posts and observation

**User Story:** As the Owner, I want the first real scheduled posts to run while I watch, so that I can stop at the first sign of trouble.

#### Acceptance Criteria

1. WHEN the Owner authorizes a real Facebook scheduled post, THE Publishing_System SHALL require the post to be approved through the normal G2 pipeline with a planned time that the Owner chose, a Rollout_Stage of S2FacebookSupervised, a Facebook Effective_Mode of Enabled and a Post_Authorization for that post.
2. WHEN the Owner authorizes a real Instagram scheduled post, THE Publishing_System SHALL require the same conditions with a Rollout_Stage of S3InstagramSupervised and an Instagram Effective_Mode of Enabled.
3. THE Publishing_System SHALL show the Owner on the Live_Verification_Page, before a Supervised_Post's planned time, the approved caption, the prepared image checksum, the planned time in the Scheduling_Zone, the Kill_Switch and the manual export path on one screen.
4. WHEN a Supervised_Post publishes, THE Publishing_System SHALL read the remote post back under the Standing_Call rules and SHALL record in the Evidence_Record that exactly one remote object exists for the Destination, with its status, and SHALL record the delay between the planned time and the publish time.
5. THE Rollout_Controller SHALL keep a Platform in its Supervision_Stage until both of these are true: at least `SocialPublishing:Live:SupervisedPostsRequired` (minimum 3) Clean_Supervised_Posts exist on that Platform, and the Observation_Window of that stage (minimum seven days) has completed.
6. WHEN a defect occurs during a Supervised_Post, THE Owner SHALL be able to activate the Kill_Switch, and THE Publishing_System SHALL record the defect with its category and SHALL reset the Observation_Window of that stage and the count of Clean_Supervised_Posts of that Platform.
7. THE Publishing_System SHALL define a defect as any of: a duplicate post, a post at a time other than the planned time beyond the Late_Start_Tolerance, a post whose content differs from the snapshot, an Outcome_Unknown that Reconciliation could not resolve, a token or permission failure that the connection screen did not surface, or a Kill_Switch that did not stop the next call.
8. THE Observation_Window of a stage SHALL end only when at least seven days (or the configured higher number) have elapsed since the later of the stage start and the latest defect, at least the required number of Clean_Supervised_Posts have ended since that same point, and the Owner has reviewed the Monitoring_Panel and the Audit_Log for the period and recorded the review.

### Requirement 18: Monitoring

**User Story:** As the Owner, I want one place that shows what needs my attention, so that a failing publish or an expiring token never goes unnoticed.

#### Acceptance Criteria

1. THE Monitoring_Panel SHALL show for each Platform: the Effective_Mode, the Connection_State, the token expiry date and warning, the last quota read, the count of Held jobs with their hold reasons, the count of Failed jobs, and the count of Outcome_Unknown jobs with the age of the oldest.
2. WHEN the Data_Protection_Certificate is within 60 days, 30 days or 7 days of its expiry date, THE Monitoring_Panel SHALL show a warning for the nearest threshold crossed, using the G2 Token_Monitor thresholds, which Requirement 26 leaves unchanged.
3. WHEN a Meta token is within 30 days, 7 days or 1 day of its expiry date, THE Monitoring_Panel SHALL show the warning that Requirement 26 selects for the nearest eligible threshold, naming the Platform and the expiry date.
4. WHEN a Publish_Job has stayed Failed and unresolved for longer than `SocialPublishing:UnresolvedFailureAttentionDays`, THE Monitoring_Panel SHALL show the job with its age, as G2 Requirement 28.10 states.
5. WHEN a Publish_Job is Outcome_Unknown, THE Monitoring_Panel SHALL show it at the top of the panel with the Runbook action for that Platform until the Owner resolves it.
6. WHEN a Publish_Job becomes Failed, Held or Outcome_Unknown, or a Kill_Switch is activated, THE Publishing_System SHALL show a banner on every Owner page until the Owner acknowledges it.
7. THE Monitoring_Panel SHALL show the Rollout_Stage, the Observation_Window end date and the count of Clean_Supervised_Posts.
8. THE Monitoring_Panel SHALL make no Live_Call when it loads, and SHALL read only stored state.
9. WHERE the Owner configures a notification address, THE Publishing_System SHALL send a notification for each event in criterion 18.6, and SHALL leave notification delivery out of scope when no address is configured.

### Requirement 19: Rollback to the manual fallback and instant disable

**User Story:** As the Owner, I want to stop real publishing at any moment and keep posting by hand, so that a problem never leaves me without a way to market.

#### Acceptance Criteria

1. WHEN the Owner starts the drill, THE Publishing_System SHALL support an instant-disable and fallback drill before S1Verification: with a scheduled job held in a test configuration and no live call made, the Owner activates the Kill_Switch, confirms the job becomes Held with the HoldReason PlatformDisabled, confirms that an Active test authorization does not allow a content-creating call to a fake endpoint, and confirms that the Planner's caption copy, photo download and Business Suite link still work.
2. WHEN the Kill_Switch is activated, THE Web client SHALL show the manual export path and the manual status controls for every affected Destination, as G2 Requirement 19 states.
3. THE Runbook SHALL describe three ways to disable publishing, in this order of speed: the Kill_Switch on the Live_Verification_Page or connection page, setting `SocialPublishing:PublishingEnabled` to false in host configuration and restarting, and disconnecting the Meta connection.
4. WHEN the Owner moves the Rollout_Stage to a lower stage, THE Publishing_System SHALL set the Runtime_Modes that the lower stage does not permit to Off and SHALL leave every approval and snapshot unchanged.
5. THE Publishing_System SHALL keep every unpublished job Held, not dropped, after a rollback, and SHALL require the Owner to resume or cancel each job.
6. WHILE the Rollout_Stage is S0Off, THE Publishing_System SHALL behave as the Planner alone for every Destination.

### Requirement 20: Operational readiness

**User Story:** As the Owner, I want written procedures and a review of what the system recorded, so that I can operate publishing without a developer.

#### Acceptance Criteria

1. THE Publishing_System SHALL have a Runbook for each of: reconnecting after token expiry, token expiry and renewal, resolving an Outcome_Unknown job per Platform, key recovery from the Key_Recovery_Set, incident response, disabling publishing instantly, resolving a Page Publishing Authorization or two-factor failure, manual deletion of a test or erroneous post, switching the Page ID between a test Page and the real Page, and the audit evidence review and retention check.
2. THE Runbook for key recovery SHALL reference the recorded result of the G2 rehearsal (task 7.2) and SHALL be marked not ready for production while that result is missing.
3. THE Runbook for incident response SHALL include steps for a suspected token leak (activate the Kill_Switch, disconnect, revoke the app's access in Meta, reset the app secret, reconnect, review the Audit_Log), an accidental public post (delete it, activate the Kill_Switch for that Platform, record the event), an account restriction notice from Meta (stop all publishing, do not retry, contact Meta support, use the manual export path), and a duplicate post.
4. WHEN the Owner reviews the audit evidence, THE Publishing_System SHALL support a review of every Owner_Authorization, Post_Authorization, Rollout_Decision, Controlled_Test and cleanup record, and SHALL record the review date in the Audit_Log.
5. THE Publishing_System SHALL verify before G3 completion that audit entries are retained indefinitely by default, that no purge removes an audit entry, an Evidence_Record or the Publishing_Evidence, and that the prepared-image purge still keeps the evidence unchanged, as G2 Requirement 28 states.
6. THE Publishing_System SHALL record in the Runbook the Owner's contact steps for Meta support and the location of the app dashboard without any credential.
7. THE Runbook SHALL be reviewed by the Owner, and the review date SHALL be recorded before S1Verification.

### Requirement 21: Partial success and safe retry in production conditions

**User Story:** As the Owner, I want proof, on the real platforms, that one platform's failure never causes a second post on the other, so that I can trust two-destination approvals.

#### Acceptance Criteria

1. THE Publishing_System SHALL validate, in one supervised two-destination approval, that each Destination's outcome is recorded separately and that no combined success is shown.
2. WHEN the Owner activates the Instagram Kill_Switch after the Facebook Destination has published and before the Instagram Destination's planned time, THE Publishing_System SHALL show Facebook as Published and Instagram as Held with the HoldReason PlatformDisabled, SHALL make no second Facebook publish call, and SHALL make no Instagram Content_Creating_Call.
3. WHEN the Owner then resumes the Instagram job after restoring the Instagram Runtime_Mode and recording a new Post_Authorization, THE Publishing_System SHALL publish Instagram once and SHALL make no Facebook call.
4. THE Publishing_System SHALL read both remote objects back under the Standing_Call rules and SHALL record that exactly one Facebook post and exactly one Instagram media object exist for the approval.
5. THE Publishing_System SHALL NOT repeat a Facebook publish because the Instagram Destination failed, was held or is Outcome_Unknown, and SHALL NOT repeat an Instagram publish because the Facebook Destination failed, was held or is Outcome_Unknown, in production conditions as in G2 Requirement 17.16.
6. THE Publishing_System SHALL NOT induce a Meta failure, a forged timeout or a rejected request on a real platform to test retry, and SHALL use the Kill_Switch and the G2 fake-based tests for failure paths.
7. WHEN a real Outcome_Unknown occurs after the first Supervised_Post, THE Publishing_System SHALL follow the Runbook for that Platform, and the Owner SHALL record the outcome and the Reconciliation result in the Evidence_Record.
8. WHEN a real Publish_Job fails with a permanent platform error, THE Publishing_System SHALL show the redacted Meta error and the manual export path, as G2 Requirement 15.7 states, and the Owner SHALL record whether the message was actionable.

### Requirement 22: Exit criteria and the G4 boundary

**User Story:** As the Owner, I want a clear list that decides when G3 is complete, so that I can mark it done on evidence.

#### Acceptance Criteria

1. THE Publishing_System SHALL treat G3 as complete only when every Exit_Criteria item is recorded as met by the Owner: the preconditions checklist signed; every Live_Activity of the catalogue either run with a reviewed Evidence_Record or recorded as not needed with a reason; the Facebook and Instagram Controlled_Tests Passed; the Test_Post_Ledger with no entry Pending or Failed; the Page token route and the Instagram publishing-token compatibility recorded; the Visibility_Status recorded and the Live-mode decision recorded; the observed quota recorded; the reconciliation method recorded per Platform; at least three Clean_Supervised_Posts per Platform; the partial-failure validation recorded; the full seven-day Observation_Windows of S2FacebookSupervised and S3InstagramSupervised elapsed with no open defect; the Owner's S4Steady sign-off recorded; every Runbook reviewed; the audit evidence review recorded; the retention check recorded; and the rollback drill recorded.
2. THE Publishing_System SHALL record the open items that remain after G3 as a list in `docs/social-publishing-g3-evidence.md`, with the owner of each item.
3. THE Publishing_System SHALL leave the G3 checkbox in `Steering/Penguin-Plank-Kiro-Spec.md` unchanged until the Owner decides, in a separate decision recorded with the evidence, to check it.
4. THE Publishing_System SHALL record the G1 conditions F1 to F6 and I1 to I10 and the open questions Q1 to Q14 each as resolved, not applicable or carried forward, with the evidence reference, in the traceability table of `docs/social-publishing-g3-evidence.md`.
5. THE following items SHALL remain with G4 and SHALL be referenced, not delivered, by G3: the end-to-end test suite for the manual export fallback, the approval invalidation test matrix, token expiry test matrix against the real adapters, and unsupported format handling tests.
6. THE Publishing_System SHALL list in the evidence document which G4 items the G3 evidence already supports, without marking any G4 item complete.

### Requirement 23: Non-goals

**User Story:** As the Owner, I want clear boundaries, so that G3 stays small and safe.

#### Acceptance Criteria

1. THE Publishing_System SHALL NOT implement or test Reels, carousels, video, Stories or multi-photo posts in G3.
2. THE Publishing_System SHALL NOT implement or use engagement management (reading or moderating comments, reactions or messages) in G3.
3. THE Publishing_System SHALL NOT implement or use ads access in G3, and SHALL request `ads_management` or `ads_read` only under Requirement 9.3 and 9.5.
4. THE Publishing_System SHALL NOT switch the Meta_App to Live mode, and SHALL NOT contain a call that changes the app mode.
5. THE Publishing_System SHALL NOT support more than one Facebook Page and one Instagram professional account in the production configuration, and the designation of a separate test Page SHALL be a temporary option change recorded under Requirement 7.5.
6. THE Publishing_System SHALL NOT implement native Facebook scheduling in G3, and SHALL keep application-side scheduling for both Platforms.
7. THE Publishing_System SHALL NOT send automated customer messages or post to a personal profile.
8. THE Publishing_System SHALL NOT implement an unpublished-post probe or an unpublished-post parameter in the Facebook adapter in G3.

### Requirement 24: Testability and boundaries

**User Story:** As a developer, I want the G3 code testable without Meta, so that it is built and verified before any live step.

#### Acceptance Criteria

1. THE Publishing_System SHALL implement the Authorization_Gate, the emergency shutdown rule, the Post_Authorization binding check, the Platform_Mode evaluation, the Rollout_Controller, the Controlled_Test_Content_Policy, the credential expiry warning policy and the Evidence_Redactor as pure functions in Domain, with no dependency on EF Core, ASP.NET Core, HTTP or the clock.
2. THE Publishing_System SHALL define the authorization store, the Runtime_Mode store, the rollout store, the Test_Post_Ledger store and the warning notice store as narrow ports in Application with in-memory fakes in the test project.
3. THE Publishing_System SHALL receive the clock through TimeProvider and generated identifiers through the identifier generator.
4. THE Publishing_System SHALL return expected business failures as typed Result values with error codes, and SHALL append the error code `LiveAuthorizationRequired = 38` to `ErrorCode` without renumbering, with its API mapping and a pinning test.
5. THE Publishing_System SHALL add the G3 options with validation and the defaults and ranges stated in this document, and SHALL fail startup with a message that names an invalid option.
6. THE Publishing_System SHALL test persistence for authorizations, Runtime_Modes, the Test_Post_Ledger and warning notices against real SQL Server with the real migration.
7. THE Publishing_System SHALL pass a CancellationToken through every I/O-capable method.
8. THE Publishing_System SHALL perform no Live_Call in any automated test.

### Requirement 25: Post-specific authorization for supervised publication

**User Story:** As the Owner, I want each supervised real post to run only under an authorization made for that exact post, so that a standing permission can never publish something I did not watch.

#### Acceptance Criteria

1. WHILE a Platform is in its Supervision_Stage, THE Authorization_Gate SHALL allow a Content_Creating_Call for a job of that Platform that is not a Controlled_Test only when an Active Post_Authorization matches the job, and a Standing_Call permission alone SHALL NOT allow it.
2. THE Publishing_System SHALL bind each Post_Authorization to the approval identifier, the destination account fingerprint, the content hash of the Approval_Snapshot, the SHA-256 of the prepared image, the planned publication time and a validity window that contains the planned time and is not longer than 240 minutes.
3. IF any of the approval identifier, destination account fingerprint, content hash, prepared-image checksum or planned time of the job at execution differs from the value bound in the Post_Authorization, THEN THE Authorization_Gate SHALL deny the Content_Creating_Call.
4. IF the current time is outside the validity window of the Post_Authorization, THEN THE Authorization_Gate SHALL deny the Content_Creating_Call.
5. THE Publishing_System SHALL allow each Post_Authorization one Content_Creating_Call per template of one publication (one Facebook photo publish, or one Instagram container creation and one Instagram container publish), SHALL set it to Consumed when those calls are used, and SHALL require a new Post_Authorization for a retry or for any other approval, destination or time.
6. WHEN the Owner records a Post_Authorization on the Live_Verification_Page, THE Publishing_System SHALL fill the bound values from the stored approval and prepared image, and the Owner SHALL choose only the validity window and the document reference.
7. IF the Authorization_Gate denies a Content_Creating_Call of a supervised job, THEN THE Publisher SHALL set the job to Held with the HoldReason PlatformDisabled, SHALL NOT set it to Failed, and SHALL record the gate reason in the Audit_Log.
8. THE Post_Authorization SHALL be an execution permit bound to the G2 Approval_Snapshot and SHALL NOT approve, alter or replace the content approval of G2.
9. WHILE a Platform is under Emergency_Shutdown, THE Authorization_Gate SHALL deny the Content_Creating_Call even when a matching Post_Authorization is Active (Requirement 3.13).
10. WHILE a Platform is in S4Steady, or has left its Supervision_Stage, THE Publishing_System SHALL require no Post_Authorization and no other approval step beyond the G2 approval for ordinary scheduled publishing on that Platform.

### Requirement 26: Credential expiry warnings

**User Story:** As the Owner, I want to be warned in good time before the Meta token expires, once per warning level, so that I can reconnect without a failed post and without repeated alerts.

#### Acceptance Criteria

1. THE Publishing_System SHALL warn for the Meta token at the Warning_Thresholds of 30 days, 7 days and 1 day (`SocialPublishing:Live:MetaTokenWarningDays`, default 30, 7 and 1), and SHALL keep the Data Protection certificate warnings at 60, 30 and 7 days as G2 Requirement 4.18 states, as a separate policy.
2. THE credential expiry warning policy SHALL fire a Warning_Threshold for a Credential_Issue only when the lifetime from issue to expiry was greater than that threshold at issue time, and only when the remaining lifetime has reached the threshold.
3. WHEN a credential is issued with a remaining lifetime of one day or less, THE Publishing_System SHALL fire one immediate short-lived notice for that Credential_Issue and SHALL fire no Warning_Threshold for it.
4. THE Publishing_System SHALL fire at most one warning per Warning_Threshold per credential per Credential_Issue, however often the policy is evaluated and across restarts, and WHERE several thresholds are due at the same evaluation, SHALL announce only the smallest due threshold and mark the larger ones as superseded.
5. WHEN a credential is renewed or reconnected, THE Publishing_System SHALL start a new Credential_Issue with a new warning history.
6. WHEN the expiry time of a Credential_Issue has passed, THE credential expiry warning policy SHALL fire no warning, and the G2 renewal handling SHALL apply.
7. THE credential expiry warning policy SHALL be monotonic: for a fixed Credential_Issue, a threshold that is due at one time SHALL remain due at every later time.
8. THE credential expiry warning policy SHALL be a pure function of the issue time, the expiry time, the thresholds, the already fired set and the current time.
9. THE Publishing_System SHALL validate `SocialPublishing:Live:MetaTokenWarningDays` at startup as distinct whole numbers of days from 1 to 60, and SHALL fail startup with a message that names the option when it is invalid.

### Requirement 27: Reuse of G2 and simple routine publishing

**User Story:** As the Owner, I want everyday content creation and scheduling to stay as simple as G2 made it, and I want one-time verification and administration kept apart, so that the safety machinery does not slow down normal work.

#### Acceptance Criteria

1. THE Publishing_System SHALL leave the G2 approval panel of the Planner unchanged by G3: G3 SHALL add no field, button, acknowledgement or step to it.
2. THE Publishing_System SHALL present the authorization console, preconditions, evidence, rollout controls, drills and the Test_Post_Ledger only on the Live_Verification_Page, which is Owner-only and separate from the Planner.
3. THE Publishing_System SHALL reuse the G2 PublishingAuditService for audit entries, evidence records and call attempts, the G2 Approval_Snapshot as the only content approval, the G2 status machine, retry policy, Reconciler, redactor, Scheduler and Publisher, and the G2 Owner-only API conventions, and SHALL NOT add a second audit store or a second approval concept.
4. THE Publishing_System SHALL add only these stores in G3: authorizations with their call budgets, platform modes, rollout decisions and defects, preconditions, the Test_Post_Ledger and credential warning notices.
5. WHILE the Rollout_Stage is S4Steady, THE Publishing_System SHALL publish an approved scheduled post under the G2 approval alone, with no Owner_Authorization, no Post_Authorization and no additional approval step.
6. THE Publishing_System SHALL show the design which G2 facilities G3 reuses and which components are new (design section "Reuse of G2 and new components").

## Preconditions checklist

The Owner confirms each item, with the date, before S1Verification. The Publishing_System stores the confirmation (Requirement 6).

| # | Item | Source |
|---|---|---|
| P1 | G2 increments A to F merged; fake-based unit, property, SQL and component tests pass | G2 tasks 1 to 6 |
| P2 | G2 task 7.1 (real adapters against canned responses) outcome recorded | G2 task 7.1 |
| P3 | G2 task 7.2 key recovery rehearsal recorded with a successful result | G2 task 7.2, G2 Requirement 4.10 |
| P4 | G2 task 7.3 certificate confirmed and first real token storage authorized; production backup destination configured with the daily change check; Recovery_Credential held separately | G2 task 7.3, G2 Requirements 4.15, 4.21 |
| P5 | G2 task 7.4 Page discovery outcome recorded, or configured Page ID route accepted with cause unconfirmed | G2 task 7.4, G1 F1, Q1 |
| P6 | G2 task 7.5 diagnostic run recorded | G2 task 7.5 |
| P7 | G2 task 7.6 token exchange and read access recorded, with the observed token lifetime or "documented only" | G2 task 7.6, G1 F5, Q8 |
| P8 | G2 task 7.7 delivery route exposed, rate limited, 404 while publishing is disabled | G2 task 7.7, G1 I3 |
| P9 | Owner confirmations recorded: Instagram account type, Page Publishing Authorization, Page two-factor | G2 Requirement 20, G1 I6, Q3, Q4, F6 |
| P10 | Meta_App recorded in Development mode; `LiveModeApproved` is false | G2 Requirement 1.2 |
| P11 | Database backup taken; migration `AddSocialPublishingLive` applied on the Owner's instruction | G3 Requirement 6.9 |
| P12 | Test images created and listed; Test_Label set | G3 Requirement 7 |
| P13 | Owner decisions D1 to D8 (2026-12-13) copied into the evidence document; open items O1 to O3 acknowledged | G3 Requirement 6.8 |
| P14 | Runbooks reviewed by the Owner | G3 Requirement 20.7 |
| P15 | Instant-disable and fallback drill recorded | G3 Requirement 19.1 |
| P16 | The Owner is available (same day, awake and able to act) for each live activity | Risk register |
| P17 | Separate Facebook test Page created and configured (and, if the Owner chooses, a separate Instagram professional test account), recorded before the first live task; nothing is created before integration testing begins | G3 Requirement 6.12, Owner decision D1 |

## Owner decisions

Recorded 2026-12-13. Each decision is in force and is carried into the requirements named in the last column. The Owner copies them into `docs/social-publishing-g3-evidence.md` under checklist item P13.

| # | Decision | Owner's decision (2026-12-13) | Carried into |
|---|---|---|---|
| D1 | Test accounts | Use a separate Facebook test Page and, preferably, a separate professional Instagram test account. Creating and configuring them is deferred until integration testing is ready, and is a precondition of the first live task. Nothing is created now. | 6.12, 7.4, 7.5, 7.6, P17 |
| D2 | Approval | Every controlled test and every supervised post needs explicit Owner approval. For normal steady-state operation the existing immutable in-application approval workflow (G2 ApprovalService) is sufficient for ordinary scheduled publishing. G3 adds no redundant approval step and no second approval system in steady state. | 7.1, 13.3, 25.1, 25.8, 25.10, 27.5 |
| D3 | Live mode | Stay in Development mode until visibility testing is complete. Any Live-mode change needs a separate Owner approval and is executed manually by the Owner. | 12.4, 12.5, 12.8, 23.4 |
| D4 | Progression | Before progressing beyond a platform's supervised stage, require seven days and at least three clean supervised posts on that platform. | 4.5, 4.6, 4.13, 17.5, 17.8 |
| D5 | Token warnings | Warn for the Meta token at 30, 7 and 1 day, deduplicated per threshold per credential per issue, with the short-lifetime rule of Requirement 26. Certificate warnings stay at 60, 30 and 7 days and are separate. | 18.2, 18.3, 26.1 to 26.9 |
| D6 | Unpublished-post probe | Do not implement one. No requirement or task for it exists. | 23.8 |
| D7 | Authorization validity | Authorization validity never exceeds 240 minutes. Activities may require shorter windows. The 240 minutes is a constant in code, and configuration can only lower it. | 2.2, 2.10, 2.11, 25.2 |
| D8 | Instagram cleanup | Instagram test cleanup stays manual unless official documentation and a verification establish a supported delete operation. | 14.4 |

## Open items

These are the only items still open. None blocks the specification.

| # | Item | When it is decided | Default until then |
|---|---|---|---|
| O1 | Whether the Owner creates the separate Instagram test account (D1 says "preferably"). If not, the Instagram Controlled_Test runs on the real account. | At checklist item P17 | The Owner records the reason and accepts the exposure under Requirement 7.6 before task 4.11 |
| O2 | Whether to stay in Development mode with a limited audience or to approve Live mode, after visibility testing (D3). | After the visibility result in task 4.14 | Stay in Development mode, `LiveModeApproved` false |
| O3 | Whether to accept the proposed `SocialPublishing:FacebookLimits` values from the format probes. | After task 4.10 | The G2 values stay unchanged |

## Risk register

| # | Risk | Likelihood | Impact | Mitigation | Owner |
|---|---|---|---|---|---|
| K1 | Account restriction or spam detection after test posts or bursts of API activity | Low | High | Use a test Page first, label tests, keep to the catalogue's call counts, space activities by hours, stop all publishing on any Meta warning and do not retry, keep the manual export path | Owner |
| K2 | Accidental public post (a test or an unapproved post reaches followers) | Medium | High | Emergency_Shutdown rule, ControlledTestOnly mode, Test_Label rule, authorization bound to the approval's content hash, test Page first, cleanup by the Cleanup_Deadline, Kill_Switch | Owner |
| K3 | Token leakage through logs, evidence, a document or a screenshot | Low | High | Redactor and Evidence_Redactor with allowlists, no raw responses stored, tokens only in the vault, Runbook for a suspected leak, reset the app secret and revoke access | Owner |
| K4 | Rate limits or quota exhaustion (container limit 400, call-volume limits, publishing limit 100 or 50) | Low | Medium | Read `content_publishing_limit` before each container, back off on rate-limit responses, no hard-coded figure, catalogue call counts | Owner |
| K5 | Meta API version change or deprecation (Graph v27.0 observed) | Medium | Medium | Version in `GraphApiVersion`, route policy isolation, re-read documentation before each stage, canned-response adapter tests refreshed when the version changes | Owner |
| K6 | Meta app review or Live-mode requirements appear when Live mode is needed | Medium | Medium | Documentation re-read task before the decision, Owner decides, manual export remains | Owner |
| K7 | Test content cannot be deleted through the API (Instagram) | Medium | Medium | Manual deletion Runbook, Cleanup_State ManualDeletionRecorded, run Instagram tests on a test account when D1 allows | Owner |
| K8 | Duplicate post after a timeout | Low | High | G2 Outcome_Unknown rules, Reconciliation_Rehearsal, Runbook, the Owner reviews before any repeat | Owner |
| K9 | The Page token route does not work for the configured Page, which blocks Facebook | Medium | High | Requirement 8, configured Page ID route, G2 NeedsAttention state, manual export | Owner |
| K10 | The Owner is unavailable during a supervised post or a cleanup | Medium | Medium | Preconditions item P16, schedule activities when the Owner is available, kill switch and Held jobs make waiting safe | Owner |
| K11 | A public delivery route is abused | Low | Medium | G2 time-limited unguessable URLs, rate limit, 404 when disabled, expose only during activities that need it when the Owner chooses | Owner |
| K12 | Key recovery fails when needed | Low | High | G2 rehearsal result as a prerequisite (P3), dedicated backup, Recovery_Credential held separately | Owner |
| K13 | Scheduler publishes late or twice after a restart | Low | High | G2 lease and fencing, Late_Start_Tolerance, supervised posts, Observation_Window | Owner |
| K14 | The Owner's Business Suite or Meta account is locked by a security check during the activities | Low | Medium | Do the preparation in advance, keep the manual export path, record the event | Owner |
| K15 | A content-creating call is already in flight when the Kill_Switch is pressed, so the post may still appear | Low | Medium | The call is not cancelled or guessed: it follows the G2 PublishingOutcomeUnknown and reconciliation rules; the mode is re-read immediately before every content-creating call; the Runbook covers an accidental post | Owner |

## G1 and G2 condition traceability

| Condition | Resolved by | Requirement |
|---|---|---|
| F1, Q1 Page token route and empty `me/accounts` | Read-only baseline, outcome record | 8.1 to 8.5 |
| F2, I7, Q2, Q13 Visibility and Live mode | Controlled tests, visibility check, Owner decision | 12.1 to 12.8 |
| F3, Q7 Permissions beyond the MVP | Not requested in G3; ads permissions only under Requirement 9 | 9.3 to 9.5, 23.3 |
| F4, Q10 Facebook photo constraints | Controlled uploads on the Test_Target | 11.1 to 11.6 |
| F5, I9, Q8 Token renewal and lifetime | G2 task 7.6 outcome as precondition; monitoring and warnings | 6.3, 18.2, 18.3, 26.1 to 26.9 |
| F6, I9, Q4 Page Publishing Authorization and two-factor | Owner confirmations as precondition; runbook; failure message observed | 6.5, 20.1, 20.3 |
| I1, Q11 Publishing limit | Read-only baseline and Instagram test post | 16.1 to 16.5 |
| I2 Instagram image preparation | Exercised by the Instagram Controlled_Test | 13.2, 13.3 |
| I3 Public image URL | Exercised by the Instagram container test and post | 10.1, 13.3 |
| I4, Q9 Scheduling confirmed | Supervised_Posts through the application scheduler | 17.1 to 17.4 |
| I5, Q5 Token type accepted for publishing | Instagram container test and controlled post | 9.1, 9.2, 9.6, 9.7 |
| I6, Q3 Business versus Creator | Owner confirmation as precondition | 6.5 |
| I8, Q6 `ads_management`, `ads_read` | Container test evidence | 9.3 to 9.5 |
| I10, Q12 Page link and final Instagram route | Baseline and Instagram tests | 8.5, 9.6 |
| Q14 Production token store | G2 task 7.3 as precondition | 6.4 |
| Duplicate-post risk, reconciliation | Reconciliation_Rehearsal before cleanup | 15.1 to 15.8 |
| Controlled test per content type | Controlled test posts | 13.1 to 13.8 |
