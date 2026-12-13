# Requirements Document

## Introduction

Phase G1 of `Steering/Penguin-Plank-Kiro-Spec.md` asks whether Penguin Plank can publish to its Facebook Page and Instagram professional account through Meta's APIs. R15 requires that formats, permissions, account linkage, token lifecycle, app review or access level, and media requirements be confirmed against official documentation before implementation.

This spec is a verification and decision spec. Its deliverables are a documented set of findings, a read-only eligibility check run by the Owner against the Owner's own accounts, and a written go/no-go decision that states the effect on G2 and G3. It builds no publishing capability.

### Context

- The Social Content Planner MVP (PR #56 and #57, `docs/social-content-planner.md`, `.kiro/specs/social-content-planner`) prepares Facebook and Instagram captions and photos. The Owner posts by hand in Meta Business Suite. It contains no Meta API access.
- R15 scopes publishing to Penguin Plank's own Facebook Page and eligible Instagram professional account. Personal profiles, ads and automated customer messages are out of scope.
- R15 requires Instagram photos, carousels and Reels and Facebook Page posts and photos as targets, and requires a narrowly scoped, time-limited delivery URL when a connector needs fetchable media.
- G4 (manual export fallback) is already delivered by the planner, so a "no-go" result still leaves the Owner a working manual path.
- No G item is checked by this spec. Checking G1 is a separate decision by the Owner after reviewing the decision document.

### Non-goals

- No publishing of any post, photo, carousel or Reel, to any account.
- No scheduler, background worker, retry or reconciliation.
- No changes to the Web_Client, the Penguin_Plank_Api, the database schema or the planner.
- No Meta tokens stored in the database, and no Meta credentials in source control.
- No MAUI or other mobile client work.
- No ads, comments, direct messages, analytics or Pinterest.
- No production code and no new project in the solution.

## Glossary

- **Owner**: the single Penguin Plank business owner, who holds the Meta accounts and runs the Eligibility_Check.
- **Penguin_Plank**: the Penguin Plank application and its repository.
- **Meta_Docs**: the official Meta for Developers documentation, for example the Pages API and Instagram Content Publishing pages listed in the master spec references.
- **Findings_Document**: the Markdown file `docs/meta-publishing-eligibility.md`, which holds the confirmed documentation findings, the Eligibility_Check results and the Decision_Record.
- **Capability_Question**: one item that must be answered from Meta_Docs, listed in Requirement 1.
- **Eligibility_Check**: the read-only procedure the Owner runs with a Meta_Dev_App against the Owner's own Page and Instagram account.
- **Meta_Dev_App**: a Meta developer app in development mode, owned by the Owner.
- **Own_Accounts**: the Owner's Facebook Page and the Instagram professional account linked to it.
- **Read_Only_Call**: an API request that reads account or permission information and creates, changes, schedules or deletes no content.
- **Decision_Record**: the go/no-go section of the Findings_Document.
- **Secret**: an access token, app secret, or any other credential issued by Meta.
- **Source_Citation**: a Meta_Docs URL together with the date the Owner or the spec author read it.

## Requirements

### Requirement 1: Documentation findings

**User Story:** As the Owner, I want the current Meta rules confirmed from official sources, so that later publishing work does not rest on assumptions.

#### Acceptance Criteria

1. THE Findings_Document SHALL answer each of the following Capability_Questions for Facebook Page publishing and for Instagram Content Publishing separately: supported content types, scheduling support, required permissions, account type and linkage prerequisites, image format, image size and image count limits, public image URL requirement, rate limits, token types, token expiry and renewal, and whether app review or business verification is required for the Owner's own accounts.
2. THE Findings_Document SHALL answer whether a Meta_Dev_App in development mode can publish to Own_Accounts without app review, and SHALL state any limit that applies in that mode.
3. THE Findings_Document SHALL answer whether Instagram carousels and Reels, which R15 lists as targets, are supported for publishing, and SHALL record the media constraints for each.
4. THE Findings_Document SHALL give a Source_Citation for each answer.
5. IF a Capability_Question cannot be answered from Meta_Docs, THEN THE Findings_Document SHALL record that question as unresolved and name how the Eligibility_Check or a later phase will resolve it.
6. THE Findings_Document SHALL record whether each answer came from Meta_Docs, from the Eligibility_Check, or from both.
7. IF Meta_Docs and the Eligibility_Check disagree on an answer, THEN THE Findings_Document SHALL record both results and state which one the Decision_Record relies on.

### Requirement 2: Read-only eligibility check

**User Story:** As the Owner, I want to test my own accounts against Meta's API without posting anything, so that I learn what actually works for my setup.

#### Acceptance Criteria

1. THE Eligibility_Check SHALL use a Meta_Dev_App in development mode and Own_Accounts only.
2. THE Eligibility_Check SHALL consist only of Read_Only_Calls.
3. THE Eligibility_Check SHALL record whether the Owner's Facebook Page can be reached by the Meta_Dev_App and which Page-level permissions the granted token carries.
4. THE Eligibility_Check SHALL record whether the Instagram account is a professional account (Business or Creator), whether it is linked to the Owner's Facebook Page, and whether the Meta_Dev_App can reach it.
5. THE Eligibility_Check SHALL record each permission the Meta_Dev_App was granted and each permission Requirement 1 identified as required but not granted.
6. THE Eligibility_Check SHALL record the token type used, the token expiry reported by Meta, and whether a longer-lived token can be obtained for Own_Accounts.
7. WHERE Meta exposes a read-only publishing-limit or usage endpoint for an account, THE Eligibility_Check SHALL record the reported value.
8. THE Findings_Document SHALL describe the Eligibility_Check steps in enough detail that the Owner can repeat them, and SHALL state the date each run was made.
9. IF an Eligibility_Check step would require creating, scheduling, editing or deleting content, THEN THE Findings_Document SHALL record that step as not run and give the reason.
10. IF the Owner's accounts do not meet a prerequisite found in Requirement 1, THEN THE Findings_Document SHALL record the prerequisite, the observed state and the action the Owner must take.

### Requirement 3: Go/no-go decision

**User Story:** As the Owner, I want a written decision with its reasons, so that I can decide whether to fund G2 and G3 as designed.

#### Acceptance Criteria

1. THE Decision_Record SHALL state one outcome for Facebook Page publishing and one outcome for Instagram publishing, each chosen from: Go, Go with conditions, and No-go.
2. THE Decision_Record SHALL list, for each outcome, the findings that support it and reference their Source_Citations or Eligibility_Check results.
3. WHERE an outcome is Go with conditions, THE Decision_Record SHALL list each condition and the action that satisfies it.
4. WHERE an outcome is No-go, THE Decision_Record SHALL state whether the manual path delivered by the Social Content Planner remains the only route for that platform.
5. THE Decision_Record SHALL state the effect of the findings on G2, covering approval snapshots, scheduling and approved-media delivery, including whether a time-limited public media URL is required and what that implies for the private file store.
6. THE Decision_Record SHALL state the effect of the findings on G3, covering supported content types per platform, partial-success reporting, duplicate-post risk on retry, and the retry and reconciliation approach each platform's API allows.
7. THE Decision_Record SHALL state the effect of the findings on token handling, covering expiry, renewal and the Owner action needed when a token expires.
8. THE Decision_Record SHALL list each change to R15 or to Phase G in the master spec that the findings justify, without editing the master spec.
9. THE Decision_Record SHALL list each open question that remains and the phase in which it will be resolved.
10. THE Decision_Record SHALL record the date it was written and the Owner's approval or rejection of it.
11. WHEN the Owner approves the Decision_Record, THE Findings_Document SHALL record that approval, and the Owner may then decide separately whether to check G1.

### Requirement 4: Secret handling

**User Story:** As the Owner, I want Meta credentials kept out of the code, the database and the logs, so that my accounts cannot be taken over through the repository or the application.

#### Acceptance Criteria

1. THE Findings_Document SHALL NOT contain a Secret, and SHALL describe tokens only by type, permissions, expiry and the last four characters at most.
2. THE Eligibility_Check SHALL keep each Secret in the Owner's local environment or a local secret store outside the repository, and SHALL NOT write a Secret to a file inside the repository.
3. THE Penguin_Plank repository SHALL contain no Secret as a result of this spec, in source files, configuration files, test fixtures, scripts, screenshots or committed output.
4. THE Eligibility_Check SHALL NOT record a Secret in any log, console capture, or pasted output that is committed or shared.
5. WHEN Eligibility_Check output is copied into the Findings_Document, THE Owner SHALL remove or redact each Secret and each access token embedded in a URL or response.
6. THE Penguin_Plank database SHALL store no Meta token as a result of this spec.
7. WHEN the Eligibility_Check is complete, THE Owner SHALL revoke or delete each token that was generated only for the Eligibility_Check, and the Findings_Document SHALL record that this was done.
8. THE Findings_Document SHALL state where a future production token would be kept, naming the options Meta_Docs and the master spec's secrets rule permit, and SHALL leave the choice to G2 design.
9. IF a Secret is found in the repository, in committed output or in the Findings_Document, THEN THE Owner SHALL revoke that Secret before the Findings_Document is approved.

### Requirement 5: Scope containment

**User Story:** As the Owner, I want this phase to stay a research step, so that nothing publishes and nothing in the running app changes.

#### Acceptance Criteria

1. THE Eligibility_Check SHALL create, schedule, edit and delete no post, photo, carousel, Reel, comment or message on any Meta account.
2. THE Penguin_Plank repository SHALL contain no change to the Web_Client, the Penguin_Plank_Api, the Domain, Application or Infrastructure projects, the database schema or migrations as a result of this spec.
3. THE deliverables of this spec SHALL consist of `requirements.md`, `design.md`, `tasks.md` and `docs/meta-publishing-eligibility.md`.
4. THE Findings_Document SHALL NOT mark any Phase G item as complete, and SHALL leave the checkbox state of `Steering/Penguin-Plank-Kiro-Spec.md` unchanged.
5. THE Findings_Document SHALL state that the Social Content Planner and its manual export path remain unchanged by this spec.
6. IF the Eligibility_Check shows that a Meta_Dev_App cannot be created or used for Own_Accounts, THEN THE Findings_Document SHALL record the blocker and the Decision_Record SHALL treat the affected platform as No-go or Go with conditions, and SHALL NOT continue with a workaround that posts content.
