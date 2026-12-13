# Implementation Plan: Meta Publishing Eligibility

## Overview

This plan produces one file, `docs/meta-publishing-eligibility.md`, through documentation research, an Owner-run read-only check, and a written go/no-go decision. No code, project, schema change or script is written, so there are no property tests, unit tests or integration tests (see the Testing Strategy in `design.md`). Verification is by review against the requirements.

Task types:

- **Agent task**: the coding agent performs it by reading Meta_Docs and editing the Findings_Document or spec files.
- **OWNER ACTION**: only the Owner can perform it, because it needs the Owner's Meta account, the Owner's local machine, or the Owner's approval. The agent MUST NOT attempt an OWNER ACTION, MUST NOT request, receive or store a Secret, and MUST wait for the Owner to report the outcome. Marking an OWNER ACTION complete is the Owner's decision.

Constraints that apply to every task:

- Only `requirements.md`, `design.md`, `tasks.md` and `docs/meta-publishing-eligibility.md` may be added or changed.
- The Findings_Document contains no Secret, and `Steering/Penguin-Plank-Kiro-Spec.md` is not edited.
- No call that creates, schedules, edits or deletes content on any Meta account is made or documented as a step to run.

## Tasks

- [x] 1. Create the Findings_Document skeleton
  - [x] 1.1 Create `docs/meta-publishing-eligibility.md` with the section headings from the design, in order: Purpose and scope, Documentation findings, Eligibility check procedure, Eligibility check results, Secret handling, Decision record
    - Write the Purpose and scope paragraph, including the statements that the Social Content Planner and its manual export path are unchanged and that no Phase G checkbox is changed
    - Add empty Facebook Page and Instagram capability tables with the columns Question, Answer, Source, Evidence, Status, Resolution, and one row per Capability_Question plus the dev-mode row and the carousel and Reel row
    - Add the Decision_Record headings for both platforms and the shared blocks (Effect on G2, Effect on G3, Token handling, Proposed master spec changes, Open questions, Sign-off) as placeholders
    - _Requirements: 1.1, 1.4, 1.6, 3.1, 5.3, 5.4, 5.5_

- [x] 2. Research Meta_Docs and record findings
  - [x] 2.1 Fill the Facebook Page capability table from official Meta_Docs
    - Answer every Capability_Question for Facebook Page publishing, with a Source_Citation (URL and date read) and an Evidence value for each row
    - Mark any unanswerable question `Unresolved` and name the check step or later phase that resolves it
    - Use only Meta for Developers pages; paraphrase rather than quote at length
    - _Requirements: 1.1, 1.4, 1.5, 1.6_

  - [x] 2.2 Fill the Instagram capability table from official Meta_Docs
    - Answer every Capability_Question for Instagram Content Publishing, with a Source_Citation and an Evidence value for each row
    - Identify which Instagram access route applies (Instagram API with Facebook Login or Instagram API with Instagram Login), and record which route the Decision_Record assumes and why
    - Mark any unanswerable question `Unresolved` with its resolution
    - _Requirements: 1.1, 1.4, 1.5, 1.6_

  - [x] 2.3 Record the dev-mode answer and the carousel and Reel answer
    - Record whether a Meta_Dev_App in development mode can publish to Own_Accounts without app review, and any limit that applies in that mode
    - Record whether Instagram carousels and Reels are supported for publishing and the media constraints for each
    - Add a Source_Citation and an Evidence value for each answer
    - _Requirements: 1.2, 1.3, 1.4, 1.6_

  - [x] 2.4 Derive the prerequisites and required permissions from the findings
    - List the account type and linkage prerequisites and the permissions each platform requires for Own_Accounts
    - Use this list as the comparison baseline for the Eligibility_Check results
    - _Requirements: 1.1, 2.5, 2.10_

- [x] 3. Checkpoint - Review documentation findings
  - Confirm no capability table cell is blank, every answer has a dated Source_Citation, and ask the user if questions arise.

- [x] 4. Write the Eligibility_Check procedure and prepare the Owner
  - [x] 4.1 Write the Eligibility_Check procedure, results block template and Secret handling section
    - Confirm the exact read-only endpoint and field names against Meta_Docs, and write the seven numbered steps from the design (inspect token, list permissions, list reachable Pages, read linked Instagram account, read account type, read publishing limit if exposed, check longer-lived token exchange)
    - Where Meta_Docs allow it, specify sending the token in a header instead of a URL, and note any step where only a URL parameter is supported
    - Record any step that would create, schedule, edit or delete content as not run with the reason, and state that publish and container-creation endpoints are never called
    - Write the preconditions, the redaction rules and the results block template (`### Run YYYY-MM-DD`)
    - Write the Secret handling section: where tokens live during the check, the revocation record placeholder, and the options for a future production token store, leaving the choice to G2 design
    - _Requirements: 2.1, 2.2, 2.8, 2.9, 4.1, 4.2, 4.4, 4.5, 4.8, 5.1_

  - [x] 4.2 OWNER ACTION (agent cannot perform): Prepare the Meta_Dev_App and local secret store
    - Owner creates or confirms a Meta_Dev_App in development mode with the Owner as admin
    - Owner confirms the Facebook Page and linked Instagram professional account are the Own_Accounts to test
    - Owner chooses a token location outside the repository, such as session environment variables or the operating system credential store
    - Owner tells the agent only whether the preconditions are met, never a token or app secret
    - If a Meta_Dev_App cannot be created or used for Own_Accounts, Owner reports the blocker so it is recorded under requirement 5.6, and no posting workaround is attempted
    - _Requirements: 2.1, 4.2, 5.6_

- [x] 5. Run the check and record results
  - [x] 5.1 OWNER ACTION (agent cannot perform): Run the Eligibility_Check
    - Owner follows the procedure from task 4.1 using Read_Only_Calls only, against Own_Accounts only, and notes the run date
    - Owner redacts each Secret and each token embedded in a URL or response before sharing any output
    - Owner does not run any step that creates, schedules, edits or deletes content, and reports skipped steps with the reason
    - Owner supplies the redacted results to the agent
    - _Requirements: 2.1, 2.2, 2.3, 2.4, 2.5, 2.6, 2.7, 4.2, 4.4, 4.5, 5.1_

  - [x] 5.2 Review the supplied output for Secrets, then record it as a results block
    - Before writing anything, reject and return any output that contains an unredacted Secret or a token in a URL, and tell the Owner to revoke it (requirement 4.9)
    - Add a `### Run YYYY-MM-DD` block to the Eligibility check results section using the template, describing the token by type, expiry and at most the last four characters
    - Record steps not run with the reason, and prerequisite gaps with the observed state and the Owner action
    - _Requirements: 2.3, 2.4, 2.5, 2.6, 2.7, 2.8, 2.9, 2.10, 4.1, 4.5, 4.9_

  - [x] 5.3 Reconcile documentation findings with the check results
    - Update the Evidence value to `Check` or `Both` where the run supplied an answer
    - Resolve `Unresolved` rows the run answered
    - Mark disagreements `Conflict`, record both results, and state which one the Decision_Record relies on
    - _Requirements: 1.5, 1.6, 1.7_

  - [x] 5.4 OWNER ACTION (agent cannot perform): Revoke or delete check-only tokens
    - Owner revokes or deletes each token generated only for the Eligibility_Check and confirms the date to the agent
    - If a Secret was found in the repository, committed output or the Findings_Document, Owner revokes it before approval
    - _Requirements: 4.7, 4.9_

  - [x] 5.5 Record the token revocation in the Secret handling section
    - Record that check-only tokens were revoked or deleted and the date the Owner reported, with no token value
    - _Requirements: 4.7_

- [x] 6. Draft the Decision_Record
  - [x] 6.1 Draft the Facebook Page and Instagram platform blocks
    - Choose one outcome per platform (Go, Go with conditions, No-go) using the outcome rules in the design, where the headline is the least favourable outcome for a content type R15 requires
    - List the supporting findings with references to Source_Citations or results blocks
    - For Go with conditions, list each condition and the action that satisfies it
    - For No-go, state whether the manual planner path remains the only route for that platform
    - If a blocker was recorded under requirement 5.6, treat the affected platform as No-go or Go with conditions
    - _Requirements: 3.1, 3.2, 3.3, 3.4, 5.6_

  - [x] 6.2 Draft the shared Decision_Record blocks
    - Effect on G2: approval snapshots, scheduling, approved-media delivery, whether a time-limited public media URL is required and what that implies for the private file store
    - Effect on G3: content types per platform, partial-success reporting, duplicate-post risk on retry, and the retry and reconciliation approach each API allows
    - Token handling: expiry, renewal, and the Owner action when a token expires
    - Proposed master spec changes to R15 or Phase G as a list only, without editing the master spec
    - Open questions, each with the phase that resolves it
    - Sign-off block with the date written and Owner decision left pending
    - _Requirements: 3.5, 3.6, 3.7, 3.8, 3.9, 3.10, 5.4_

- [x] 7. Run pre-approval checks
  - [x] 7.1 Run the manual secret scan
    - Search `docs/meta-publishing-eligibility.md` and the spec folder for token-shaped strings and for "token", "secret" and "Bearer" followed by a value
    - Review `git diff` for any Secret in source files, configuration files, test fixtures, scripts, screenshots or committed output
    - Report any finding to the Owner for revocation without repeating the value, and remove it from the document
    - Add no scanning tool or script to the repository
    - _Requirements: 4.1, 4.3, 4.4, 4.6, 4.9_

  - [x] 7.2 Run the scope containment checks
    - Run `git status` and `git diff --stat` and confirm only `requirements.md`, `design.md`, `tasks.md` and `docs/meta-publishing-eligibility.md` changed
    - Confirm no file under the Web_Client, Penguin_Plank_Api, Domain, Application or Infrastructure projects, and no migration or schema change, was touched
    - Confirm `git diff` on `Steering/Penguin-Plank-Kiro-Spec.md` is empty and no Phase G checkbox moved
    - Confirm the Findings_Document states the Social Content Planner and its manual export path are unchanged
    - Confirm the capability tables, run blocks and Decision_Record are complete against the design checklist
    - _Requirements: 1.1, 1.4, 1.6, 3.1, 4.6, 5.2, 5.3, 5.4, 5.5_

- [x] 8. Owner approval
  - [x] 8.1 OWNER ACTION (agent cannot perform): Review and approve or reject the Decision_Record
    - Owner reviews the Findings_Document and records approval or rejection with the date
    - If the Owner rejects, the agent revises tasks 6.1 and 6.2 and re-runs tasks 7.1 and 7.2 before approval is requested again
    - Owner decides separately whether to check G1 in the master spec, which is outside this spec
    - _Requirements: 3.10, 3.11_

  - [x] 8.2 Record the Owner's decision in the Sign-off block
    - Record the Owner decision (`Approved` or `Rejected`), its date, and the statement that checking G1 is a separate Owner decision
    - Leave `Steering/Penguin-Plank-Kiro-Spec.md` unchanged
    - _Requirements: 3.10, 3.11, 5.4_

- [~] 9. Final checkpoint - Confirm deliverables
  - Confirm the deliverables are the four allowed files, no Secret is present, and ask the user if questions arise.

## Notes

- This spec has no Correctness Properties and no automated tests, because it produces a research document and a manual procedure. See the Testing Strategy in `design.md`.
- Tasks labelled OWNER ACTION need the Owner's accounts, machine or approval. The agent does not perform them and does not handle Secrets for them.
- Tasks 2.1 to 2.4, 4.1, 5.2, 5.3, 5.5, 6.1, 6.2 and 8.2 all edit the Findings_Document, so they run in separate waves.
- Task 5.4 must finish before the Owner approves in task 8.1.
- Each task references specific requirements for traceability.

## Task Dependency Graph

```json
{
  "waves": [
    { "id": 0, "tasks": ["1.1"] },
    { "id": 1, "tasks": ["2.1"] },
    { "id": 2, "tasks": ["2.2"] },
    { "id": 3, "tasks": ["2.3"] },
    { "id": 4, "tasks": ["2.4"] },
    { "id": 5, "tasks": ["3"] },
    { "id": 6, "tasks": ["4.1", "4.2"] },
    { "id": 7, "tasks": ["5.1"] },
    { "id": 8, "tasks": ["5.2"] },
    { "id": 9, "tasks": ["5.3"] },
    { "id": 10, "tasks": ["5.4"] },
    { "id": 11, "tasks": ["5.5"] },
    { "id": 12, "tasks": ["6.1"] },
    { "id": 13, "tasks": ["6.2"] },
    { "id": 14, "tasks": ["7.1", "7.2"] },
    { "id": 15, "tasks": ["8.1"] },
    { "id": 16, "tasks": ["8.2"] },
    { "id": 17, "tasks": ["9"] }
  ]
}
```
