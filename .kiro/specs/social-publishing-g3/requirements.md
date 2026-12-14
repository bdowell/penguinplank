# Requirements Document

## Dependency on G1 and G2

This document builds on `docs/meta-publishing-eligibility.md` (G1, Owner decision of 2026-12-13: Go with conditions for both platforms) and on `.kiro/specs/social-publishing-g2` (G2). G2 builds every publishing capability against fakes and isolates the real-Meta work in its Owner-gated group 7 (tasks 7.1 to 7.7). G3 starts only after G2 increments A to F are merged and verified on fakes and the outcomes of G2 tasks 7.1 to 7.7 are recorded (see Requirement 6). Condition identifiers F1 to F6, I1 to I10 and Q1 to Q14 are the identifiers in the G1 section "Conditions carried into G2/G3". The G1 results block of 2026-12-13 remains the only evidence gathered against the real accounts so far.

No requirement in this document is a live Meta call, and no task that implements it makes one. Every live step is a separate Owner-gated task (Requirement 1).

## Introduction

Phase G3 of the master spec (`Steering/Penguin-Plank-Kiro-Spec.md`, Phase G and R15) reads: "Implement platform-specific publishing, partial-success reporting and safe retry/reconciliation." G2 supplies the publishing pipeline and proves it on fakes. G3 is the phase in which real publishing to the Owner's Facebook Page and Instagram professional account actually happens, safely and under Owner control.

G3 has six parts:

1. A decision and verification stage that resolves the unresolved G1 and G2 conditions through explicit, Owner-authorized controlled tests.
2. Controlled test posts per content type (Facebook single photo, Instagram single photo), each approved by the Owner before it runs, with a cleanup plan.
3. A staged rollout with per-platform kill switches, a supervised first real scheduled post, monitoring and rollback to the Planner's manual export path at any time.
4. Operational readiness: runbooks, audit evidence review and a retention check.
5. Validation of partial-success reporting and safe retry under production conditions.
6. Exit criteria for marking G3 complete, and a statement of what stays with G4.

G3 adds a small amount of code, all testable against fakes: an authorization gate for live calls, per-platform publishing modes and kill switches, a rollout stage policy and an evidence recorder. Everything else is documentation, runbooks and Owner-gated verification.

Hard constraints that apply to every requirement below:

- No live call happens without a recorded, in-scope, unexpired Owner authorization, except the standing publish-path calls that Requirement 1 allows after a recorded rollout decision.
- Live mode stays disabled until the Owner explicitly approves it, and the system contains no code path that changes the Meta app mode.
- Tasks that are not marked Owner-gated make no Meta call, create no post, upload no media and request no permission.
- No token, app secret, authorization code or Delivery_URL token appears in code, tests, documents, logs or evidence.
- The Planner's manual export path stays available at every stage.

## Glossary

- **Publishing_System**: The G2 subsystem that prepares, approves, schedules and publishes planner drafts, extended by G3.
- **Owner**: The authenticated user holding the Owner role. The only role allowed to use the Publishing_System.
- **Planner**: The merged Social Content Planner and its manual export path.
- **Platform**: Facebook or Instagram.
- **Live_Call**: Any network call to a Meta host, including read-only calls and calls that delete content.
- **Live_Activity**: A named, Owner-approvable unit of live work, such as the read-only baseline or the Instagram container test. Each Live_Activity has one entry in the Live_Activity_Catalogue and one Owner-gated task.
- **Live_Activity_Catalogue**: The versioned list of Live_Activities. Each entry names its identifier, its purpose, its allowed calls (HTTP method, endpoint template, resource scope and maximum count per call), the data it touches, the evidence it records and its abort and cleanup path.
- **Allowed_Call**: One entry in a Live_Activity's allowed-call list.
- **Owner_Authorization**: The written Owner approval of one Live_Activity, recorded as an Authorization_Record in the Audit_Log and in `docs/social-publishing-g3-evidence.md` before any call of that activity.
- **Authorization_Record**: The stored form of an Owner_Authorization: activity identifier, Allowed_Call list with counts, target designation, bound approval and content hash where a post is involved, validity start, validity end, the document reference and the state (Active, Consumed, Expired or Revoked).
- **Authorization_Gate**: The pure policy and the Live_Call_Guard that decide whether one Live_Call may proceed.
- **Live_Call_Guard**: The component, placed in the HTTP pipeline of every real Meta adapter, that asks the Authorization_Gate for a decision before a request leaves the process and records the outcome.
- **Standing_Call**: A Live_Call on the publish path that G2 defines for normal operation (quota read, container creation, container status read, container publish, Facebook photo publish, reconciliation read, token validity read) and that the Standing_Call_Catalogue lists. A call that deletes content is never a Standing_Call.
- **Platform_Mode**: The per-platform publishing mode: Off, ControlledTestOnly or Enabled. The default is Off.
- **Mode_Ceiling**: The maximum Platform_Mode set in host configuration (`SocialPublishing:Facebook:MaximumMode`, `SocialPublishing:Instagram:MaximumMode`). The default is Off.
- **Runtime_Mode**: The Platform_Mode the Owner has set at run time through the Owner-only route. The Runtime_Mode can be lowered at any time and is raised only by an Owner action that carries an authorization reference.
- **Effective_Mode**: The lower of the Mode_Ceiling and the Runtime_Mode, and Off while `SocialPublishing:PublishingEnabled` is false.
- **Kill_Switch**: The Owner-only action that sets a Platform's Runtime_Mode to Off immediately, or sets both Platforms to Off. The Live_Call_Guard reads it before every request, with no caching.
- **Controlled_Test**: A post or container created only to verify behavior, flagged as a Controlled_Test on its approval, labelled with the Test_Label and covered by a Live_Activity authorization.
- **Test_Label**: The configured caption prefix (`SocialPublishing:Live:TestLabel`, default `[TEST - please ignore]`) that every Controlled_Test caption starts with.
- **Test_Target**: The Facebook Page and, where the Owner chooses one, the Instagram professional account that the Owner designates for a Controlled_Test. The designation is recorded in the Authorization_Record and may be a separate test Page or the Owner's real accounts.
- **Rollout_Stage**: One of S0Off, S1Verification, S2FacebookSupervised, S3InstagramSupervised and S4Steady.
- **Rollout_Decision**: The Owner's recorded decision to move to a Rollout_Stage, with the authorization reference, the date and the evidence that satisfies the stage's entry conditions.
- **Supervised_Post**: A real scheduled post that the Owner watches while it publishes, with the Kill_Switch reachable, during S2FacebookSupervised or S3InstagramSupervised.
- **Observation_Window**: The number of days (`SocialPublishing:Live:ObservationWindowDays`, default 7, range 1 to 60) a stage must run with zero unresolved defects before the next stage.
- **Evidence_Record**: The redacted, allowlisted record of one Live_Activity: calls made (method, endpoint template, status class, Meta error code and subcode numbers), observed answers to named questions, cleanup status and the Owner reviewer.
- **Evidence_Redactor**: The pure function that builds an Evidence_Record from raw results by copying only allowlisted fields and removing tokens, secrets, identifiers, usernames, URLs and long opaque strings.
- **Test_Post_Ledger**: The list of every Controlled_Test remote object (container, Facebook post, Instagram media) with its creation time, owner of cleanup and cleanup state.
- **Cleanup_State**: One of NotRequired, Pending, Deleted, ManualDeletionRecorded or Failed.
- **Outcome_Unknown**: The G2 Publish_Status PublishingOutcomeUnknown.
- **Visibility_Status**: One of unknown, role-users-only or public, as defined by G2 Requirement 21.
- **Reconciliation_Rehearsal**: A read-only run of the G2 Reconciler against a real post that the Owner published in a Controlled_Test.
- **Monitoring_Panel**: The Owner-only screen section that shows quota, token and certificate expiry warnings, recent failures, Outcome_Unknown jobs and unresolved failures older than the attention period.
- **Runbook**: A procedure document in `docs/social-publishing-runbooks.md` that the Owner can follow without a developer.
- **Exit_Criteria**: The list in Requirement 22 that must all be true before G3 is marked complete.
- **Meta_App**: The Meta developer app "Penguin Plank Social Planner", in Development mode.

## Requirements

### Requirement 1: No live call without a recorded Owner authorization

**User Story:** As the Owner, I want every real call to Meta to be covered by an approval I recorded in advance, so that nothing touches my accounts that I did not approve.

#### Acceptance Criteria

1. WHEN a real Meta adapter is about to send a request, THE Live_Call_Guard SHALL ask the Authorization_Gate for a decision before the request leaves the process.
2. THE Authorization_Gate SHALL allow a Live_Call only when at least one of the following is true: (a) an Authorization_Record in state Active covers the exact call, meaning its method, endpoint template, resource scope and remaining count, and the current time is inside its validity period; or (b) the call is a Standing_Call, the Effective_Mode of the target Platform permits it under Requirement 3, and a Rollout_Decision with an authorization reference exists for the current Rollout_Stage.
3. THE Authorization_Gate SHALL allow a call that deletes content, a call that requests a permission, a token exchange and any call that is not in the Live_Activity_Catalogue only under criterion 1.2(a).
4. IF the Authorization_Gate denies a call, THEN THE Live_Call_Guard SHALL send no request, SHALL return a Result failure with the error code LiveAuthorizationRequired, and SHALL write an Audit_Log entry that names the denied call template and the reason, without any token or identifier.
5. WHEN a call under criterion 1.2(a) is sent, THE Live_Call_Guard SHALL decrement the remaining count of the matching Allowed_Call in the same committed write that records the attempt, and SHALL set the Authorization_Record to Consumed when every Allowed_Call count is zero.
6. WHEN an Authorization_Record is Expired, Consumed or Revoked, THE Authorization_Gate SHALL deny every call under criterion 1.2(a) for that record.
7. THE Authorization_Gate SHALL be a pure function of the call description, the Authorization_Records, the Effective_Modes, the Rollout_Decisions and the current time supplied by TimeProvider.
8. WHILE `SocialPublishing:PublishingEnabled` is false and the call is not under an Active Authorization_Record, THE Authorization_Gate SHALL deny the call.
9. THE Publishing_System SHALL register no real Meta adapter in the default composition, and the default registration SHALL fail closed without a Live_Call, as G2 Requirement 23.8 states.
10. THE Authorization_Gate SHALL be tested with fake HTTP handlers that fail the test when any real host is contacted.

### Requirement 2: Owner authorization records

**User Story:** As the Owner, I want to give each live activity a written, time-limited authorization that lists exactly what may be called, so that I know the limits before anything runs.

#### Acceptance Criteria

1. WHEN the Owner records an Owner_Authorization, THE Publishing_System SHALL require the activity identifier from the Live_Activity_Catalogue, the Allowed_Call list taken from that catalogue entry, the Test_Target designation where a post is involved, a validity end, and a document reference to the entry in `docs/social-publishing-g3-evidence.md` that contains the written authorization.
2. THE Publishing_System SHALL reject an Authorization_Record whose validity period is longer than `SocialPublishing:Live:AuthorizationMaxMinutes` (default 240, range 15 to 1440).
3. THE Publishing_System SHALL reject an Authorization_Record that lists a call or a count outside the catalogue entry for its activity.
4. WHERE an activity involves a Controlled_Test post, THE Publishing_System SHALL bind the Authorization_Record to one approval identifier and the content hash of that approval's Approval_Snapshot, and SHALL deny the call when the snapshot hash differs.
5. WHEN the Owner records an Owner_Authorization, THE Publishing_System SHALL write an Audit_Log entry with the actor, the time, the activity identifier, the document reference and the Allowed_Call list.
6. WHEN the Owner revokes an Authorization_Record, THE Publishing_System SHALL set it to Revoked at once and SHALL write an Audit_Log entry.
7. THE Publishing_System SHALL expose the authorization routes only to the Owner, and every route SHALL carry an explicit actor context and respond 401 to an anonymous caller and 403 to Staff.
8. THE Publishing_System SHALL NOT allow an agent, a script or a background service to create an Authorization_Record, and SHALL accept one only through the Owner-only route with the Owner's authenticated session.
9. THE Publishing_System SHALL record in each Authorization_Record the abort and cleanup path of its activity, copied from the catalogue entry.

### Requirement 3: Per-platform publishing modes and kill switches

**User Story:** As the Owner, I want to switch each platform on, to test-only, or off independently and instantly, so that a problem on one platform never forces me to stop the other and I can stop everything in one action.

#### Acceptance Criteria

1. THE Publishing_System SHALL default the Mode_Ceiling and the Runtime_Mode of each Platform to Off.
2. THE Publishing_System SHALL compute the Effective_Mode of a Platform as the lower of its Mode_Ceiling and its Runtime_Mode, ordered Off, ControlledTestOnly, Enabled, and SHALL compute it as Off while `SocialPublishing:PublishingEnabled` is false.
3. WHILE the Effective_Mode of a Platform is Off, THE Publisher SHALL make no Live_Call for that Platform other than under an Active Authorization_Record, and THE Scheduler SHALL set each unpublished Publish_Job for that Platform to Held with the hold reason PlatformDisabled.
4. WHILE the Effective_Mode of a Platform is ControlledTestOnly, THE Publisher SHALL run only Publish_Jobs whose approval is flagged as a Controlled_Test, and SHALL set every other job for that Platform to Held with the hold reason PlatformDisabled.
5. WHEN the Owner activates the Kill_Switch for one Platform, THE Publishing_System SHALL set that Platform's Runtime_Mode to Off in a committed write that takes effect for the next request of any worker, and SHALL write an Audit_Log entry.
6. WHEN the Owner activates the Kill_Switch for all Platforms, THE Publishing_System SHALL set both Runtime_Modes to Off in one committed write.
7. THE Live_Call_Guard SHALL read the Runtime_Mode before every request and SHALL NOT cache it.
8. WHEN a Kill_Switch is activated while a Publish_Job holds a Lease, THE Publisher SHALL make no further content-creating call for that job, SHALL leave an already started publish call to complete under the G2 outcome rules, and SHALL record the job as Outcome_Unknown or Held according to the G2 status machine.
9. THE Publishing_System SHALL raise a Runtime_Mode only through an Owner-only route that requires an authorization reference, SHALL reject a Runtime_Mode above the Mode_Ceiling, and SHALL write an Audit_Log entry.
10. WHEN the Runtime_Mode of a Platform returns to Enabled, THE Publishing_System SHALL leave every Held job Held until the Owner resumes it individually, as G2 Requirement 5.6 states.
11. THE Kill_Switch SHALL be reachable from the Planner page and the connection page within one action, and SHALL NOT require a deployment or a restart.
12. THE Publishing_System SHALL validate the options `SocialPublishing:Facebook:MaximumMode` and `SocialPublishing:Instagram:MaximumMode` at startup and SHALL fail startup with a message that names the option when a value is not Off, ControlledTestOnly or Enabled.

### Requirement 4: Staged rollout

**User Story:** As the Owner, I want real publishing to start with Facebook under supervision, then Instagram, then normal scheduling, so that each step proves itself before the next.

#### Acceptance Criteria

1. THE Publishing_System SHALL define the Rollout_Stages S0Off, S1Verification, S2FacebookSupervised, S3InstagramSupervised and S4Steady, and SHALL start in S0Off.
2. THE Rollout_Controller SHALL allow a move to the next stage only when the Owner records a Rollout_Decision that names the evidence satisfying the entry conditions of that stage.
3. THE Rollout_Controller SHALL require for S1Verification: the preconditions checklist of Requirement 6 signed by the Owner, and the instant-disable and fallback drill of Requirement 19.1 recorded.
4. THE Rollout_Controller SHALL require for S2FacebookSupervised: the Facebook Controlled_Tests of Requirement 13 passed, the cleanup of those tests recorded, the Visibility_Status recorded, and the Facebook Page token route resolved as Requirement 8 states.
5. THE Rollout_Controller SHALL require for S3InstagramSupervised: the Instagram Controlled_Test of Requirement 13 passed, the Instagram publishing-token compatibility recorded as Requirement 9 states, at least one Supervised_Post published on Facebook, and the Observation_Window of S2FacebookSupervised elapsed with zero unresolved defects.
6. THE Rollout_Controller SHALL require for S4Steady: at least one Supervised_Post published on Instagram, the end-to-end partial-success validation of Requirement 21 recorded, the Observation_Window of S3InstagramSupervised elapsed with zero unresolved defects, and the Owner's written decision that scheduling for normal use may start.
7. THE Rollout_Controller SHALL allow a move to any lower stage, including S0Off, at any time without an evidence condition, and SHALL write an Audit_Log entry.
8. THE Rollout_Controller SHALL NOT skip a stage when moving up.
9. WHILE the Rollout_Stage is S0Off or S1Verification, THE Publishing_System SHALL treat the Effective_Mode of both Platforms as not higher than ControlledTestOnly.
10. WHILE the Rollout_Stage is S2FacebookSupervised, THE Publishing_System SHALL treat the Effective_Mode of Instagram as not higher than ControlledTestOnly.
11. THE Rollout_Controller SHALL be a pure function of the current stage, the requested stage, the recorded evidence flags and the Observation_Window dates, and SHALL receive the current time from TimeProvider.
12. THE Publishing_System SHALL show the current Rollout_Stage, the evidence for it and the next stage's unmet entry conditions on the connection page.

### Requirement 5: Evidence recording without secrets

**User Story:** As the Owner, I want each live step to leave a record I can review later, with nothing in it that could be misused, so that the decisions rest on evidence.

#### Acceptance Criteria

1. WHEN a Live_Activity ends, THE Evidence_Recorder SHALL produce one Evidence_Record that holds the activity identifier, the authorization reference, the start and end times, each call made as a method, an endpoint template with placeholders instead of identifiers, a status class and Meta error code and subcode numbers, the observed answers to the questions named by the catalogue entry, the cleanup state and the Owner reviewer.
2. THE Evidence_Redactor SHALL build each Evidence_Record by copying only allowlisted fields, so that a field that is not on the allowlist cannot appear in the record.
3. THE Evidence_Redactor SHALL remove from every free-text field every value that matches a bearer token, an `access_token`, `input_token`, `fb_exchange_token` or `client_secret` pair, an authorization code, a string that starts with `EAA` or `IG` followed by 20 or more characters, a Delivery_URL token, a long opaque string, a numeric Page, Instagram or app identifier, a username and a full URL.
4. THE Evidence_Recorder SHALL store each Evidence_Record in the Audit_Log and SHALL format it as a dated run block that the Owner pastes into `docs/social-publishing-g3-evidence.md` and, where the activity answers a G1 condition, into `docs/meta-publishing-eligibility.md`.
5. THE Publishing_System SHALL NOT write to a repository file from server code.
6. THE Publishing_System SHALL NOT persist a raw Meta response as evidence, and SHALL persist only the mapped fields of the Evidence_Record.
7. WHEN the Owner reviews an Evidence_Record, THE Publishing_System SHALL record the review date and reviewer in the Audit_Log, and an Evidence_Record that has not been reviewed SHALL block the Rollout_Decision that depends on it.
8. THE Evidence_Redactor SHALL be tested with planted tokens, identifiers, usernames and URLs in every free-text field, and the formatted run block and the stored record SHALL contain none of them.

### Requirement 6: Preconditions checklist

**User Story:** As the Owner, I want a checklist of what must be true before any live verification starts, so that no live step runs on an unfinished foundation.

#### Acceptance Criteria

1. THE Publishing_System SHALL present the preconditions checklist of this document on the connection page and SHALL record the Owner's confirmation of each item with its date.
2. WHILE any preconditions item is unconfirmed, THE Rollout_Controller SHALL deny the move to S1Verification and THE Authorization_Gate SHALL deny the creation of any Authorization_Record other than for the activities that the checklist itself requires (the preconditions sign-off and the drill).
3. THE checklist SHALL require that G2 increments A to F are merged and verified with the fake-based tests passing, and that the outcome of each of G2 tasks 7.1 to 7.7 is recorded as done, not needed or blocked with a reason.
4. THE checklist SHALL require that the key recovery rehearsal of G2 task 7.2 has a recorded successful result, and that the production backup destination for the Key_Recovery_Set is configured with the daily change check.
5. THE checklist SHALL require the Owner confirmations of G2 Requirement 20 (Instagram account type, Page Publishing Authorization, Page two-factor status) to be recorded.
6. THE checklist SHALL require that the Page discovery outcome of G2 task 7.4 is recorded, or that the Owner has accepted the configured Page ID route and recorded that the cause of the empty `me/accounts` result stays unconfirmed.
7. THE checklist SHALL require that the delivery route of G2 task 7.7 is exposed with rate limiting and returns 404 while publishing is disabled.
8. THE checklist SHALL require the Owner's recorded decisions listed under "Remaining decisions requiring Owner input" for the Test_Target, the approver of each post, the Live-mode approach and the Observation_Window.
9. THE checklist SHALL require that a current database backup exists and that the migration `AddSocialPublishingLive` is applied only after that backup, on the Owner's instruction.
10. THE checklist SHALL require that the Meta_App is recorded as in Development mode and that no code path changes that mode.
11. THE Publishing_System SHALL treat a G2 task 7 outcome recorded as blocked as a stop condition for every G3 activity that depends on it, and SHALL name the dependent activities.

### Requirement 7: Controlled test content and targets

**User Story:** As the Owner, I want test posts to be obviously tests and to go only where I chose, so that a test never confuses followers or touches the wrong account.

#### Acceptance Criteria

1. THE Publishing_System SHALL accept an approval as a Controlled_Test only when the caption starts with the Test_Label, the Owner marks the approval as a Controlled_Test, and the image is on the Owner-approved list of test images.
2. THE Controlled_Test_Content_Policy SHALL reject a Controlled_Test caption that contains a link, a mention, a hashtag, a product claim, a price, a customer name or contact data.
3. THE Publishing_System SHALL use only images created for testing, which carry no customer data, no personal data and no product claim, and SHALL record each test image's SHA-256, width, height and size in the Evidence_Record.
4. THE Publishing_System SHALL record the Test_Target designation in the Authorization_Record and SHALL deny a Live_Call whose Page identifier or Instagram account identifier differs from the designated target, without writing either identifier to a log.
5. WHERE the Owner designates a separate test Page for Facebook, THE Publishing_System SHALL use the configured `SocialPublishing:FacebookPageId` of that Page for the duration of the activity and SHALL record the change in the Audit_Log.
6. THE Publishing_System SHALL NOT run a Controlled_Test on a real Page or account while a Test_Target that the Owner designated for that activity is available, unless the Owner records the reason.
7. THE Publishing_System SHALL record for every Controlled_Test the planned deletion time and the person responsible for cleanup before the first call of the activity.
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
4. WHERE the Visibility_Status is role-users-only, THE Publishing_System SHALL present the Owner with the choice of staying in Development mode with a limited audience or approving Live mode, and SHALL record the Owner's decision.
5. WHERE the Owner approves Live mode, THE Publishing_System SHALL record the Owner's written approval, SHALL leave the mode change to the Owner in the Meta dashboard, and SHALL make no call that changes the app mode.
6. WHERE the Owner has switched the Meta_App to Live mode, THE Publishing_System SHALL require a post-switch visibility confirmation test under a new authorization before the Rollout_Controller allows S2FacebookSupervised.
7. THE Publishing_System SHALL re-read Meta's current requirements for switching to Live mode and for any review, under the documentation re-read task, before the Owner decides, and SHALL record the read date and the source pages.
8. THE Publishing_System SHALL keep `SocialPublishing:LiveModeApproved` false until the Owner records approval, and SHALL contain no automatic switch to Live mode.

### Requirement 13: Controlled test posts per content type

**User Story:** As the Owner, I want one approved test post per content type before that type is enabled, so that I see the real behavior before any customer-facing post.

#### Acceptance Criteria

1. THE Publishing_System SHALL enable no content type on a Platform without a recorded, Owner-approved Controlled_Test of that content type on that Platform whose outcome is Passed.
2. THE Publishing_System SHALL run one Controlled_Test for Facebook single photo and one for Instagram single photo, and SHALL run no Reel, carousel, video or Story test.
3. WHEN the Owner approves a Controlled_Test, THE Publishing_System SHALL use the normal G2 approval, preparation, scheduling and publishing pipeline, so that the test exercises the production path, with the approval flagged as a Controlled_Test.
4. WHEN a Controlled_Test post publishes, THE Publishing_System SHALL read the post back, under the authorization, and SHALL record whether the remote object exists, whether its caption matches the snapshot caption hash, and whether its image checksum matches where Meta exposes it.
5. WHEN the Instagram Controlled_Test publishes, THE Publishing_System SHALL read `content_publishing_limit` before and after and SHALL record the change in `quota_usage`.
6. THE Publishing_System SHALL record a Controlled_Test outcome as Passed, Failed or Aborted, with the reason for a Failed or Aborted outcome, and SHALL NOT repeat a failed content-creating call within the same authorization except as the G2 retry rules allow.
7. IF a Controlled_Test ends as Outcome_Unknown, THEN THE Publishing_System SHALL run the G2 Reconciler under the same authorization's read calls and SHALL record whether reconciliation found the post.
8. THE Publishing_System SHALL show the Controlled_Test outcomes on the connection page and SHALL use them for the Rollout_Controller entry conditions.

### Requirement 14: Cleanup and deletion of test content

**User Story:** As the Owner, I want every test post removed promptly and verifiably, so that test content does not stay on my accounts.

#### Acceptance Criteria

1. THE Publishing_System SHALL add every container, Facebook post and Instagram media object created by a Controlled_Test to the Test_Post_Ledger with Cleanup_State Pending.
2. THE Publishing_System SHALL verify, in the documentation re-read task and before any test post, which delete endpoints Meta documents for a Facebook Page post and for an Instagram media object and which granted permissions they need, and SHALL record the result.
3. WHERE a documented delete endpoint exists and its permission is already granted, THE Publishing_System SHALL include the delete call in the Allowed_Call list of the activity, so that the cleanup call is itself covered by the Owner_Authorization.
4. WHERE no delete endpoint is documented or granted for a content type, THE Publishing_System SHALL record the cleanup as manual, SHALL name the Owner steps in the Runbook, and SHALL set the Cleanup_State to ManualDeletionRecorded only when the Owner records the deletion with the time.
5. WHEN a Controlled_Test ends, whether Passed, Failed or Aborted, THE Publishing_System SHALL start cleanup within `SocialPublishing:Live:TestCleanupMinutes` (default 15, range 1 to 120).
6. WHEN a delete call is made, THE Publishing_System SHALL read the object back under the same authorization and SHALL set the Cleanup_State to Deleted only when the read shows the object is gone.
7. IF a delete call fails, THEN THE Publishing_System SHALL set the Cleanup_State to Failed, SHALL show the Owner the manual steps, and SHALL block the next Live_Activity until the Owner records a resolution.
8. THE Publishing_System SHALL block the Rollout_Decision to the next stage while any Test_Post_Ledger entry has Cleanup_State Pending or Failed.
9. THE Publishing_System SHALL NOT delete any object that is not in the Test_Post_Ledger, and SHALL deny a delete call whose object identifier is not a ledger entry bound to the authorization.

### Requirement 15: Reconciliation feasibility on real data (G1 duplicate-post risk)

**User Story:** As the Owner, I want to know whether a post whose confirmation was lost can be found again on the real platform, so that a timeout after success is resolved without a second post.

#### Acceptance Criteria

1. WHEN a Controlled_Test post exists, THE Publishing_System SHALL run a Reconciliation_Rehearsal under a read-only authorization: it SHALL seed a test job in Outcome_Unknown with the remote identifier withheld, run the Reconciler with the caption fingerprint and a time window around the attempt, and record whether the Reconciler found exactly one match.
2. THE Publishing_System SHALL record, per Platform, the reconciliation method as Confirmed or Unresolved: the container status and recent media read for Instagram, and the recent posts read for Facebook.
3. THE Publishing_System SHALL record the smallest time window and the caption fingerprint form that produced exactly one match, and the delay between publishing and the post appearing in the recent-posts or recent-media read.
4. IF the rehearsal finds no match, more than one match or a read error, THEN THE Publishing_System SHALL record the method as Unresolved for that Platform and SHALL keep the G2 behavior that requires Owner review instead of an automated match.
5. THE Publishing_System SHALL NOT induce a real timeout after success, and SHALL NOT publish a second post to test reconciliation.
6. WHEN a Platform's reconciliation method is recorded Unresolved, THE Rollout_Controller SHALL still allow the stage, and the Runbook SHALL name the manual resolution for Outcome_Unknown on that Platform.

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

1. WHEN the Owner authorizes the first real Facebook scheduled post, THE Publishing_System SHALL require the post to be approved through the normal G2 pipeline with a planned time that the Owner chose, a Rollout_Stage of S2FacebookSupervised, and a Facebook Effective_Mode of Enabled.
2. WHEN the Owner authorizes the first real Instagram scheduled post, THE Publishing_System SHALL require the same conditions with a Rollout_Stage of S3InstagramSupervised and an Instagram Effective_Mode of Enabled.
3. THE Publishing_System SHALL show the Owner, before a Supervised_Post's planned time, the approved caption, the prepared image checksum, the planned time in the Scheduling_Zone, the Kill_Switch and the manual export path on one screen.
4. WHEN a Supervised_Post publishes, THE Publishing_System SHALL read the remote post back under the Standing_Call rules and SHALL record in the Evidence_Record that exactly one remote object exists for the Destination, with its status, and SHALL record the delay between the planned time and the publish time.
5. THE Publishing_System SHALL require at least `SocialPublishing:Live:SupervisedPostsRequired` (default 3, range 1 to 10) Supervised_Posts that ended Published without a defect on a Platform before the Rollout_Controller allows S4Steady for that Platform.
6. WHEN a defect occurs during a Supervised_Post, THE Owner SHALL be able to activate the Kill_Switch, and THE Publishing_System SHALL record the defect with its category and SHALL reset the Observation_Window of that stage.
7. THE Publishing_System SHALL define a defect as any of: a duplicate post, a post at a time other than the planned time beyond the Late_Start_Tolerance, a post whose content differs from the snapshot, an Outcome_Unknown that Reconciliation could not resolve, a token or permission failure that the connection screen did not surface, or a Kill_Switch that did not stop the next call.
8. THE Observation_Window of a stage SHALL end only when the number of days has elapsed and the Owner has reviewed the Monitoring_Panel and the Audit_Log for the period and recorded the review.

### Requirement 18: Monitoring

**User Story:** As the Owner, I want one place that shows what needs my attention, so that a failing publish or an expiring token never goes unnoticed.

#### Acceptance Criteria

1. THE Monitoring_Panel SHALL show for each Platform: the Effective_Mode, the Connection_State, the token expiry date and warning, the last quota read, the count of Held jobs with their hold reasons, the count of Failed jobs, and the count of Outcome_Unknown jobs with the age of the oldest.
2. WHEN the Data_Protection_Certificate is within 60 days, 30 days or 7 days of its expiry date, THE Monitoring_Panel SHALL show a warning for the nearest threshold crossed, using the G2 Token_Monitor thresholds.
3. WHEN a Meta token is within the configured warning window of its expiry date, THE Monitoring_Panel SHALL show a warning that names the Platform and the expiry date, using the G2 warning option.
4. WHEN a Publish_Job has stayed Failed and unresolved for longer than `SocialPublishing:UnresolvedFailureAttentionDays`, THE Monitoring_Panel SHALL show the job with its age, as G2 Requirement 28.10 states.
5. WHEN a Publish_Job is Outcome_Unknown, THE Monitoring_Panel SHALL show it at the top of the panel with the Runbook action for that Platform until the Owner resolves it.
6. WHEN a Publish_Job becomes Failed, Held or Outcome_Unknown, or a Kill_Switch is activated, THE Publishing_System SHALL show a banner on every Owner page until the Owner acknowledges it.
7. THE Monitoring_Panel SHALL show the Rollout_Stage and the Observation_Window end date.
8. THE Monitoring_Panel SHALL make no Live_Call when it loads, and SHALL read only stored state.
9. WHERE the Owner configures a notification address, THE Publishing_System SHALL send a notification for each event in criterion 18.6, and SHALL leave notification delivery out of scope when no address is configured.

### Requirement 19: Rollback to the manual fallback and instant disable

**User Story:** As the Owner, I want to stop real publishing at any moment and keep posting by hand, so that a problem never leaves me without a way to market.

#### Acceptance Criteria

1. WHEN the Owner starts the drill, THE Publishing_System SHALL support an instant-disable and fallback drill before S1Verification: with a scheduled job held in a test configuration and no live call made, the Owner activates the Kill_Switch, confirms the job becomes Held with the hold reason PlatformDisabled, and confirms that the Planner's caption copy, photo download and Business Suite link still work.
2. WHEN the Kill_Switch is activated, THE Web client SHALL show the manual export path and the manual status controls for every affected Destination, as G2 Requirement 19 states.
3. THE Runbook SHALL describe three ways to disable publishing, in this order of speed: the Kill_Switch on the connection page, setting `SocialPublishing:PublishingEnabled` to false in host configuration and restarting, and disconnecting the Meta connection.
4. WHEN the Owner moves the Rollout_Stage to a lower stage, THE Publishing_System SHALL set the Runtime_Modes that the lower stage does not permit to Off and SHALL leave every approval and snapshot unchanged.
5. THE Publishing_System SHALL keep every unpublished job Held, not dropped, after a rollback, and SHALL require the Owner to resume or cancel each job.
6. WHILE the Rollout_Stage is S0Off, THE Publishing_System SHALL behave as the Planner alone for every Destination.

### Requirement 20: Operational readiness

**User Story:** As the Owner, I want written procedures and a review of what the system recorded, so that I can operate publishing without a developer.

#### Acceptance Criteria

1. THE Publishing_System SHALL have a Runbook for each of: reconnecting after token expiry, token expiry and renewal, resolving an Outcome_Unknown job per Platform, key recovery from the Key_Recovery_Set, incident response, disabling publishing instantly, resolving a Page Publishing Authorization or two-factor failure, manual deletion of a test or erroneous post, and switching the Page ID between a test Page and the real Page.
2. THE Runbook for key recovery SHALL reference the recorded result of the G2 rehearsal (task 7.2) and SHALL be marked not ready for production while that result is missing.
3. THE Runbook for incident response SHALL include steps for a suspected token leak (activate the Kill_Switch, disconnect, revoke the app's access in Meta, reset the app secret, reconnect, review the Audit_Log), an accidental public post (delete it, activate the Kill_Switch for that Platform, record the event), an account restriction notice from Meta (stop all publishing, do not retry, contact Meta support, use the manual export path), and a duplicate post.
4. WHEN the Owner reviews the audit evidence, THE Publishing_System SHALL support a review of every Owner_Authorization, Rollout_Decision, Controlled_Test and cleanup record, and SHALL record the review date in the Audit_Log.
5. THE Publishing_System SHALL verify before G3 completion that audit entries are retained indefinitely by default, that no purge removes an audit entry, an Evidence_Record or the Publishing_Evidence, and that the prepared-image purge still keeps the evidence unchanged, as G2 Requirement 28 states.
6. THE Publishing_System SHALL record in the Runbook the Owner's contact steps for Meta support and the location of the app dashboard without any credential.
7. THE Runbook SHALL be reviewed by the Owner, and the review date SHALL be recorded before S1Verification.

### Requirement 21: Partial success and safe retry in production conditions

**User Story:** As the Owner, I want proof, on the real platforms, that one platform's failure never causes a second post on the other, so that I can trust two-destination approvals.

#### Acceptance Criteria

1. THE Publishing_System SHALL validate, in one supervised two-destination approval, that each Destination's outcome is recorded separately and that no combined success is shown.
2. WHEN the Owner activates the Instagram Kill_Switch after the Facebook Destination has published and before the Instagram Destination's planned time, THE Publishing_System SHALL show Facebook as Published and Instagram as Held with the hold reason PlatformDisabled, and SHALL make no second Facebook publish call.
3. WHEN the Owner then resumes the Instagram job after restoring the Instagram Runtime_Mode, THE Publishing_System SHALL publish Instagram once and SHALL make no Facebook call.
4. THE Publishing_System SHALL read both remote objects back under the Standing_Call rules and SHALL record that exactly one Facebook post and exactly one Instagram media object exist for the approval.
5. THE Publishing_System SHALL NOT repeat a Facebook publish because the Instagram Destination failed, was held or is Outcome_Unknown, and SHALL NOT repeat an Instagram publish because the Facebook Destination failed, was held or is Outcome_Unknown, in production conditions as in G2 Requirement 17.16.
6. THE Publishing_System SHALL NOT induce a Meta failure, a forged timeout or a rejected request on a real platform to test retry, and SHALL use the Kill_Switch and the G2 fake-based tests for failure paths.
7. WHEN a real Outcome_Unknown occurs after the first Supervised_Post, THE Publishing_System SHALL follow the Runbook for that Platform, and the Owner SHALL record the outcome and the Reconciliation result in the Evidence_Record.
8. WHEN a real Publish_Job fails with a permanent platform error, THE Publishing_System SHALL show the redacted Meta error and the manual export path, as G2 Requirement 15.7 states, and the Owner SHALL record whether the message was actionable.

### Requirement 22: Exit criteria and the G4 boundary

**User Story:** As the Owner, I want a clear list that decides when G3 is complete, so that I can mark it done on evidence.

#### Acceptance Criteria

1. THE Publishing_System SHALL treat G3 as complete only when every Exit_Criteria item is recorded as met by the Owner: the preconditions checklist signed; every Live_Activity of the catalogue either run with a reviewed Evidence_Record or recorded as not needed with a reason; the Facebook and Instagram Controlled_Tests Passed; the Test_Post_Ledger with no entry Pending or Failed; the Page token route and the Instagram publishing-token compatibility recorded; the Visibility_Status recorded and the Live-mode decision recorded; the observed quota recorded; the reconciliation method recorded per Platform; at least `SocialPublishing:Live:SupervisedPostsRequired` Supervised_Posts per Platform ended Published without a defect; the two-destination partial-success validation recorded; the Observation_Windows of S2FacebookSupervised and S3InstagramSupervised elapsed with no open defect; every Runbook reviewed; the audit evidence review recorded; the retention check recorded; and the rollback drill recorded.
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

### Requirement 24: Testability and boundaries

**User Story:** As a developer, I want the G3 code testable without Meta, so that it is built and verified before any live step.

#### Acceptance Criteria

1. THE Publishing_System SHALL implement the Authorization_Gate, the Platform_Mode evaluation, the Rollout_Controller, the Controlled_Test_Content_Policy and the Evidence_Redactor as pure functions in Domain, with no dependency on EF Core, ASP.NET Core, HTTP or the clock.
2. THE Publishing_System SHALL define the authorization store, the Runtime_Mode store, the Test_Post_Ledger store and the evidence store as narrow ports in Application with in-memory fakes in the test project.
3. THE Publishing_System SHALL receive the clock through TimeProvider and generated identifiers through the identifier generator.
4. THE Publishing_System SHALL return expected business failures as typed Result values with error codes, and SHALL append the error code `LiveAuthorizationRequired = 38` to `ErrorCode` without renumbering, with its API mapping and a pinning test.
5. THE Publishing_System SHALL add the G3 options with validation and the defaults and ranges stated in this document, and SHALL fail startup with a message that names an invalid option.
6. THE Publishing_System SHALL test persistence for authorizations, Runtime_Modes, the Test_Post_Ledger and evidence against real SQL Server with the real migration.
7. THE Publishing_System SHALL pass a CancellationToken through every I/O-capable method.
8. THE Publishing_System SHALL perform no Live_Call in any automated test.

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
| P13 | Owner decisions recorded: Test_Target, approver of each post, Live-mode approach, Observation_Window | Remaining decisions below |
| P14 | Runbooks reviewed by the Owner | G3 Requirement 20.7 |
| P15 | Instant-disable and fallback drill recorded | G3 Requirement 19.1 |
| P16 | The Owner is available (same day, awake and able to act) for each live activity | Risk register |

## Remaining decisions requiring Owner input

Each decision has a recommendation. The Owner records the choice in `docs/social-publishing-g3-evidence.md` before the checklist item P13 is confirmed.

| # | Decision | Recommendation | Why |
|---|---|---|---|
| D1 | Test Page versus live Page for Controlled_Tests | Use a separate unpublished test Facebook Page for the Facebook Controlled_Tests and the format probes, with `SocialPublishing:FacebookPageId` pointed at it for those activities. For Instagram, use a second test professional account linked to the test Page if the Owner is willing to create one. If not, run the Instagram Controlled_Test on the real account with the Test_Label, off-peak, with a deletion plan, and accept the exposure risk. Run the first real Supervised_Posts on the real accounts. | A test Page has no followers, so a mistaken public post reaches nobody. Instagram professional accounts cannot be private, so a labelled post on the real account is public if the app is Live. Dev-mode visibility is an app-level behavior, so the result from a test Page applies to the real Page. |
| D2 | Who approves each post | The Owner approves every Controlled_Test and every Supervised_Post, in writing, through the Owner authorization route and the normal approval flow. Staff cannot approve. No standing approval for classes of post until S4Steady. | The system has one Owner role, and the approval is the control. A standing approval would remove the control during the period when the system is least proven. |
| D3 | Live-mode approach | Stay in Development mode through the controlled tests. If a non-role observer cannot see the test post, decide then, after the documentation re-read, whether to switch to Live mode. The Owner performs the switch in the Meta dashboard. Run the post-switch confirmation test before S2FacebookSupervised. Keep `LiveModeApproved` false until then. | Meta states that development-mode data is visible only to role users. The system must not guess. Switching is hard to reverse in effect (public visibility) and may bring review requirements that the re-read will state. |
| D4 | Observation window before enabling normal scheduling | 7 days after the first Supervised_Post on each Platform, at least 3 Supervised_Posts per Platform, and zero unresolved defects. The Owner may shorten the window by recording the reason. | Seven days covers a weekly posting cycle and one scheduler restart or deployment. |
| D5 | Token warning thresholds | Keep the G2 single token warning window (7 days) and add 30 days for the Meta token, since the long-lived user token lasts about 60 days. Keep 60, 30 and 7 days for the Data Protection certificate as G2 Requirement 4.18 states. | A 60-day token warned at 60 days would warn from the day it is issued. |
| D6 | Facebook probes with an unpublished post parameter | Do not add an unpublished-post parameter to the Facebook adapter for G3. Use the test Page instead. | G2 Requirement 24.5 reserves no scheduling or draft parameter, and an extra parameter adds code that real posts would never use. |
| D7 | Authorization validity | 240 minutes by default (`AuthorizationMaxMinutes`), shorter for single calls. | A live activity takes minutes. A long window increases the chance that the authorization is used for something else. |
| D8 | Instagram test post cleanup | Plan for manual deletion in the Instagram app unless the documentation re-read finds a supported delete endpoint within the granted permissions. | G1 does not establish an Instagram media delete endpoint, and the plan must not depend on one. |

## Risk register

| # | Risk | Likelihood | Impact | Mitigation | Owner |
|---|---|---|---|---|---|
| K1 | Account restriction or spam detection after test posts or bursts of API activity | Low | High | Use a test Page first, label tests, keep to the catalogue's call counts, space activities by hours, stop all publishing on any Meta warning and do not retry, keep the manual export path | Owner |
| K2 | Accidental public post (a test or an unapproved post reaches followers) | Medium | High | ControlledTestOnly mode, Test_Label rule, authorization bound to the approval's content hash, test Page first, immediate cleanup within `TestCleanupMinutes`, Kill_Switch | Owner |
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

## G1 and G2 condition traceability

| Condition | Resolved by | Requirement |
|---|---|---|
| F1, Q1 Page token route and empty `me/accounts` | Read-only baseline, outcome record | 8.1 to 8.5 |
| F2, I7, Q2, Q13 Visibility and Live mode | Controlled tests, visibility check, Owner decision | 12.1 to 12.8 |
| F3, Q7 Permissions beyond the MVP | Not requested in G3; ads permissions only under Requirement 9 | 9.3 to 9.5, 23.3 |
| F4, Q10 Facebook photo constraints | Controlled uploads on the Test_Target | 11.1 to 11.6 |
| F5, I9, Q8 Token renewal and lifetime | G2 task 7.6 outcome as precondition; monitoring | 6.3, 18.2, 18.3 |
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
| Duplicate-post risk, reconciliation | Reconciliation_Rehearsal | 15.1 to 15.6 |
| Controlled test per content type | Controlled test posts | 13.1 to 13.8 |
