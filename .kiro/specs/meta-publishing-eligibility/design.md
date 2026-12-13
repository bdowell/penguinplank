# Design Document

## Overview

This spec produces one artifact: `docs/meta-publishing-eligibility.md` (the Findings_Document). It is a verification and decision spec, so the design describes a procedure and a document structure. It adds no code, no project, no schema change and no script to the repository.

The work has three parts, matching the three non-security requirements:

1. Read Meta_Docs and record answers to each Capability_Question, with a Source_Citation (Requirement 1).
2. The Owner runs a Read_Only_Call procedure against Own_Accounts with a Meta_Dev_App and records the results (Requirement 2).
3. The Owner and spec author write the Decision_Record with Go, Go with conditions or No-go per platform, and the effect on G2, G3 and token handling (Requirement 3).

Secret handling (Requirement 4) and scope containment (Requirement 5) constrain how all three parts are done.

### Design decisions

| Decision | Rationale |
|---|---|
| Deliverable is Markdown only, no script | Requirement 5.2 and the Non-goals forbid production code and new projects. The coding standards apply to application code, and none is written. A committed script would also be a place a token could leak. |
| Eligibility_Check is a manual procedure run by the Owner from a local shell | Tokens stay on the Owner's machine (Requirement 4.2). The Owner repeats the steps from the document (Requirement 2.8). |
| Documentation findings come first, and the Eligibility_Check is scoped by them | Requirement 2.5 and 2.10 compare observed state against prerequisites found in Requirement 1. |
| Two evidence sources are tracked per answer | Requirements 1.6 and 1.7 need to show whether Meta_Docs, the check, or both support an answer, and which one the decision relies on. |
| Decision made per platform | Facebook Page and Instagram have different prerequisites and limits (Requirement 3.1). |
| The document never edits the master spec | Requirements 3.8 and 5.4 allow only a list of proposed changes. |

## Architecture

The workflow has no runtime components. It is a sequence of human steps whose outputs land in one file.

```mermaid
flowchart TD
    A[Read Meta_Docs] --> B[Record Capability_Question answers with Source_Citation]
    B --> C[Derive prerequisites and required permissions]
    C --> D[Owner prepares Meta_Dev_App and local secret store]
    D --> E[Owner runs Read_Only_Calls against Own_Accounts]
    E --> F[Redact output and record results]
    F --> G[Compare docs and check results, record disagreements]
    G --> H[Write Decision_Record per platform]
    H --> I[Owner revokes check-only tokens and records it]
    I --> J{Owner approves?}
    J -- yes --> K[Record approval, Owner decides separately on G1]
    J -- no --> H
```

Boundaries:

- Repository side: only `docs/meta-publishing-eligibility.md` and the spec files are written.
- Owner machine side: environment variables or a local secret store hold tokens. Nothing from this side is committed except redacted results.
- Meta side: only Read_Only_Calls are made, using a Meta_Dev_App in development mode.

## Components and Interfaces

### Findings_Document structure

`docs/meta-publishing-eligibility.md` has these sections, in this order.

| Section | Content | Requirements |
|---|---|---|
| Purpose and scope | One paragraph, plus the statement that the Social Content Planner and its manual export path are unchanged and no Phase G checkbox is changed | 5.4, 5.5 |
| Documentation findings | Capability table for Facebook Page and one for Instagram, plus the dev-mode answer and the carousel and Reel answer | 1.1 to 1.7 |
| Eligibility check procedure | Numbered steps, prerequisites, redaction rules, run dates | 2.1 to 2.10, 4.2 to 4.5 |
| Eligibility check results | One results block per run, with date | 2.3 to 2.10 |
| Secret handling | Where tokens lived during the check, revocation record, future production token options | 4.1 to 4.9 |
| Decision record | Per-platform outcome, support, conditions, effect on G2, G3 and tokens, proposed master spec changes, open questions, date, Owner approval | 3.1 to 3.11 |

### Capability table format

One row per Capability_Question, one table per platform. Columns:

| Column | Meaning |
|---|---|
| Question | One of the Capability_Questions in Requirement 1.1 |
| Answer | The finding, in the author's own words |
| Source | Source_Citation: URL and date read |
| Evidence | `Docs`, `Check` or `Both` (Requirement 1.6) |
| Status | `Confirmed`, `Unresolved` or `Conflict` |
| Resolution | For `Unresolved`, how the check or a later phase will resolve it (1.5). For `Conflict`, both results and which one the decision relies on (1.7) |

The Capability_Questions are: supported content types, scheduling support, required permissions, account type and linkage prerequisites, image format, image size, image count limit, public image URL requirement, rate limits, token types, token expiry and renewal, and app review or business verification for own accounts. Two further rows are added for the dev-mode question (1.2) and for carousel and Reel support with media constraints (1.3).

### Documentation sources to read

These are starting points, not findings. Each answer must carry the URL and read date.

- Meta for Developers, Pages API publishing and Page access tokens.
- Meta for Developers, Instagram Platform content publishing, including container creation, publish, and the publishing limit endpoint.
- Meta for Developers, Graph API access tokens, long-lived tokens and the token debug endpoint.
- Meta for Developers, permissions reference and app modes (development and live), and app review and business verification pages.
- The master spec's references list in `Steering/Penguin-Plank-Kiro-Spec.md`.

The author must check which Instagram access route applies (Instagram API with Facebook Login or Instagram API with Instagram Login), because permissions, tokens and endpoints differ. The Findings_Document records which route the Decision_Record assumes and why.

### Eligibility_Check procedure

Preconditions (recorded in the document, not committed as files):

1. The Owner has a Meta_Dev_App in development mode, with the Owner as admin.
2. The Owner has the Own_Accounts: the Facebook Page and the linked Instagram professional account.
3. The Owner has a local, non-repository place for tokens: process environment variables for the session, or the operating system credential store.

Steps. Each step is a Read_Only_Call (HTTP GET). The exact endpoint and field names are confirmed against Meta_Docs when the document is written.

| Step | Purpose | Records | Requirement |
|---|---|---|---|
| 1. Inspect the token | Token type, app, scopes, expiry as Meta reports them | Token type, expiry date, granted scopes | 2.5, 2.6 |
| 2. List permissions granted | Compare against required permissions from Requirement 1 | Granted list, required but not granted list | 2.5 |
| 3. List Pages the Meta_Dev_App can reach | Confirm the Owner's Page is reachable | Reachable yes or no, Page-level tasks or permissions | 2.3 |
| 4. Read the Page's linked Instagram account | Confirm linkage | Linked yes or no | 2.4 |
| 5. Read the Instagram account's type | Confirm Business or Creator | Account type, reachable yes or no | 2.4 |
| 6. Read the Instagram publishing limit endpoint, if Meta exposes one | Record quota usage | Reported value | 2.7 |
| 7. Check whether a longer-lived token can be exchanged | Record renewal path | Obtainable yes or no, resulting expiry | 2.6 |

Rules for the procedure:

- Only HTTP GET requests are used for the content and account steps. The token exchange in step 7 is a credential operation that creates no content. If Meta requires a non-GET request for it, the document records that fact. Any step that would create, schedule, edit or delete content is recorded as not run with the reason (2.9). The publish and container-creation endpoints are never called.
- Where Meta_Docs allow the token to be sent in a request header instead of the URL, the procedure uses the header so that no token appears in a URL, shell history entry or response echo. Where only a URL parameter is supported, the procedure notes that and relies on redaction (4.5).
- If a precondition fails, for example no Meta_Dev_App can be created, the document records the blocker and the Decision_Record treats the affected platform as No-go or Go with conditions (5.6). No workaround that posts content is attempted.
- Each run block carries the run date and the account names in generic terms (for example "the Penguin Plank Page"), not account identifiers that act as credentials. Public Page and account IDs are not Secrets, but the author keeps them out unless needed to repeat the steps.

Results block format, one per run:

```markdown
### Run YYYY-MM-DD
- Token type: <type>; expiry reported by Meta: <date or "does not expire">; last four characters at most: <xxxx or omitted>
- Granted permissions: <list>
- Required but not granted: <list or "none">
- Facebook Page reachable: <yes/no>; Page-level permissions: <list>
- Instagram account type: <Business/Creator/Personal/unknown>; linked to Page: <yes/no>; reachable: <yes/no>
- Publishing limit reported: <value or "not exposed">
- Longer-lived token obtainable: <yes/no, resulting expiry>
- Steps not run: <step, reason> or "none"
- Prerequisite gaps: <prerequisite, observed state, Owner action> or "none"
```

### Decision_Record structure

One block per platform (Facebook Page, Instagram). Each block contains:

| Field | Requirement |
|---|---|
| Outcome: Go, Go with conditions, or No-go | 3.1 |
| Supporting findings, each referencing a Source_Citation or a results block | 3.2 |
| Conditions and the action that satisfies each (when Go with conditions) | 3.3 |
| Whether the manual planner path remains the only route (when No-go) | 3.4 |

Shared blocks after the two platform blocks:

| Block | Content | Requirement |
|---|---|---|
| Effect on G2 | Approval snapshots, scheduling, approved-media delivery, whether a time-limited public media URL is required and what that implies for the private file store | 3.5 |
| Effect on G3 | Content types per platform, partial-success reporting, duplicate-post risk on retry, retry and reconciliation approach each API allows | 3.6 |
| Token handling | Expiry, renewal, Owner action when a token expires | 3.7 |
| Proposed master spec changes | List of changes to R15 or Phase G the findings justify. The master spec is not edited | 3.8, 5.4 |
| Open questions | Each question and the phase that resolves it | 3.9 |
| Sign-off | Date written, Owner approval or rejection, and a line stating that the Owner decides separately whether to check G1 | 3.10, 3.11 |

### Outcome rules

These rules make the outcome choice repeatable and apply per platform.

- Go: every required permission is granted or obtainable for Own_Accounts without app review, the account prerequisites are met, and a supported route exists for each content type R15 targets on that platform.
- Go with conditions: publishing is possible, but at least one prerequisite, permission, content type or limit needs an action first (for example app review, account conversion, token renewal process). Each condition is listed with its action.
- No-go: publishing for Own_Accounts is not possible, or not possible for R15's required content types, with the facts found. The manual planner path remains the route, and the block says so.

The document may record a split result within a platform, for example photos Go and Reels Go with conditions, inside the supporting findings. The headline outcome is the least favourable one that applies to a content type R15 requires.

### Secret handling design

- The Findings_Document contains no Secret. Tokens are described by type, permissions, expiry and at most the last four characters (4.1).
- Tokens live in the Owner's local environment or a local secret store, never in a repository file, test fixture, script, screenshot or committed output (4.2, 4.3).
- Console output, transcripts and pasted responses are not committed or shared unless redacted. Redaction covers app secrets, access tokens in responses, and tokens embedded in URLs (4.4, 4.5).
- No Meta token is stored in the Penguin_Plank database (4.6).
- After the check, the Owner revokes or deletes each token generated only for it, and the document records that this was done with the date (4.7).
- The document names the options for a future production token store that Meta_Docs and the master spec's secrets rule permit, for example the production host's protected secret store or environment configuration, and leaves the choice to G2 design (4.8).
- Pre-approval secret scan: before the Owner approves, the author searches the Findings_Document and the spec folder for token-shaped strings and for the words "token", "secret" and "Bearer" followed by a value. A finding is revoked before approval (4.9). This is a manual review step, and the design adds no scanning tool to the repository.

### Scope containment checks

Before the document is approved, the author confirms by reviewing the change set that:

- Only `requirements.md`, `design.md`, `tasks.md` and `docs/meta-publishing-eligibility.md` were added or changed (5.3).
- No file under the Web_Client, Penguin_Plank_Api, Domain, Application or Infrastructure projects, and no migration, was touched (5.2).
- `Steering/Penguin-Plank-Kiro-Spec.md` is unchanged and no Phase G checkbox moved (5.4).

## Data Models

There is no persisted data and no code-level model. The document-level records are:

| Record | Fields |
|---|---|
| Capability answer | Question, Answer, Source_Citation (URL, date read), Evidence (`Docs`, `Check`, `Both`), Status (`Confirmed`, `Unresolved`, `Conflict`), Resolution |
| Check run | Date, token type, expiry, granted permissions, missing permissions, Page reachability, Instagram account type, linkage, reachability, publishing limit, longer-lived token result, steps not run, prerequisite gaps |
| Platform decision | Platform, outcome, supporting references, conditions, manual path statement |
| Sign-off | Date written, Owner decision (`Approved` or `Rejected`), date of decision, token revocation record |

## Error Handling

Failures here are blocked or inconclusive research steps, not runtime errors.

| Situation | Handling | Requirement |
|---|---|---|
| A question cannot be answered from Meta_Docs | Mark `Unresolved` and name the check step or later phase that resolves it | 1.5 |
| Docs and check disagree | Mark `Conflict`, record both results, state which the decision relies on | 1.7 |
| A step would create, schedule, edit or delete content | Do not run it. Record "not run" with the reason | 2.9, 5.1 |
| Account misses a prerequisite | Record the prerequisite, observed state and Owner action | 2.10 |
| Meta_Dev_App cannot be created or used for Own_Accounts | Record the blocker. Treat the platform as No-go or Go with conditions. Do not post as a workaround | 5.6 |
| A Secret appears in the repo, committed output or the document | Owner revokes it before approval and the occurrence is noted without the value | 4.9 |
| Owner rejects the Decision_Record | Revise the document and request approval again. The rejection and date remain in the sign-off | 3.10 |
| A token expires mid-check | The Owner obtains a new check-only token and the run block notes the token change by type only | 2.6, 4.2 |

## Testing Strategy

Property-based testing does not apply. The deliverable is a research document and a manual procedure with no functions, parsers or serializers, so there is no input space to generate over. This design therefore has no Correctness Properties section, and no property tests are planned.

Because no code is written, there are no unit or integration tests, and the coding-standards testability rules have nothing to apply to. Verification is by review against the requirements:

| Check | Method | Requirements |
|---|---|---|
| Every Capability_Question has an answer or an `Unresolved` entry with a resolution | Review the capability tables for blank cells | 1.1 to 1.5 |
| Every answer has a Source_Citation with a date and an Evidence value | Review the tables | 1.4, 1.6 |
| Conflicts are recorded with a stated reliance | Review rows marked `Conflict` | 1.7 |
| The check used only Read_Only_Calls on Own_Accounts | Review the procedure and run blocks, and check the Meta account activity shows no new content | 2.1, 2.2, 5.1 |
| Each run has a date and the steps are repeatable | Review the procedure | 2.8 |
| Each platform has one outcome and all shared Decision_Record blocks are present | Checklist against the Decision_Record structure | 3.1 to 3.11 |
| No Secret is present | Manual search of the document and spec folder before approval, plus `git diff` review of the change set | 4.1, 4.3, 4.4, 4.9 |
| No database or code change | `git status` and `git diff --stat` show only the four allowed paths | 4.6, 5.2, 5.3 |
| Master spec checkboxes unchanged | `git diff` on `Steering/Penguin-Plank-Kiro-Spec.md` is empty | 5.4 |
| Check-only tokens revoked | Owner confirmation recorded with a date in the document | 4.7 |
| The document is formatted correctly | Markdown review, with tables and headings rendering as expected | all |

The Owner's approval of the Decision_Record is the acceptance gate for this spec. Checking G1 in the master spec is a separate Owner decision after that approval.
