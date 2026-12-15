# Requirements Document

## Dependency on G1

This document's inputs include `docs/meta-publishing-eligibility.md`, which is authored on branch `docs/g1-meta-publishing-eligibility` (PR #58) and has not yet merged. The branch for this document, `docs/g2-social-publishing-spec`, is based on `docs/g1-meta-publishing-eligibility`. G1 (PR #58) must merge before this G2 branch merges. Until then, every G1 finding, condition and open item cited below (F1 to F6, I1 to I10, Q1 to Q14) is sourced from the unmerged G1 branch and may still change through G1's own review. No requirement in this document authorizes a live Meta call, token generation, extra permission request, upload, test post, scheduling call, Live-mode change or production publishing; see the Hard constraints below.

## Introduction

Phase G2 of the master spec (`Steering/Penguin-Plank-Kiro-Spec.md`, R15) prepares Owner-approved direct publishing of Social Content Planner drafts to Penguin Plank's own Facebook Page and Instagram professional account. G2 is the design and implementation plan for the preparation work: Meta connection and token handling, Page discovery, approved-media preparation and hosting, immutable approval snapshots, application-side scheduling, publish execution against a platform boundary, failure recovery, duplicate-post prevention, audit history and the server-side eligibility diagnostic.

The inputs are the approved G1 findings and decision record in `docs/meta-publishing-eligibility.md` (Owner decision of 2026-12-13: Go with conditions for both platforms), the merged Social Content Planner (`docs/social-content-planner.md`, `.kiro/specs/social-content-planner`) and the coding standards in `.kiro/steering/coding-standards.md`.

Initial MVP scope:

- Facebook single-photo posts with captions.
- Instagram single-photo posts with captions.
- Application-side scheduling.
- The planner's manual export fallback, which stays unchanged.

Future features that are NOT MVP prerequisites: Reels, carousels, video, Stories, engagement management (comments, reactions) and ads access.

Hard constraints that apply to every requirement below:

- Production publishing and Live mode are DISABLED by default. Enabling either needs explicit Owner approval.
- G2 implementation tasks make no live Meta API call, test post, upload or scheduling call. Each needs a separate, explicit Owner authorization recorded outside the code.
- Every external call sits behind a narrow interface with a fake, so all G2 behavior is testable without Meta.
- Real-Meta adapters are separate Owner-gated tasks. Everything else proceeds entirely against fakes.
- Access is Owner-only on the server, like the planner.

## Glossary

- **Publishing_System**: The G2 subsystem of Penguin Plank (Domain, Application, Infrastructure, API and Web code) that prepares, approves, schedules and publishes planner drafts.
- **Owner**: The authenticated user holding the Owner role. The only role allowed to use the Publishing_System.
- **Staff**: An authenticated user without the Owner role.
- **Planner**: The merged Social Content Planner and its manual export path.
- **Draft**: A planner draft (`SocialDraft`) with captions, ordered photos and per-channel status.
- **Platform**: Facebook or Instagram.
- **Destination**: One Platform within one approval. An approval has one or two Destinations.
- **Meta_Gateway**: The set of narrow interfaces through which the Publishing_System calls Meta (connection, Page discovery, token inspection, Facebook publish and read, Instagram container, publish, status and limit reads).
- **Fake_Gateway**: A test double implementing the Meta_Gateway interfaces. No network access.
- **Live_Call**: Any network call to a Meta host, including read-only calls.
- **Owner_Authorization**: A separate, explicit Owner approval for one named Live_Call activity, recorded in the Audit_Log with its date and scope.
- **Publishing_Enabled**: The configuration option `SocialPublishing:PublishingEnabled`. Default false.
- **Live_Mode_Acknowledged**: The configuration option `SocialPublishing:LiveModeApproved`. Default false. Records that the Owner approved switching the Meta_App to Live mode.
- **Meta_App**: The Meta developer app "Penguin Plank Social Planner", in Development mode.
- **Connect_Flow**: The Owner-only server-side flow that performs Meta login, permission approval and token exchange.
- **Connection**: The stored record of the Meta authorization: route, token metadata, expiry, state and configured Page and Instagram account.
- **Connection_State**: One of NotConnected, Active, NeedsRenewal, NeedsAttention.
- **Token_Vault**: The component that stores token ciphertext and returns tokens only to server-side callers inside the Infrastructure boundary.
- **Token_Monitor**: The component that evaluates token expiry and raises the NeedsRenewal state and the advance warning.
- **Page_Resolver**: The component that finds the Facebook Page access token for the configured Page ID and verifies the Page tasks.
- **Diagnostic**: The server-side eligibility diagnostic designed in G1.
- **Redactor**: The pure function that removes token-like and credential values from text before logging, display or exception messages.
- **Media_Preparer**: The component that produces the prepared image for each Destination from an approved Draft photo.
- **Prepared_Image**: A stored, immutable image produced by the Media_Preparer for one Destination.
- **Media_Delivery**: The component that serves a Prepared_Image to Meta through a Delivery_URL.
- **Delivery_URL**: A time-limited, unguessable public URL that serves exactly one Prepared_Image.
- **Approval_Service**: The Application use case that validates a Draft and creates, invalidates and withdraws approvals.
- **Approval_Snapshot**: The immutable, per-Destination record of exactly what will be published: caption, Prepared_Image reference and checksum, Platform, planned time and related source.
- **Approval_State**: One of Pending, Approved, Invalidated, Withdrawn.
- **Publish_Job**: The record that drives one Destination's schedule and publish attempts.
- **Publish_Status**: One of Scheduled, Preparing, Publishing, Published, Failed, PublishingOutcomeUnknown, Held, Cancelled. PublishingOutcomeUnknown is the status used, consistently, for the case where Meta may have published successfully but the application did not receive confirmation before the call ended (for example, a timeout).
- **Scheduler**: The server-side component that starts a Publish_Job at its planned time and survives restart.
- **Publisher**: The Application use case that executes one Publish_Job against the Meta_Gateway.
- **Reconciler**: The Application use case that reads remote state to decide whether an uncertain publish already happened.
- **Quota_Reader**: The component that reads the live publishing limit from the Platform.
- **Audit_Log**: The append-only history of approvals, invalidations, schedule changes, attempts, outcomes, connection changes and Owner_Authorizations.
- **Result**: The project's typed success or failure return value with an error code.
- **Idempotency_Key**: A caller-supplied key that makes a repeated mutation apply once.
- **Publishing_Outcome_Unknown**: See Publish_Status. Used consistently instead of any earlier "needs reconciliation" name.
- **Scheduling_Zone**: The IANA timezone identifier used to resolve an Owner-entered local planned time to a UTC instant. Default `America/Los_Angeles`; configurable and validated as a real IANA identifier.
- **Late_Start_Tolerance**: The single configured window (`SocialPublishing:LateStartToleranceMinutes`, default 30 minutes) after a job's planned time within which the Scheduler may still start the job automatically. It governs both an ordinary late start and recovery after downtime. Beyond it, the job is Held with the hold reason MissedPost, which the Web client displays as "Needs Owner decision: missed". There is no second grace value.
- **Planned_Instant**: The resolved UTC instant (`PlannedAtUtc`) at which a Destination is meant to publish.
- **Publication_Eligibility**: The pure decision of whether the current time allows a content-publishing call for a Destination: true only when the current time is at or after the Destination's Planned_Instant. It applies to both Platforms.
- **Container_Preparation_Eligibility**: The pure, Instagram-only decision of whether the current time allows creating an Instagram container: true only inside the Container_Preparation_Window before the Planned_Instant. It never implies Publication_Eligibility for either Platform.
- **Container_Preparation_Window**: The configured lead time before the Planned_Instant during which an Instagram container may be created (`SocialPublishing:ContainerLeadMinutes`).
- **Post_Intent**: The Owner-confirmed purpose of an event-related post: Announcement (an upcoming event), HappeningNow (a post made while the event is under way) or Recap (a post after the event). A post with no event relation has no Post_Intent.
- **Event_End_Boundary**: The exclusive UTC instant at which an event ends. It is the event's own end time resolved in the event's timezone; WHERE the event has no end time, it is the next local midnight in the event's timezone after the start (the start of the following local calendar day). The boundary is exclusive: the instant itself is already after the event.
- **Intent_Window**: The set of instants at which a Post_Intent is valid, with these boundary semantics: Announcement is valid for instants strictly before the event start (start exclusive); HappeningNow is valid from the event start inclusive until the Event_End_Boundary exclusive; Recap is valid at or after the Event_End_Boundary (inclusive) with no upper limit.
- **Stale_Content_Policy**: The pure, TimeProvider-driven rule that blocks publishing of an Approved snapshot that is outside its Intent_Window or has become outdated: an Announcement at or after its event start, a HappeningNow post before its event start or at or after the Event_End_Boundary, a Recap before the Event_End_Boundary, or any post whose source availability snapshot has aged past the configured staleness window. A Recap has no automatic expiration after the Event_End_Boundary. A stale snapshot stays blocked until the Owner explicitly re-approves it.
- **Data_Protection_Certificate**: The X.509 certificate, held in a Windows certificate store, that exists only to protect the Data Protection key ring for Meta tokens. It is a different certificate from the HTTPS/TLS certificate.
- **Key_Ring**: The set of encrypted ASP.NET Core Data Protection key files that the Token_Vault uses, held outside the database and outside source control.
- **Key_Recovery_Set**: The pair of the encrypted Key_Ring files and the Data_Protection_Certificate with its private key. Both parts are required to recover stored tokens.
- **Recovery_Credential**: A secret that protects an exported Data_Protection_Certificate, such as the PFX password. The Owner retains it in a password manager that is separate from the backup of the Key_Recovery_Set (Owner decision 9, 2026-12-13).
- **Prepared_Image_Purger**: The component that deletes the stored bytes of a Prepared_Image after its retention period, only when no retained dependency references the image.
- **Publishing_Evidence**: The durable record of what was published: image checksum, dimensions, size in bytes, image MIME type (only `image/jpeg` in the MVP), the publication identifier and the approved content hash. The remote container and post identifiers are retained on the Publish_Attempt records, and the post URL is stored on the Publish_Job as the platform returned it (Owner decision D1, 2026-12-14); it is never assumed reconstructible from the identifier. None of this depends on the Prepared_Image file still existing.
- **Lease**: The time-limited database claim that lets one worker run one Publish_Job.
- **Fencing_Token**: The value, incremented on every claim, that identifies one claim of one Publish_Job together with the attempt id. Every outcome write is checked against it.
- **Image_Remediation**: One of three Owner-chosen ways to resolve an out-of-range source image: interactive crop with preview, padding with an Owner-selected background colour, or replacement of the photograph.

## Requirements

### Requirement 1: Publishing is disabled by default and gated by Owner authorization

**User Story:** As the Owner, I want publishing and Live mode off until I approve them, so that nothing reaches Meta by accident.

#### Acceptance Criteria

1. THE Publishing_System SHALL default Publishing_Enabled to false.
2. THE Publishing_System SHALL default Live_Mode_Acknowledged to false.
3. WHILE Publishing_Enabled is false, THE Publisher SHALL reject every publish request with a Result failure that names the disabled option and SHALL make no Live_Call.
4. WHILE Publishing_Enabled is false, THE Scheduler SHALL leave every Publish_Job unstarted.
5. WHILE Live_Mode_Acknowledged is false, THE Publishing_System SHALL reject any request to enable Publishing_Enabled for a Meta_App that is not recorded as in Development mode, and SHALL contain no code path that changes the Meta_App mode.
6. WHEN the Owner enables Publishing_Enabled, THE Publishing_System SHALL record an Audit_Log entry with the actor, the time and the Owner_Authorization reference.
7. IF an options object has an out-of-range or contradictory value, THEN THE Publishing_System SHALL fail options validation at startup with a message that names the option.
8. THE Publishing_System SHALL NOT perform any Live_Call during the execution of a G2 implementation task that is not marked Owner-gated.
9. WHEN a real-Meta adapter is registered in the composition root, THE Publishing_System SHALL require Publishing_Enabled or an explicit diagnostic switch to be true before the adapter can issue any Live_Call.

### Requirement 2: Owner-only server-side access

**User Story:** As the Owner, I want every publishing capability limited to me, so that Staff cannot connect, approve or publish.

#### Acceptance Criteria

1. WHEN an anonymous caller requests any Publishing_System route, THE API SHALL respond 401.
2. WHEN a Staff user requests any Publishing_System route, THE API SHALL respond 403.
3. THE Publishing_System SHALL pass an explicit actor context to every use case, and every use case SHALL return a Forbidden Result for a non-Owner actor.
4. THE Publishing_System SHALL expose the Connection, Diagnostic, approval, schedule, retry and audit routes only to the Owner.
5. WHEN a mutation request lacks an Idempotency_Key where the route requires one, THE API SHALL reject the request with a validation problem.
6. THE Web client SHALL render publishing screens only inside the Owner-only wrapper and SHALL read and write only through the typed API client.
7. THE Publishing_System SHALL NOT expose any public route other than the Delivery_URL route defined in Requirement 11.

### Requirement 3: Meta app, login route and Owner-only connect flow

**User Story:** As the Owner, I want to connect my Meta account once through a server-side flow, so that the app can act as my Page and Instagram account without me handling tokens.

#### Acceptance Criteria

1. THE Publishing_System SHALL use the Facebook Login route (Instagram API with Facebook Login, host `graph.facebook.com`) as the provisional route and SHALL isolate every route-specific value (host, permission names, token type, renewal call) in a single route policy object.
2. WHERE the Owner selects the Instagram Login route, THE Publishing_System SHALL use a second route policy object without changes to Domain or Application code outside that policy.
3. WHEN the Owner starts the Connect_Flow, THE Connect_Flow SHALL generate a single-use anti-forgery state value bound to the Owner session and SHALL reject a callback whose state is missing, reused, expired or mismatched.
4. WHEN Meta returns an authorization code to the callback, THE Connect_Flow SHALL exchange it server-side for a short-lived token and then for a long-lived token, using the app secret read from server-side configuration.
5. THE Connect_Flow SHALL request only the MVP permission set defined in Requirement 8.
6. THE Publishing_System SHALL keep the app secret and the app ID on the server only, and SHALL NOT send the app secret to any browser or mobile client.
7. IF the Meta callback returns an error or the granted permission set lacks a required MVP permission, THEN THE Connect_Flow SHALL set the Connection_State to NeedsAttention and SHALL show the Owner which permission is missing, without displaying a token.
8. WHEN the Connect_Flow completes, THE Connect_Flow SHALL record the granted scopes, the token type, the issue time and the expiry time reported by Meta, and SHALL write an Audit_Log entry.
9. THE Publishing_System SHALL build every Meta request so that no token, authorization code or app secret appears in a URL that is logged, returned, stored or placed in an exception message.
10. WHERE Meta requires a token in a query string, THE Meta_Gateway SHALL make that call server-to-server and SHALL NOT log, store or expose its URL.
11. WHEN the Owner requests disconnect, THE Publishing_System SHALL delete the stored token ciphertext, set the Connection_State to NotConnected, mark every unpublished Publish_Job Held and write an Audit_Log entry.
12. THE Publishing_System SHALL record the Business versus Creator account type as an Owner-entered value and SHALL NOT infer it from the API. (G1 I6, Q3)
13. THE Publishing_System SHALL keep the Instagram API with Facebook Login route PROVISIONAL, and SHALL NOT record the Instagram route as final until the Page discovery outcome (Requirement 6) and the publishing-token requirements (Requirement 22) are resolved by Owner-authorized evidence. Publishing-token compatibility likewise stays unresolved until separately authorized verification. (Owner decisions 3 and 13, 2026-12-13)

### Requirement 4: Token storage and secrecy

**User Story:** As the Owner, I want tokens encrypted at rest and never leaked, so that a database or log leak does not give anyone access to my Page.

#### Acceptance Criteria

1. THE Token_Vault SHALL store every Meta token as ciphertext produced by ASP.NET Core Data Protection, using an encryption key held outside the database and outside source control.
2. THE Token_Vault SHALL return a plaintext token only to a server-side Infrastructure caller and SHALL NOT include a token in any API response, DTO, log line, exception message, audit entry or URL shown to the user.
3. THE Publishing_System SHALL bind the Token_Vault to an interface so that Application code does not depend on the key-protection mechanism. (G1 Q14)
4. THE Publishing_System SHALL protect the Key_Ring with ASP.NET Core Data Protection `ProtectKeysWithCertificate` using the Data_Protection_Certificate, SHALL NOT protect the Key_Ring with DPAPI, DPAPI-NG or the machine key, and SHALL document the certificate creation, certificate rotation, Key_Ring backup, recovery, host migration and reconnect procedures. (G1 Q14, Owner decision 1, 2026-12-13)
5. THE Publishing_System SHALL NOT store a real Meta token in source control, committed configuration, test fixtures or logs.
6. THE Redactor SHALL remove every value that matches a bearer token, an `access_token`, `input_token`, `fb_exchange_token` or `client_secret` pair, or a long opaque string, from any text passed to a log, an Audit_Log entry or an error response.
7. IF an HTTP client or Meta_Gateway call throws, THEN THE Meta_Gateway SHALL replace the exception with a failure that carries no URL, header or body before the exception leaves the gateway.
8. THE Publishing_System SHALL show at most the last four characters of a token and only where the Owner needs to tell two tokens apart.
9. THE Publishing_System SHALL NOT persist a raw Meta response; the Publishing_System SHALL persist only the mapped fields it needs.
10. THE Publishing_System SHALL require Owner_Authorization before the first real token is stored by a real-Meta adapter, and THE Publishing_System SHALL require that recovery of the Key_Recovery_Set (Requirements 4.19 to 4.21) has been rehearsed and tested on a clean environment using fake credentials, with the result recorded, before that authorization is granted. (G1 Q14, Owner decision 7)
11. THE Token_Vault SHALL restrict file-system access to the persisted key directory to the service account that runs the Publishing_System, using an access control list on that directory.
12. THE Token_Vault SHALL keep the persisted key directory and the Data Protection application name stable across an application restart and a redeploy, so that ciphertext written before a restart remains decryptable after it.
13. IF the key ring is unavailable or a stored ciphertext cannot be decrypted, THEN THE Token_Vault SHALL fail closed: THE Publishing_System SHALL treat the affected Connection as needing reconnect, SHALL NOT fall back to an unencrypted token, and SHALL NOT raise an unhandled exception to the caller.
14. THE Publishing_System SHALL test encryption, decryption, key rotation, restart persistence and missing-key behavior using only fake credentials, and SHALL NOT use a real Meta token in any automated test.
15. THE Publishing_System SHALL state, wherever the key-protection mechanism is documented, that approving this architecture does not by itself authorize storing a real Meta credential; that authorization is Requirement 4.10.
16. THE Publishing_System SHALL use a Data_Protection_Certificate that is dedicated to Data Protection, with an RSA 3072-bit key and a three-year validity period (Owner decision 8, 2026-12-13), and SHALL NOT reuse the HTTPS/TLS certificate, and SHALL read the certificate by the configured thumbprint, store location and store name.
17. THE Publishing_System SHALL restrict private-key access of the Data_Protection_Certificate to the application service identity and to authorized recovery administrators.
18. THE Publishing_System SHALL document the certificate lifecycle: creation, the monitored expiry date, and rotation of the certificate itself. WHEN the Data_Protection_Certificate is within 60 days, 30 days or 7 days of its expiry date, THE Token_Monitor SHALL show the Owner an expiry warning at each of those three thresholds, and the three thresholds replace any single warning threshold (Owner decision 8, 2026-12-13). WHEN the Data_Protection_Certificate is rotated, THE Publishing_System SHALL protect new keys with the new certificate, SHALL keep every previous certificate in the configured previous-certificate list so that `UnprotectKeysWithAnyCertificate` can decrypt older keys, and SHALL retain a previous certificate for as long as existing protected data (a Key_Ring key or a stored token ciphertext) still requires it.
19. THE Publishing_System SHALL require BOTH the encrypted Key_Ring files AND the Data_Protection_Certificate with its private key to recover stored tokens, and SHALL document that neither part alone is sufficient.
20. THE Publishing_System SHALL document a recovery procedure that restores both parts of the Key_Recovery_Set on the target host before the application starts, and SHALL NOT document any recovery step that relies on the Key_Ring alone, on regenerating keys, on DPAPI, or on re-protecting the Key_Ring with the machine key.
21. THE Publishing_System SHALL back up the Key_Recovery_Set (BOTH the Key_Ring files AND the Data_Protection_Certificate with its private key) to a dedicated, encrypted, off-host storage location that is separate from the routine database backup and the routine media backup, SHALL check daily whether the Key_Recovery_Set has changed, SHALL take a backup after every key generation, key rotation and certificate replacement and before every host migration, SHALL require the Owner to retain the Recovery_Credential in a password manager separate from that backup, and SHALL test recovery from that backup on a clean environment using fake credentials. The actual backup destination is a configuration item that the Owner completes before production deployment; it does not block the design. (Owner decision 9, 2026-12-13)
22. IF either part of the Key_Recovery_Set is missing at runtime, THEN THE Token_Vault SHALL fail closed as Requirement 4.13 states, and THE Publishing_System SHALL require the Owner to reconnect only after the recovery procedure has been tried.

### Requirement 5: Token expiry monitoring, renewal and reconnect

**User Story:** As the Owner, I want clear warning before tokens expire and a simple reconnect, so that scheduled posts do not silently fail.

#### Acceptance Criteria

1. THE Token_Monitor SHALL evaluate the Connection_State from the stored expiry time, the current time supplied by TimeProvider, and the last Meta validity result.
2. THE Token_Monitor SHALL evaluate the stored expiry against two separate windows, a warning window and a renewal window, and the Owner has approved keeping them separate. Both windows SHALL be non-negative, and the renewal window SHALL NOT exceed the warning window; the evaluation SHALL reject a pair that breaks either rule (the pair is also validated at startup once the renewal window is an option). The warning window default is 7 days (the existing option `SocialPublishing:TokenWarningDays`, allowed range 1 to 30 days). No renewal-window option exists yet. The proposed renewal window default is 1 day, equal to the smallest of the Meta token warning thresholds of the G3 specification (decision D5: warnings at 30, 7 and 1 day), and it remains a proposal until the options task sets it. Meta documents a long-lived user token lifetime of about 60 days (G1), so the defaults leave a 6-day span between the first warning and the flip to NeedsRenewal. Their effect on publishing eligibility is: (a) WHEN the remaining time to the stored expiry is within the warning window but longer than the renewal window, THE Connection_State SHALL stay Active, publishing SHALL stay allowed, and THE Token_Monitor SHALL show the Owner an advance warning that names the expiry date; (b) WHEN the remaining time is within the renewal window, OR the stored expiry has been reached (the expiry instant itself is expired), OR Meta reported the token invalid, THE Token_Monitor SHALL set the Connection_State to NeedsRenewal, the connection SHALL NOT be publishable, and every unpublished Publish_Job for that Platform SHALL be Held with the hold reason ConnectionNeedsRenewal (Requirement 5.5); (c) WHEN Meta reported no expiry, the Connection_State SHALL be Active unless Meta reported the token invalid.
3. WHEN the stored expiry time has been reached, THE Token_Monitor SHALL set the Connection_State to NeedsRenewal.
4. IF Meta returns an invalid-token response at any time, THEN THE Publisher SHALL set the Connection_State to NeedsRenewal and SHALL stop publishing for that Platform, regardless of the stored expiry.
5. WHILE the Connection_State is NeedsRenewal for a Platform, THE Publishing_System SHALL mark every unpublished Publish_Job for that Platform Held with the hold reason ConnectionNeedsRenewal and SHALL NOT drop it.
6. WHEN the Owner reconnects, THE Publishing_System SHALL re-validate the Connection and SHALL NOT resume any Held Publish_Job until the Owner confirms that job individually.
7. IF a Held Publish_Job's planned time has passed when the Owner confirms, THEN THE Publishing_System SHALL require the Owner to choose a new planned time and a new approval before the job can run.
8. WHERE the Instagram Login route is selected, THE Token_Monitor SHALL schedule a refresh of the long-lived token before its day-60 expiry, no earlier than 24 hours after issue.
9. THE Publishing_System SHALL display the NeedsRenewal state as "Meta connection needs renewal" with the Platform and the Owner action, and SHALL keep the Planner manual export reachable.
10. WHEN Meta reports the stored expiry, THE Publishing_System SHALL treat Meta's data-access expiry and the token expiry as two separate values.
11. THE Publishing_System SHALL record the observed token lifetime from an Owner-authorized exchange, or SHALL mark the lifetime as documented only. (G1 F5, I9, Q8)

### Requirement 6: Facebook Page discovery and Page token acquisition

**User Story:** As the Owner, I want the app to find my Page and a usable Page token even though me/accounts returns nothing, so that Facebook publishing does not depend on an unexplained empty list.

#### Acceptance Criteria

1. THE Publishing_System SHALL read the Facebook Page ID from the validated option `SocialPublishing:FacebookPageId` and SHALL NOT require enumeration of the Owner's Pages to publish.
2. THE Page_Resolver SHALL attempt Page token acquisition through an ordered list of strategies behind one interface, in this priority: (1) `business_management` effect on `me/accounts`, (2) business portfolio `owned_pages` and `client_pages`, (3) direct Page ID lookup and Page token acquisition for the configured Page ID, (4) direct versus portfolio-managed access check, (5) configured Page ID with token and tasks verified before any publish.
3. WHEN a strategy yields a Page access token, THE Page_Resolver SHALL verify that the token's Page tasks include CREATE_CONTENT, MANAGE and MODERATE before the Connection_State can become Active for Facebook.
4. IF the Page tasks cannot be read or lack a required task, THEN THE Page_Resolver SHALL set the Connection_State to NeedsAttention for Facebook and SHALL name the missing task.
5. THE Page_Resolver SHALL report, for each of the five investigation items, one of: done, ruled out, or not run with a reason.
6. THE Publishing_System SHALL record the investigation outcome in a new dated run block in `docs/meta-publishing-eligibility.md` that names the confirmed cause or states that the cause stays unconfirmed. (G1 F1, Q1)
7. IF the cause stays unconfirmed, THEN THE Publishing_System SHALL use a Facebook publishing route that does not need `me/accounts` and SHALL state that route in the design record. (G1 F1)
8. THE Publishing_System SHALL NOT request `business_management` or any other additional permission, and SHALL NOT make any Page discovery Live_Call, without Owner_Authorization.
9. WHEN an Owner-authorized investigation run completes, THE Publishing_System SHALL record the outcome without IDs, tokens or usernames.
10. THE Publishing_System SHALL document whether the Page link affects Instagram publishing on the Facebook Login route and SHALL state the final Instagram route. (G1 I10, Q12)

### Requirement 7: Server-side eligibility diagnostic

**User Story:** As the Owner, I want a server-side diagnostic that reports token facts without anyone pasting a token, so that I can verify the connection safely.

#### Acceptance Criteria

1. THE Diagnostic SHALL be disabled by default, controlled by the option `SocialPublishing:DiagnosticEnabled`.
2. WHILE the Diagnostic is disabled, THE Diagnostic SHALL reject every run request without any Live_Call.
3. WHEN the Owner requests a run, THE Diagnostic SHALL read the token from the Token_Vault or a server-process secret source, and SHALL NOT accept a token as a request parameter, a form field or a command-line argument.
4. THE Diagnostic SHALL call only read-only endpoints: `debug_token` with an app token, `me/permissions`, and a direct Page lookup.
5. THE Diagnostic SHALL return a summary that contains only token type, validity, expiry, scopes, granular scope target counts (a number or "all objects", never IDs), the five Page discovery item statuses and, optionally, the last four token characters.
6. THE Diagnostic SHALL drop every field not on the allowed-field list from the summary, and SHALL keep raw responses in memory only and discard them after the summary is built.
7. IF a Meta call fails during the Diagnostic, THEN THE Diagnostic SHALL return a failure summary that carries no URL, header or body.
8. THE Diagnostic SHALL require Owner_Authorization before its first live run, and SHALL write an Audit_Log entry per run.
9. THE Diagnostic SHALL be tested with fake Meta responses that contain a planted token-like value, and the summary, logs and exception text SHALL NOT contain that value.

### Requirement 8: Least-privilege permissions

**User Story:** As the Owner, I want the app to ask Meta only for the permissions the MVP needs, so that a compromised token can do the least harm.

#### Acceptance Criteria

1. THE Publishing_System SHALL define the MVP permission set as: `pages_manage_posts`, `instagram_basic`, `instagram_content_publish` and `pages_read_engagement`, each marked established-required with a Meta source in the design.
2. THE Publishing_System SHALL NOT include `pages_manage_engagement`, `pages_read_user_engagement`, `publish_video`, `ads_management`, `ads_read` or `business_management` in the MVP permission set. (G1 F3, I8, Q6, Q7)
3. THE Publishing_System SHALL list every other permission as a future feature with its feature name and SHALL NOT request it.
4. THE Publishing_System SHALL record whether `pages_show_list` is needed, based on a documentation re-read of the Page photos reference and the Pages API guides, and SHALL keep it out of the MVP set unless the re-read establishes the need.
5. THE Publishing_System SHALL record whether `ads_management` or `ads_read` is required for a portfolio-held Page role, from a Meta source or an Owner-authorized check, and SHALL keep both as future features if not shown required. (G1 I8)
6. IF the granted scopes include a permission outside the MVP set plus the Owner-approved additions, THEN THE Connect_Flow SHALL show the Owner the extra permission.
7. THE Publishing_System SHALL NOT request any permission without Owner_Authorization.

### Requirement 9: Facebook photo constraints

**User Story:** As the Owner, I want Facebook photo limits known and enforced, so that approved photos do not fail at Meta.

#### Acceptance Criteria

1. THE Publishing_System SHALL record the accepted Facebook photo formats, the size limit, the photos-per-post limit and the fetch conditions for the photo `url` parameter, each with a Meta source, or SHALL mark each as unresolved with the controlled upload that resolves it. (G1 F4, Q10)
2. THE Publishing_System SHALL hold Facebook photo limits in validated options, not in Domain constants.
3. WHEN the Owner approves a Facebook Destination, THE Media_Preparer SHALL reject an image that violates a recorded Facebook limit.
4. WHERE a Facebook limit is marked unresolved, THE Media_Preparer SHALL offer the same Owner-confirmed Instagram-safe JPEG (Requirement 10) for the Facebook Destination and SHALL mark the Destination "Facebook limits unverified" in the approval review.
5. THE Publishing_System SHALL support exactly one photo per Facebook post in the MVP.
6. THE Publishing_System SHALL require Owner_Authorization before any Facebook upload used to resolve an unresolved limit.

### Requirement 10: Instagram image preparation

**User Story:** As the Owner, I want Instagram images converted to a valid JPEG before approval, so that Meta accepts them.

#### Acceptance Criteria

1. WHEN the Owner approves an Instagram Destination, THE Media_Preparer SHALL produce a standard baseline-or-progressive JPEG (not MPO or JPS) from the one photo the Owner chose.
2. THE Media_Preparer SHALL produce a Prepared_Image of at most 8 MB.
3. THE Media_Preparer SHALL produce a Prepared_Image with an aspect ratio between 4:5 and 1.91:1 and a width from 320 to 1440 pixels.
4. IF the chosen source image has an aspect ratio outside 4:5 to 1.91:1, or cannot otherwise be prepared within these limits, THEN THE Media_Preparer SHALL NOT crop, pad or otherwise change the composition automatically, and SHALL offer the Owner exactly these Image_Remediation choices: an interactive crop with a preview, padding with an Owner-selected background colour, or replacement of the photograph.
5. THE Media_Preparer SHALL accept only JPEG, PNG and WebP source images, matching the planner's accepted types, and SHALL verify content by signature, not file name.
6. WHEN the Owner confirms the final result (Requirement 10.11), THE Media_Preparer SHALL store the Prepared_Image with a random storage key and a SHA-256 checksum, separate from the source photo.
7. WHEN the same source photo, the same limits and the same Owner-chosen Image_Remediation parameters are prepared twice, THE Media_Preparer SHALL produce a Prepared_Image with the same dimensions, format and checksum.
8. IF a Draft has more than one photo, THEN THE Approval_Service SHALL require the Owner to choose exactly one photo per Destination for the MVP.
9. THE Media_Preparer SHALL read the source photo only through the planner's photo store and library readers, and SHALL NOT read production attachments, CNC files, SOP files, packing slips or any file outside the Draft's ordered photos.
10. THE Media_Preparer SHALL present the Image_Remediation choices with none pre-selected, SHALL NOT default to crop or to padding, and SHALL produce no output image until the Owner selects a choice and supplies its parameters (crop box or background colour).
11. THE Approval_Service SHALL require the Owner to confirm the final prepared result after viewing its preview, SHALL store a Prepared_Image only after that confirmation, and SHALL bind the confirmed Prepared_Image checksum into the Approval_Snapshot.
12. IF the Owner has not confirmed the final result, THEN THE Approval_Service SHALL reject the approval and THE Publishing_System SHALL keep no Prepared_Image for it.
13. THE Media_Preparer SHALL treat an aspect-preserving downscale to the allowed width and the JPEG re-encode as normalization that does not change composition, SHALL NOT crop or pad automatically, SHALL apply the normalization to the preview the Owner confirms, and SHALL NOT use it to change the aspect ratio. The Owner-approved preview SHALL be the FINAL prepared publication image: the bytes the Owner saw, identified by their SHA-256 checksum, are the bytes bound into the Approval_Snapshot and verified before publication (Requirement 15.1). (Owner decision 12, 2026-12-13)

### Requirement 11: Time-limited public media hosting

**User Story:** As the Owner, I want Meta to fetch only the approved image through a short-lived URL, so that my private files stay private.

#### Acceptance Criteria

1. THE Media_Delivery SHALL serve only a Prepared_Image that belongs to an Approved Approval_Snapshot.
2. THE Media_Delivery SHALL issue a Delivery_URL that contains an unguessable random token of at least 128 bits and that serves exactly one Prepared_Image.
3. THE Media_Delivery SHALL expire a Delivery_URL after a configured window. The default window is 2 hours and the allowed range is 10 minutes to 24 hours.
4. WHEN a Delivery_URL is requested after expiry, after revocation or with an unknown token, THE Media_Delivery SHALL respond 404 with no body that distinguishes the cases.
5. WHEN a Publish_Job reaches Published, Failed, Cancelled or Invalidated, THE Media_Delivery SHALL revoke that job's Delivery_URL.
6. THE Media_Delivery SHALL expose no listing, no directory route and no route to any file other than the single Prepared_Image.
7. THE Media_Delivery SHALL respond with the exact JPEG bytes, `Content-Type: image/jpeg`, `X-Content-Type-Options: nosniff` and `Cache-Control: private, no-store`.
8. THE Media_Delivery SHALL serve no file from the private planner store, no attachment, no CNC file, no SOP document and no packing slip.
9. THE Media_Delivery SHALL be available only for Instagram image delivery in the MVP, and SHALL be unused for Facebook while Facebook publishes by direct upload.
10. WHILE Publishing_Enabled is false, THE Media_Delivery SHALL respond 404 to every request, and exposing the route on the production host SHALL require Owner_Authorization. (G1 I3)
11. THE Media_Delivery SHALL NOT log the Delivery_URL token.
12. THE Publishing_System SHALL rate-limit the Delivery_URL route and SHALL record each served request count without recording the token.

### Requirement 12: Owner-controlled approval and immutable snapshots

**User Story:** As the Owner, I want to approve exactly what will be posted on each platform, so that nothing changes after I approve it.

#### Acceptance Criteria

1. WHEN the Owner approves a Draft for a Destination, THE Approval_Service SHALL create an Approval_Snapshot containing the caption, the Prepared_Image reference and checksum, the Platform, the planned time, the Draft's source reference, the Post_Intent where one applies, and a hash of the contents.
2. THE Approval_Service SHALL create one Approval_Snapshot per Destination, with its own Approval_State.
3. THE Approval_Snapshot SHALL be immutable: THE Publishing_System SHALL expose no operation that changes the content fields of an existing snapshot.
4. WHEN the Owner edits a Draft after approval, THE Publishing_System SHALL leave existing snapshots unchanged and SHALL NOT publish any content that differs from the snapshot.
5. WHILE Publishing_Enabled is false, THE Approval_Service SHALL create each approval with its Publish_Job in the Held status.
6. WHEN the Owner approves, THE Approval_Service SHALL require the planned time to be at least the configured minimum lead time in the future. The default is 15 minutes and the allowed range is 10 minutes to 24 hours.
7. WHEN the Owner approves, THE Approval_Service SHALL show a review that lists the final caption, the Prepared_Image preview, the Platform, the planned time, the Post_Intent, the Draft's current warnings and, where Facebook limits are unverified, the unverified note.
8. IF the Draft has a current warning, THEN THE Approval_Service SHALL require the Owner to acknowledge each warning code before approval, and SHALL record the acknowledged codes in the snapshot.
9. WHEN the Owner withdraws an approval that has not started publishing, THE Approval_Service SHALL set the Approval_State to Withdrawn, cancel its Publish_Job and revoke its Delivery_URL.
10. THE Approval_Service SHALL use optimistic concurrency, and a stale edit SHALL be rejected with a stale-version result.
11. THE Approval_Service SHALL apply an Idempotency_Key so that a repeated approval request creates one snapshot.
12. THE Approval_Snapshot SHALL NOT contain internal order channel, buyer or retailer names, costs, prices, notes, SKUs, quantities or any other field outside the planner's closed public facts.
13. WHEN a Draft is approved for both Platforms, THE Approval_Service SHALL treat the two Destinations as independent approvals.
14. WHEN the Owner approves a Destination, THE Approval_Service SHALL record in the Approval_Snapshot the Image_Remediation kind and parameters the Owner confirmed and the confirmation time.
15. WHEN the Owner approves a Destination, THE Approval_Service SHALL create the Publishing_Evidence record for that Destination, holding the Prepared_Image checksum, width, height, size in bytes and image MIME type. In the MVP the only accepted MIME type is `image/jpeg`; the Publishing_Evidence SHALL reject any other value so that it cannot be recorded. The remote container identifier and the remote post identifier are NOT duplicated in the Publishing_Evidence: they are retained on the Publish_Attempt records (RemoteContainerId and RemotePostId). The post URL is stored on the Publish_Job in a nullable column as the platform returned it, is never assumed reconstructible from the remote post identifier, and is kept independently of Prepared_Image retention (Owner decision D1, 2026-12-14).

### Requirement 13: Approval invalidation

**User Story:** As the Owner, I want an approval to lapse when the facts behind it change, so that I never publish a stale caption.

#### Acceptance Criteria

1. WHEN the Draft's caption, photo set, planned date or channel is edited after approval and before the Publish_Job starts, THE Approval_Service SHALL set the affected Approval_State to Invalidated and SHALL hold its Publish_Job.
2. WHEN the planner's facts comparer reports a stock availability change for an Approved snapshot's source before publish, THE Approval_Service SHALL set that snapshot to Invalidated.
3. WHEN the source event's name, start or end date, hours, timezone, venue or address changes before publish, THE Approval_Service SHALL set that snapshot to Invalidated, detecting the change with the planner's existing `SocialFactsComparer` over the `SocialPublicFacts` saved at approval.
4. WHEN the source product's name, storefront URL or workshop stage changes before publish, THE Approval_Service SHALL set that snapshot to Invalidated.
5. WHEN the source is missing before publish, THE Approval_Service SHALL set that snapshot to Invalidated.
6. THE Publisher SHALL re-evaluate invalidation immediately before every Live_Call that would create content, and SHALL stop with an Invalidated outcome without calling Meta when any trigger applies.
7. WHEN a snapshot is Invalidated, THE Approval_Service SHALL record the trigger code in the Audit_Log and SHALL show it to the Owner.
8. WHEN a snapshot is Invalidated, THE Publishing_System SHALL require a new approval for that Destination and SHALL NOT revive the old snapshot.
9. WHEN a snapshot is already Published, THE Approval_Service SHALL NOT invalidate it, and later edits SHALL create no change to the recorded post.
10. THE Approval_Service SHALL evaluate invalidation as a pure function of the snapshot, the current Draft and the current facts, with the current time supplied by the caller.
11. WHEN the Owner wants a different Post_Intent for an approved Destination, THE Approval_Service SHALL require a new approval, because the Post_Intent is part of the immutable Approval_Snapshot and the Draft's stored fields are not changed.

### Requirement 14: Application-side scheduling

**User Story:** As the Owner, I want to choose a time and have the app publish at that time, so that I do not have to be at the keyboard.

#### Acceptance Criteria

1. THE Publishing_System SHALL schedule Instagram posts application-side: THE Publishing_System SHALL create the Instagram container only inside the Container_Preparation_Window before the Planned_Instant (from the Planned_Instant minus the window, inclusive, up to the Planned_Instant, exclusive), and SHALL NOT create it more than 24 hours before the publish call. The Container_Preparation_Window default is 15 minutes and the allowed range is 5 minutes to 6 hours. Container preparation never publishes (Requirement 26).
2. THE Publishing_System SHALL schedule Facebook posts application-side for G2 and G3, and SHALL NOT include native Facebook scheduling, a scheduled-time parameter or an interface seam for it in the MVP. Native Facebook scheduling is a future enhancement that needs its own specification. (G1 I4, Q9, Owner decision 5, 2026-12-13)
3. THE Scheduler SHALL persist each planned time in the database and SHALL resume pending Publish_Jobs after a process restart without creating a duplicate.
4. WHEN the planned time is reached and the Publish_Job is Scheduled, THE Scheduler SHALL start exactly one Publisher run for that job, even when two scheduler instances poll concurrently.
5. WHEN the Scheduler finds a Scheduled job whose delay past the Planned_Instant exceeds the Late_Start_Tolerance (a delay exactly equal to the Late_Start_Tolerance is within it; one second beyond it is not), whether after process downtime or for any other reason, THE Scheduler SHALL NOT start it, SHALL set it to Held with the hold reason MissedPost, and SHALL tell the Owner. The Late_Start_Tolerance is the single option `SocialPublishing:LateStartToleranceMinutes`; its default is 30 minutes and its allowed range is 0 to 360 minutes. (Owner decision 2, 2026-12-13)
6. WHEN the Owner cancels a Scheduled Publish_Job, THE Scheduler SHALL set it to Cancelled and the Publisher SHALL NOT publish it.
7. WHEN the Owner changes a planned time, THE Approval_Service SHALL create a new Approval_Snapshot because the planned time is part of the snapshot.
8. THE Scheduler SHALL receive the current time only through TimeProvider.
9. WHEN an Instagram container expires or reaches an error state before publish, THE Publisher SHALL discard it and create a new container from the same snapshot, and SHALL request a new Delivery_URL window.
10. THE Scheduler SHALL record scheduling outcomes in the Audit_Log and SHALL make no Live_Call to schedule a post at Meta.

### Requirement 15: Publish execution and per-platform outcome

**User Story:** As the Owner, I want to know exactly what happened on each platform, so that a Facebook success never hides an Instagram failure.

#### Acceptance Criteria

1. WHEN a Publish_Job starts, THE Publisher SHALL load the Approval_Snapshot, verify Approval_State is Approved, verify Publication_Eligibility for a publishing call, verify invalidation and the Stale_Content_Policy, verify that the stored Prepared_Image bytes match the SHA-256 checksum in the Approval_Snapshot (and, IF they do not match, THEN hold the job with the hold reason ImageChecksumMismatch and make no Live_Call), verify the Connection is Active for the Platform, and read the live limit, in that order, before any content-creating call. Instagram container creation is checked for Container_Preparation_Eligibility instead of Publication_Eligibility.
2. WHEN Meta returns a post ID, media ID or container ID, THE Publisher SHALL store it on the Publish_Job in a committed write before any further step.
3. WHEN the publish call succeeds, THE Publisher SHALL record the remote post ID and URL and SHALL set the Publish_Status to Published.
4. THE Publisher SHALL record the outcome of each Destination separately and SHALL NOT report one combined success for an approval with two Destinations.
5. WHEN one Destination fails, THE Publisher SHALL leave the other Destination's outcome unchanged and SHALL NOT roll back a published Destination.
6. WHEN Publishing succeeds, THE Publishing_System SHALL update the Draft's channel status to Published with the post URL through the planner's status policy, and SHALL NOT change the other channel.
7. IF Meta returns a permanent failure, THEN THE Publisher SHALL set the Publish_Status to Failed with a Redactor-processed, actionable message and SHALL keep the manual export option visible.
8. IF Meta reports that Page Publishing Authorization or a two-factor requirement blocks publishing, THEN THE Publisher SHALL show a plain-language message that names the Owner action in the Page settings. (G1 F6)
9. IF the Instagram carousel or Reel content type is requested, THEN THE Publishing_System SHALL reject it as unsupported in the MVP with an actionable message and the manual export option.
10. THE Publisher SHALL perform every Meta call through the Meta_Gateway and SHALL pass a CancellationToken to each call.
11. THE Publisher SHALL show Meta error text to the Owner only after the Redactor has processed it.

### Requirement 16: Live publishing limit

**User Story:** As the Owner, I want the app to respect the actual platform quota, so that it does not rely on Meta's inconsistent documented numbers.

#### Acceptance Criteria

1. WHEN the Publisher is about to create an Instagram container, THE Quota_Reader SHALL read `content_publishing_limit` through the Meta_Gateway. (G1 I1, Q11)
2. THE Publishing_System SHALL NOT hard-code 50 or 100 anywhere in Domain or Application code.
3. WHEN `quota_usage` has reached `quota_total`, THE Publisher SHALL NOT create a container, SHALL set the job to Held and SHALL tell the Owner when the quota window resets.
4. IF the quota read fails, THEN THE Publisher SHALL NOT assume a quota, SHALL set the job to Held, and SHALL show the Redactor-processed failure.
5. WHEN Meta returns a rate-limit response, THE Publisher SHALL back off using the configured retry backoff and SHALL NOT retry in a tight loop.
6. THE Publishing_System SHALL test the quota logic with a fake that returns 50 and a fake that returns 100.

### Requirement 17: Failure recovery, retry and duplicate-post prevention

**User Story:** As the Owner, I want retries that cannot post twice, so that a timeout does not put the same photo on my Page twice, even when Meta actually accepted the post before my application's call timed out.

#### Acceptance Criteria

1. THE Publisher SHALL NOT retry a publish call blindly.
2. THE Publisher SHALL write a durable Publish_Attempt record with the attempt number and start time before making any content-creating call to Meta, so that the attempt is recorded even if the process never receives a response.
3. WHEN a publish call times out, throws, or returns an error after Meta may have accepted it (including the case where Meta published the content successfully but the response never reached the application), THE Publisher SHALL set the Publish_Status to PublishingOutcomeUnknown, not Failed, and SHALL NOT infer success or failure from the absence of a response.
4. WHEN a Publish_Job is PublishingOutcomeUnknown, THE Reconciler SHALL read remote state through the Meta_Gateway before any repeated publish, and SHALL mark each reconciliation method Confirmed or Unresolved against the G1 documentation: for Instagram the container status and the account's recent media filtered by a creation-time window and a caption fingerprint, and for Facebook the Page's recent posts and scheduled posts filtered by the same window and fingerprint. Where G1 does not establish a reconciliation method as feasible, THE Publishing_System SHALL mark it Unresolved in the design and SHALL require Owner review instead of an automated match for that platform.
5. WHEN the Reconciler matches a remote post to the snapshot, THE Reconciler SHALL record its ID and URL and SHALL set the Publish_Status to Published with no second publish call.
6. WHEN the Reconciler finds no matching remote post and the read succeeded, THE Reconciler SHALL allow exactly one automatic repeated publication attempt for that Publish_Job and Destination. After that repeat is authorised, THE Publishing_System SHALL NOT make any further automatic publication attempt for that Publish_Job and Destination, and a later confirmed refusal, rate limit or other failure of the repeat SHALL NOT restore the repeat (see 17.22 to 17.28).
7. IF the Reconciler's read fails or is ambiguous, THEN THE Publishing_System SHALL keep the job PublishingOutcomeUnknown, SHALL return the ReconciliationRequired error code to the Owner, and SHALL require the Owner to review it before any repeated publish.
8. THE Reconciler SHALL match a remote post to a snapshot using the stored remote ID first, and otherwise the caption hash and a time window around the attempt.
9. THE Publisher SHALL execute every publish attempt under an attempt record that stores the attempt number, the start time, the outcome and the stored remote IDs, written durably before the content-creating call per Requirement 17.2.
10. WHEN a container creation fails and no container ID was returned, THE Publisher SHALL treat the retry as safe and SHALL honor the retry backoff and a configured maximum attempt count. The maximum attempt count default is 3 and the allowed range is 1 to 10. THE Publisher SHALL NOT apply this automatic retry to any outcome marked PublishingOutcomeUnknown.
11. WHEN a Publish_Job is already Published, THE Publisher SHALL reject any further publish request for it and SHALL make no Live_Call.
12. THE Publisher SHALL apply an Idempotency_Key to the Owner's manual "retry" and "mark as published" requests so that a repeated request applies once.
13. THE Publishing_System SHALL ensure that two concurrent Publisher runs for one Publish_Job cannot both make a content-creating call, by a database-enforced claim with a lease that expires, so that no two concurrently running Scheduler instances can both claim and run the same job.
14. THE Publishing_System SHALL test retry safety with a fake platform that accepts a post and then times out before the application receives the response, confirming the job becomes PublishingOutcomeUnknown and not Failed, and that reconciliation finds the already-published post without a second publish call.
15. WHEN the Owner chooses "mark as published manually", THE Publishing_System SHALL require an https post URL, SHALL record the manual resolution in the Audit_Log, and SHALL close the job without a Live_Call.
16. THE Publishing_System SHALL treat each Destination's publish attempts, retries and reconciliation as independent per platform: WHEN a Facebook publish attempt has already reached Published, THE Publisher SHALL NOT repeat that Facebook publish because the Instagram Destination for the same approval failed, timed out or is PublishingOutcomeUnknown, and WHEN an Instagram publish attempt has already reached Published, THE Publisher SHALL NOT repeat that Instagram publish because the Facebook Destination failed, timed out or is PublishingOutcomeUnknown.
17. THE Publishing_System SHALL give every claim of a Publish_Job a Fencing_Token and an attempt id, and SHALL accept an outcome write (an attempt outcome, a remote identifier or a status change) only if the presented Fencing_Token and attempt id exactly equal the job's current values AND all four values are initialised (a Fencing_Token greater than 0 and an attempt id that is not Guid.Empty, on both the job's side and the presented side). Matching uninitialised values never authorise an outcome write.
18. WHEN a Lease expires while the original worker is still running, THE Publishing_System SHALL let a second worker take over only through the lease-takeover decision, and the original worker's later outcome write (including one whose values are uninitialised, even where they match the job's) SHALL be rejected as stale and SHALL cause the original worker to stop making further Meta calls.
19. WHEN a Lease expires while an attempt has a publish call (a Facebook photo post or an Instagram container publish) that was started and has no recorded outcome, THE Publishing_System SHALL set that attempt and job to PublishingOutcomeUnknown, SHALL send the job through the Reconciler, and SHALL NOT start a second publish call solely because the Lease expired.
20. WHEN a Lease expires while an attempt has made no publish call, or while only an Instagram container creation call was outstanding, THE Publishing_System SHALL return the job to Scheduled so that a new worker re-checks Publication_Eligibility, invalidation and staleness, and SHALL read the container status before creating another container.
21. WHEN a worker's outcome write is rejected under 17.17 (a stale worker whose Lease was taken over, or a write with uninitialised or non-matching values) and that worker observes a remote identifier, THE Publishing_System SHALL record the identifier in an append-only Audit_Log entry so that the Reconciler can match it, and SHALL NOT change the job's status from that rejected write.
22. THE Publishing_System SHALL distinguish three kinds of attempt in a Publish_Job's history for one Destination: a preparation attempt (no publish call was sent, such as an Instagram container creation, an image fetch or any failure before the call), a publication attempt (a Facebook photo post or an Instagram container publish was sent), and the single automatic repeat that 17.6 authorises after a confirmed no-match reconciliation. Every retry, repeat and reconciliation decision SHALL be made from the full same-Platform attempt history of that one Publish_Job and one Destination, and from no attempt outside that scope, and each attempt record SHALL carry the job identifier and the destination account identifier.
23. WHEN a preparation attempt fails with a confirmed failure before any publish call was sent and no remote post identifier was returned, THE Publisher SHALL retry it with the retry backoff under its own bounded preparation budget (the maximum attempt count of 17.10), and this budget SHALL be independent of the publication budget: preparation retries SHALL NOT consume the publication budget or the single repeat of 17.6.
24. WHEN a sent publish call is confirmed refused (the response proves the platform did not accept it, recorded as a transient failure or rate limit), THE Publisher MAY retry it in place with the retry backoff only while all of the following hold: no attempt in the job and destination history has an unresolved uncertain outcome or a returned remote post identifier, no attempt in that history has the outcome recorded by a successful no-match reconciliation (the repeat is unspent), and the number of publication attempts is below a separately configured maximum publication attempt count. The options layer defines that count (range 1 to 10); the Domain takes it as a parameter.
25. WHEN the repeat of 17.6 was authorised for a Publish_Job and Destination, THE Publishing_System SHALL allow no further automatic publication attempt: a later confirmed refusal or rate limit of the repeat SHALL hold the job with the hold reason RetriesExhausted for the Owner to decide, and a later timeout or other uncertain outcome of the repeat SHALL set the job to PublishingOutcomeUnknown with the Owner required to resolve it (17.7), because the repeat is already spent.
26. WHEN the preparation budget of 17.23 or the publication budget of 17.24 is exhausted by confirmed failures, THE Publishing_System SHALL set the Publish_Job to Held with the hold reason RetriesExhausted, SHALL leave the decision (retry or cancel) to the Owner, and SHALL NOT resume a Held job automatically.
27. THE Publishing_System SHALL record an ambiguous response (a timeout, lost connection or any result after which the platform may have accepted the call) as an uncertain outcome that sets the job to PublishingOutcomeUnknown and decides reconciliation, never a retry. THE Publishing_System SHALL NOT use Lease expiry as a substitute for an ordinary known failure, and SHALL NOT provide any retry transition from PublishingOutcomeUnknown to Scheduled, Preparing or Publishing other than the single no-match repeat of 17.6, which requires the repeat policy to allow it.
28. IF the attempt history supplied to a retry, repeat or reconciliation decision mixes Publish_Jobs, Platforms or Destinations, THEN THE Publishing_System SHALL reject the decision as invalid input instead of filtering the history, and SHALL decide Facebook and Instagram, and separate jobs for the same Platform, independently.

### Requirement 18: Audit history

**User Story:** As the Owner, I want a history of what the system did and why, so that I can trust and diagnose it.

#### Acceptance Criteria

1. THE Audit_Log SHALL record, for each event, the actor (Owner or system), the time, the event type, the affected approval and Publish_Job, and a Redactor-processed detail.
2. THE Audit_Log SHALL record connection events, Owner_Authorizations, flag changes, approvals, invalidations with trigger code, withdrawals, schedule changes, each attempt with its outcome, reconciliation decisions, manual resolutions and diagnostic runs.
3. THE Audit_Log SHALL be append-only: THE Publishing_System SHALL expose no operation that updates or deletes an Audit_Log entry.
4. THE Audit_Log SHALL contain no token, app secret, authorization code or Delivery_URL token.
5. WHEN the Owner opens an approval, THE Web client SHALL show its history in time order.
6. THE Publishing_System SHALL retain redacted Audit_Log entries indefinitely by default and SHALL implement no purge of them in G2. (Owner decision 4, 2026-12-13; Requirement 28.1)

### Requirement 19: Manual fallback

**User Story:** As the Owner, I want to keep posting by hand whenever publishing is off or broken, so that marketing never stops.

#### Acceptance Criteria

1. THE Publishing_System SHALL leave the Planner's copy caption, per-photo download, download-all and Business Suite link unchanged.
2. WHILE Publishing_Enabled is false, THE Web client SHALL show the manual export path and SHALL show the publishing controls as unavailable with the reason.
3. WHILE the Connection_State is NotConnected, NeedsRenewal or NeedsAttention for a Platform, THE Web client SHALL show the manual export path for that Platform.
4. WHEN a Destination is Failed, Held or PublishingOutcomeUnknown, THE Web client SHALL show the manual export path and the manual status controls.
5. THE Publishing_System SHALL keep the Planner's manual status recording working for drafts with no approval.
6. WHEN the Owner records a manual status for a Platform that has an open approval, THE Publishing_System SHALL ask the Owner to withdraw or close the approval first.

### Requirement 20: Owner confirmations of Page prerequisites

**User Story:** As the Owner, I want a checklist of settings only I can confirm, so that publishing does not fail for an account setting.

#### Acceptance Criteria

1. THE Publishing_System SHALL store Owner-entered confirmations for: Instagram account type (Business or Creator), Page Publishing Authorization status, and Page two-factor status, each with the confirmation date and no secrets. (G1 F6, I6, Q3, Q4)
2. WHILE any of those confirmations is missing, THE Publishing_System SHALL show "Owner confirmation needed" and SHALL NOT allow Publishing_Enabled to be set true.
3. THE Publishing_System SHALL make no Meta call to obtain these values.

### Requirement 21: Visibility and Live mode decision

**User Story:** As the Owner, I want to decide about Live mode with full information, so that I know who can see my posts.

#### Acceptance Criteria

1. THE Publishing_System SHALL record in the design whether Live mode is needed for public visibility, with the reasoning and the open question. (G1 F2, I7, Q2, Q13)
2. THE Publishing_System SHALL contain no automatic switch to Live mode and no code path that calls a Meta endpoint to change the app mode.
3. WHEN an Owner-approved controlled test post completes, THE Publishing_System SHALL record whether a non-role user can see it.
4. THE Publishing_System SHALL show the Owner the recorded visibility status on the connection screen: unknown, role-users-only, or public.
5. WHERE the visibility status is unknown or role-users-only, THE Web client SHALL show a notice before the Owner approves the first publish.

### Requirement 22: Token type and controlled tests are separate Owner-gated work

**User Story:** As the Owner, I want every real Meta interaction to be a separate, approved task, so that I control when the real account is touched.

#### Acceptance Criteria

1. THE Publishing_System SHALL name the token type used for Instagram publishing (Facebook User token as the working assumption only) and the fallback in the design, and SHALL record publishing-token compatibility as UNRESOLVED until a separately authorized controlled test (G3) establishes it. (G1 I5, Q5)
2. THE Publishing_System SHALL record which token type a controlled publish accepted only after an Owner-approved controlled test.
3. THE G2 task plan SHALL separate each real-Meta task into its own Owner-gated task, each of which states the Owner_Authorization it needs and the checklist of items it may touch.
4. THE G2 task plan SHALL place every task that needs the real Meta, real token storage, a public route on the production host, or a real upload after all fake-based tasks.
5. THE G2 task plan SHALL enable no content type without a recorded Owner-approved controlled test for that type and Platform. (G1 controlled test per content type)
6. THE G2 task plan SHALL NOT contain a task that executes a live post, test post, upload or scheduling call.
7. THE Publishing_System SHALL treat the token exchange and read-access verification of task 7.6 as evidence of token exchange and read access only, and SHALL NOT treat it as evidence that any token type is accepted for publishing.

### Requirement 23: Testability and boundaries

**User Story:** As a developer, I want all business rules testable without Meta, so that G2 can proceed entirely on fakes.

#### Acceptance Criteria

1. THE Publishing_System SHALL define each external call as a narrow interface in Application, with an in-memory fake in the test project.
2. THE Publishing_System SHALL keep approval state, invalidation, publish status transitions, retry decisions, reconciliation matching and media limits as pure functions or state machines in Domain.
3. THE Publishing_System SHALL receive the clock through TimeProvider and generated identifiers through the identifier generator.
4. THE Publishing_System SHALL return expected business failures as typed Result values with error codes, and SHALL translate them to ProblemDetails at the API boundary.
5. THE Publishing_System SHALL bind typed options with validation, and SHALL NOT read environment variables inside Domain or Application code.
6. THE Publishing_System SHALL propagate a CancellationToken through every I/O-capable method.
7. THE Publishing_System SHALL test SQL constraints, claim behavior and transaction behavior against real SQL Server using the real migrations.
8. THE Publishing_System SHALL register the real Meta adapters only in the composition root, and the default registration SHALL use adapters that fail closed without a Live_Call.

### Requirement 24: Future features are excluded from the MVP

**User Story:** As the Owner, I want clear boundaries, so that the MVP stays small and safe.

#### Acceptance Criteria

1. THE Publishing_System SHALL NOT implement Reels, carousels, video, Stories, engagement management or ads access in G2.
2. THE Publishing_System SHALL model the content type as an enumeration whose only enabled value in the MVP is SinglePhoto.
3. IF a Draft with more than one photo is approved, THEN THE Approval_Service SHALL require the Owner to choose the single photo for each Destination.
4. THE Publishing_System SHALL document, for each future feature, the permissions it needs and the prerequisite controlled test.
5. THE Publishing_System SHALL document native Facebook scheduling as a future enhancement and SHALL NOT implement it or reserve an interface parameter for it in G2. (Owner decision 5)

### Requirement 25: Scheduling timezone, daylight saving and missed posts

**User Story:** As the Owner, who works in California, I want my scheduled times to mean what I expect through daylight saving changes, and I want a missed post to wait for my decision instead of publishing late.

#### Acceptance Criteria

1. THE Publishing_System SHALL default the Scheduling_Zone to the IANA identifier `America/Los_Angeles` and SHALL hold it as a validated, configurable option that rejects a value that is not a real IANA timezone identifier.
2. WHEN the Owner enters a planned time, THE Approval_Service SHALL store both the Owner-entered local date and time with the Scheduling_Zone identifier and the resolved UTC instant in the Approval_Snapshot, and THE Scheduler SHALL use only the resolved UTC instant to decide when to act.
3. IF the Owner-entered local date and time falls in a spring-forward gap in the Scheduling_Zone (a wall-clock time that does not exist), THEN THE Approval_Service SHALL reject the planned time and SHALL ask the Owner to choose a valid time, and SHALL NOT silently shift it to a different time.
4. IF the Owner-entered local date and time falls in a fall-back overlap in the Scheduling_Zone (a wall-clock time that occurs twice), THEN THE Approval_Service SHALL require the Owner to choose the first or the second occurrence explicitly, defaulting the pre-selected choice to the first occurrence, and SHALL record which occurrence was resolved in the Approval_Snapshot.
5. THE Publishing_System SHALL be tested against the United States spring-forward transition on 2027-03-14 and the fall-back transition on 2027-11-07 in the Scheduling_Zone.
6. WHEN the delay since the Planned_Instant exceeds the Late_Start_Tolerance at the time the Scheduler considers the job, including after process recovery, THE Scheduler SHALL NOT publish the job automatically, SHALL set it to Held with the hold reason MissedPost displayed as "Needs Owner decision: missed", and SHALL require the Owner to re-approve or reschedule it before it can run.
7. THE Publishing_System SHALL use the single option `SocialPublishing:LateStartToleranceMinutes` (Requirement 14.5) for both the late-start decision and the missed-post decision, and SHALL NOT define a second grace value.
8. IF a job is inside the Late_Start_Tolerance and the Stale_Content_Policy reports the snapshot stale, THEN THE Publisher SHALL block the job, SHALL make no content-creating call, and SHALL require Owner re-approval, because stale-content checks take precedence over the Late_Start_Tolerance.
9. WHEN the Owner re-approves or reschedules a MissedPost job, THE Approval_Service SHALL create a new Approval_Snapshot, because the planned time is part of the snapshot.

### Requirement 26: Publication timing: nothing publishes before its planned instant

**User Story:** As the Owner, I want neither platform to publish before the time I chose, so that an early container preparation on Instagram never causes an early post on either platform.

#### Acceptance Criteria

1. THE Publisher SHALL NOT make a call that publishes content for a Destination on either Platform before that Destination's Planned_Instant.
2. THE Publishing_System SHALL evaluate Publication_Eligibility (both Platforms) separately from Container_Preparation_Eligibility (Instagram only), and a true Container_Preparation_Eligibility SHALL NOT make Publication_Eligibility true.
3. WHEN the current time is inside the Instagram Container_Preparation_Window, THE Scheduler SHALL allow only container creation for the Instagram Destination and SHALL NOT claim, start or publish any Facebook Destination because of that window.
4. WHEN an Instagram container is ready before the Planned_Instant, THE Publishing_System SHALL leave the Instagram Publish_Job Scheduled and SHALL publish the container only when Publication_Eligibility is true.
5. THE Publisher SHALL re-evaluate Publication_Eligibility with TimeProvider immediately before each publishing call and SHALL NOT rely on an earlier Scheduler decision.
6. WHEN the current time is one second before the Planned_Instant, THE Publisher SHALL make no publishing call for the Destination; WHEN the current time equals the Planned_Instant (the Planned_Instant is inclusive), THE Publisher SHALL be allowed to publish, subject to the other publishing checks; WHEN the current time is one second after the Planned_Instant and inside the Late_Start_Tolerance, THE Publisher SHALL be allowed to publish, subject to the other publishing checks.
7. THE Publishing_System SHALL test criteria 26.1 to 26.6 for Facebook and for Instagram with a fake TimeProvider at one second before, exactly at and one second after the Planned_Instant, SHALL test the Instagram Container_Preparation_Window at its start boundary (inclusive) and its end boundary (the Planned_Instant, exclusive), SHALL test that Facebook never uses container preparation, SHALL test the Late_Start_Tolerance at exactly the tolerance (start allowed) and immediately beyond it (Held as MissedPost), and SHALL include a test that Instagram container preparation inside its window does not trigger Facebook publication.

### Requirement 27: Post intent and event-aware stale content

**User Story:** As the Owner, I want an event announcement to be valid only before the event starts, a happening-now post only while the event is under way, and a recap only once the event has ended, so that I can approve posts ahead of time without publishing outdated or premature content.

#### Acceptance Criteria

1. WHERE the Draft's SourceType is Event, THE Approval_Service SHALL require the Owner to confirm a Post_Intent of Announcement, HappeningNow or Recap, and SHALL show a suggestion based on the event timing (strictly before the start: Announcement; at the start inclusive until the Event_End_Boundary exclusive: HappeningNow; at or after the Event_End_Boundary: Recap) without recording the suggestion as chosen.
2. THE Publishing_System SHALL map the Post_Intent onto the planner's existing SocialTemplate and SocialSourceType values and SHALL NOT add a template or duplicate planner caption building. A Draft whose SourceType is not Event has no Post_Intent.
3. WHEN the Publisher is about to make a content-creating call (an Instagram container creation or a publishing call) for an Announcement snapshot and the current time is at or after the event start, THE Stale_Content_Policy SHALL block the call and require Owner re-approval. An Announcement is valid for current times strictly before the event start.
4. WHEN the Publisher is about to make a publishing call for a HappeningNow snapshot and the current time is before the event start or at or after the Event_End_Boundary, THE Stale_Content_Policy SHALL block the call and require Owner re-approval. WHEN the Publisher is about to create an Instagram container for a HappeningNow snapshot and the current time is at or after the Event_End_Boundary, THE Stale_Content_Policy SHALL block the call. A HappeningNow post is valid from the event start (inclusive) until the Event_End_Boundary (exclusive).
5. WHEN the Publisher is about to make a publishing call for a Recap snapshot and the current time is before the Event_End_Boundary, THE Stale_Content_Policy SHALL block the call and require Owner re-approval. A Recap is valid at or after the Event_End_Boundary (inclusive), and THE Stale_Content_Policy SHALL NOT block a Recap for any time after it because of event times.
6. WHEN the Owner approves an event post, THE Approval_Service SHALL validate the planned time against the Intent_Window: an Announcement planned time strictly before the event start; a HappeningNow planned time at or after the event start and before the Event_End_Boundary; a Recap planned time at or after the Event_End_Boundary. THE Approval_Service SHALL reject any other planned time with a Result failure that names the rule.
7. WHEN the Publisher is about to make a content-creating call for a snapshot whose availability snapshot is older than the staleness window, THE Stale_Content_Policy SHALL block the call and require Owner re-approval. THE Publishing_System SHALL use the planner's existing `SocialPlanner:StockFreshnessHours` as the staleness window (default 24 hours, allowed range 1 to 168 hours), so that a Product Restock post keeps its availability-based stale rule.
8. THE Publishing_System SHALL resolve the event start and end from the local times and timezone in `SocialPublicFacts` to UTC instants using the planner's event-zone lookup (the event's zone, then the business zone, then UTC), and WHERE the event end is absent SHALL use the next local midnight in the event's timezone after the event start as the exclusive Event_End_Boundary (Owner decision 10, 2026-12-13).
9. WHEN the Stale_Content_Policy blocks a job, THE Publisher SHALL set the job to Held with the hold reason StaleContent naming the rule that applied, SHALL write an Audit_Log entry, and SHALL make no Live_Call.
10. THE Stale_Content_Policy SHALL receive the current time only through TimeProvider and SHALL be a pure function of the snapshot, the Post_Intent, the resolved event instants, the current time and the staleness window.
11. THE Publishing_System SHALL validate the planned time during approval (criterion 27.6) AND the actual current time immediately before publication (criteria 27.3 to 27.5), and SHALL allow advance approval of a correctly scheduled post, for example a HappeningNow post approved days ahead whose planned time falls inside the event window. THE Publishing_System SHALL test every Intent_Window boundary one second before, exactly at and one second after the boundary, for the Announcement start, the HappeningNow start and Event_End_Boundary, and the Recap start, including an event with no end time.

### Requirement 28: Retention, publishing evidence and prepared-image purge

**User Story:** As the Owner, I want old prepared images cleaned up without losing the proof of what was published, so that storage stays small and my records stay complete.

#### Acceptance Criteria

1. THE Publishing_System SHALL retain redacted publishing audit history indefinitely by default.
2. THE Prepared_Image_Purger SHALL delete the stored bytes of a Prepared_Image only after the retention period has passed since the terminal publication or cancellation of every Publish_Job that uses it. The retention period is the option `SocialPublishing:PreparedImageRetentionDays`, default 30 and allowed range 1 to 3650. Published and Cancelled are terminal; Failed is non-terminal for image-retention purposes until the Owner explicitly cancels or resolves the job. (Owner decision 11, 2026-12-13)
3. THE Prepared_Image_Purger SHALL retain a Prepared_Image while ANY of the following holds, and SHALL delete it only when none holds: (a) a referencing approval is Pending; (b) a referencing approval is Approved and has no associated Publish_Job; (c) a referencing Publish_Job is non-terminal (Scheduled, Preparing, Publishing, Held, Failed or PublishingOutcomeUnknown; Failed and PublishingOutcomeUnknown count as non-terminal); (d) a retry is active; (e) a Delivery_URL is unexpired; (f) a terminal Publish_Job (Published or Cancelled) is still within the retention period; (g) another retained dependency exists. Invalidated and Withdrawn approvals do not block a purge. An Approved approval WITH a Publish_Job is governed by that job and not by the approval.
4. THE Prepared_Image_Purger SHALL delete only Prepared_Image bytes in the prepared-image store and SHALL NOT delete or modify an original photograph in the planner photo store or media library.
5. WHEN a Prepared_Image is purged, THE Publishing_System SHALL keep the Publishing_Evidence unchanged, including the image checksum, width, height, size in bytes, MIME type and publication identifier, and SHALL keep the remote container and post identifiers on the Publish_Attempt records (Requirement 12.15).
6. THE Publishing_System SHALL record purging as a nullable purged-at state on the Prepared_Image record, SHALL NOT delete the record, SHALL use restrict-delete relationships with no cascade delete, and SHALL NOT make the Publishing_Evidence depend on a foreign key to the Prepared_Image file record.
7. THE Prepared_Image_Purger SHALL run on a configured interval, SHALL re-check the references of each image immediately before deleting it, SHALL set the purged-at state only after the bytes are deleted, and SHALL leave the record unpurged for a later retry when deletion fails.
8. WHEN a Delivery_URL is requested for a purged Prepared_Image, THE Media_Delivery SHALL respond 404 as Requirement 11.4 states.
9. THE Publishing_System SHALL test the purge decision with pure unit and property tests, and SHALL test the foreign-key, trigger and purge-state behavior against real SQL Server.
10. WHEN a Publish_Job has stayed Failed, neither cancelled nor resolved by the Owner, for longer than the configured attention period (`SocialPublishing:UnresolvedFailureAttentionDays`, default 7 days, allowed range 1 to 90 days), THE Publishing_System SHALL surface that job for Owner attention on the connection and history screens with the job's age. (Owner decision 11, 2026-12-13)
11. THE Approval_Service SHALL create the approval, its Publishing_Evidence record and its held-or-scheduled Publish_Job in ONE transaction, so that an Approved approval always has an associated Publish_Job (lifecycle invariant). THE Prepared_Image purge decision SHALL still fail closed if that invariant is ever violated: an Approved approval that references a Prepared_Image and has no associated Publish_Job SHALL retain the image (retention reason ApprovedWithoutJob).
12. THE G2-B persistence work and the G2-D approval work SHALL prove the lifecycle invariant of 28.11 with a database constraint or a transaction test against real SQL Server, including a test in which a failure after the approval row is written leaves no Approved approval without a job.

## G1 Condition Traceability

| G1 condition | Requirement and criteria |
|---|---|
| F1, Q1 Page token route, empty `me/accounts` | 6.1 to 6.9 |
| F2, I7, Q2, Q13 Visibility and Live mode | 1.2, 1.5, 21.1 to 21.5 |
| F3, Q7 Permissions beyond MVP | 8.1 to 8.7 |
| F4, Q10 Facebook photo constraints | 9.1 to 9.6 |
| F5, I9, Q8 Token renewal and longer-lived token | 5.1 to 5.11 |
| F6, I9, Q4 Page Publishing Authorization and two-factor | 15.8, 20.1 to 20.3 |
| I1, Q11 Publishing limit | 16.1 to 16.6 |
| I2 Instagram image preparation | 10.1 to 10.13 |
| I3 Public image URL | 11.1 to 11.12, 28.8 |
| I4, Q9 Scheduling (application-side for G2 and G3; native Facebook scheduling is a future enhancement) | 14.1 to 14.10, 24.5, 26.1 to 26.7 |
| I5, Q5 Token type accepted for publishing: UNRESOLVED until a separately authorized controlled test (G3); task 7.6 verifies exchange and read access only | 22.1, 22.2, 22.7 |
| I6, Q3 Business versus Creator | 3.12, 20.1 |
| I8, Q6 `ads_management`, `ads_read` | 8.2, 8.5 |
| I10, Q12 Page link and final route (Instagram route provisional; Facebook Login stays provisional, decision 13) | 3.1, 3.2, 3.13, 6.10 |
| Q14 Production token store, certificate protection and recovery | 4.1 to 4.22 |
| Server-side eligibility diagnostic | 7.1 to 7.9 |
| Controlled test per content type | 22.3 to 22.6, 24.4 |
| Duplicate-post risk and partial success | 15.4, 15.5, 17.1 to 17.28 |
| Retry budgets, the single automatic repeat, exhausted retries and attempt-history scope (Owner corrections 1 and 3, PR #66) | 17.6, 17.10, 17.22 to 17.28 |
| Token storage architecture and recovery rehearsal (Owner decisions 1 and 7); certificate parameters and 60, 30 and 7 day warnings (decision 8); backup cadence and Recovery_Credential custody (decision 9) | 4.1 to 4.22 |
| Error code set for distinct business failures (earlier Owner decision 2) | 16.1 to 16.6, 17.7, design Error Handling table |
| Image processing package gate and policy (earlier Owner decision 3) and Owner-confirmed remediation (2026-12-13 decision 6); final prepared image bound and verified (decision 12) | 9.1 to 9.6, 10.1 to 10.13, 12.14, 15.1 |
| Meta-publishes-but-times-out and per-platform independence (earlier Owner decision 4) | 17.2, 17.3, 17.16 |
| Scheduling timezone, DST, missed posts (single Late_Start_Tolerance, 2026-12-13 decision 2) | 14.5, 25.1 to 25.9 |
| Event-aware stale content, post intent and Intent_Window boundaries, next-local-midnight end assumption (correction B; decision 10) | 13.3, 13.11, 27.1 to 27.11 |
| No early publishing (correction A) | 14.1, 15.1, 26.1 to 26.7 |
| Lease takeover and fencing (correction E) | 17.13, 17.17 to 17.21 |
| Retention, evidence and purge (2026-12-13 decision 4); Failed jobs non-terminal and surfaced after seven days (decision 11) | 12.15, 18.6, 28.1 to 28.12 |
| No live call without authorization | 1.8, 1.9, 4.10, 6.8, 7.8, 8.7, 22.3 to 22.7 |
