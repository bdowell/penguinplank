# G2-B2 schema package (review, Owner decisions and implementation evidence)

## Owner decisions of 2026-12-15 and what is still pending

Implemented in migration `AddSocialPublishing` on branch `feature/g2-b2-publishing-schema`. The Owner's decisions are mapped here to the 14 numbered decisions of section 10 by content. Numbering rule for the whole document: "decision N" and "Owner decision N" always mean row N of the section 10 table (the evidence-consistency trigger O3 is decision 5, the attempt triggers are decision 3, the lease trigger comes from decision 2). The Owner's lettered decisions (D3, E, F) keep their letters.

| Review decision (section 10) | Status | Outcome |
|---|---|---|
| 1 Approve the eight-table schema | **DECIDED** | Implemented as written in sections 2 and 3, with the changes below |
| 2 Fencing: job row only | **DECIDED** | `CK_PublishJobs_FencingToken` (`>= 0`) and `CK_PublishJobs_AttemptRequiresToken` (attempt id set implies token above 0 and an attempt id that is not the empty guid). An active lease must name an attempt of the same job: new trigger `TR_PublishJobs_LeaseAttempt` (section 11). Reconciliation claims (existing attempt, no new row) and Owner events (token raised, attempt and lease NULL) are accepted, matching `InMemoryPublishJobStore` |
| 3 Triggers on attempts | **DECIDED** (yes) | `TR_PublishAttempts_Guard` (immutable, write-once, outcome transitions) and `TR_PublishAttempts_NoDelete` |
| 5 Optional evidence-consistency trigger O3 | **DECIDED**: deferred | Not implemented. `ApproveAsync` refuses a mismatch (`EvidenceMismatch`); revisit if script 04 is not adopted |
| 8 `Down` guard scope | **DECIDED**: any row in any of the eight tables | One guard statement first, error `50020`, before anything is dropped |
| 11 Erratum E10 | **DECIDED**: corrected | `ApprovalContentHasher` hashes `content.Remediation.ConfirmedAtUtc.UtcTicks` (column `ImageConfirmedAtUtc`), as the last field. Corrected in `docs/social-publishing-persistence.md` |
| 12 `deploy/sql/04-harden-social-publishing.sql` | **DECIDED**: separate, optional, Owner-run | Created; never auto-applied; permissions documented in the persistence document, section 13 |
| D3 invariant | **DECIDED** | Insert Pending approval, insert job, insert evidence, update to Approved, one transaction. Triggers refuse an approval inserted as Approved, a transition to Approved without a job or without evidence, a job delete and a change of a job's `ApprovalId` |
| E One active approval per draft and platform, one job per approval | **DECIDED** | Filtered unique index `UX_PublishApprovals_Live` (`State IN ('Pending', 'Approved')`) and unique `UX_PublishJobs_ApprovalId` |
| F Destination identity is ordinal | **DECIDED** | `Latin1_General_100_BIN2` on `Destination`, on every id the Domain compares ordinally and on every enum-name column; the server default collation is not relied on |
| 4 Job triggers limited to D3 (plus remote ids by conditional update only) | **PENDING** | Implemented as recommended: `TR_PublishJobs_Guard`, `TR_PublishJobs_NoDelete`, and the lease trigger the Owner added in decision 2. No trigger makes job remote ids write-once. Owner confirmation pending |
| 6 Atomicity of `RecordOutcomeAsync` with `RecordPublicationAsync` | **DECIDED (Owner, 2026-12-15) and implemented in B3** | One transaction, `IPublishJobStore.CompletePublicationAsync`; `RecordPublicationAsync` was removed from the port. See `docs/social-publishing-persistence.md` section 14 |
| 7 Owner of the `PreparedImages` row writer | **DECIDED: B3, implemented** | `IPreparedImageRecordStore` and `EfPreparedImageRecordStore` (B3). The file store (B4) writes the bytes first and then calls it |
| 9 Keep `ConnectStateHash` and `ConnectStateExpiresAtUtc` | **PENDING** | Implemented as recommended (nullable columns); Owner confirmation pending |
| 10 `PlannedLocalDateTime` as `datetime2(7)` | **PENDING** | Implemented as recommended; Owner confirmation pending |
| 13 Audit foreign keys are nullable | **PENDING** | Implemented as recommended; B3 audit writer and G2-D callers follow the NULL-id rule. Owner confirmation pending |
| 14 Apply order and window for the first real database | **PENDING** | Nothing is applied by this pull request |

Nothing in this package was applied to any development or production database. The migration was created and tested only in isolated databases created and dropped by the test infrastructure.

History: sections 0 to 10 are the pre-implementation review text, written before any code existed. Where they differ from the implementation (the fencing check, the lease trigger, the triggers on attempts, the trigger count, the claim order), the decision table at the top and sections 11 to 14 govern.

Basis: `origin/main` at `59b5e6c` (G2-B1 merged, PR #68). Sources read: `docs/social-publishing-persistence.md` (Owner decisions D1 to D8 of 2026-12-14), `.kiro/specs/social-publishing-g2` (design data model, tasks 2.2 and 2.3, requirements 4, 12, 13, 15 to 17, 23, 28), `src/PenguinPlank.Domain/Marketing/Publishing`, `src/PenguinPlank.Application/Marketing/Publishing`, `src/PenguinPlank.Infrastructure` (context, configurations, migrations, snapshot), `deploy/**`, `tests/IntegrationTests/Persistence`, `tests/UnitTests/Marketing/Publishing`.

## 0. Summary of the proposal and corrections found

| Item | Value |
|---|---|
| New tables | 8: `PreparedImages`, `MetaConnections`, `PublishApprovals`, `PublishJobs`, `PublishAttempts`, `PublishEvidence`, `DeliveryLinks`, `PublishAuditEntries` |
| Foreign keys | 9, all `NO ACTION`, no cascade. `PublishEvidence` has none to `PreparedImages`. One references an existing table (`SocialDrafts`) |
| Named check constraints | 56 |
| Indexes (besides primary keys) | 19 (8 unique or filtered unique, 11 other) |
| Triggers | 13 as implemented (3 on approvals, 3 on jobs, 2 on attempts, 2 on prepared images, 2 on evidence, 1 on audit). The optional evidence-consistency trigger O3 is DEFERRED (decision 5) |
| Migration | one, `AddSocialPublishing`, create-only (`CreateTable`, `CreateIndex`, `Sql` for triggers and the Down guard) |
| Existing tables altered | none. `SocialDrafts` is only the target of one new FK |
| Destructive operations on existing data | none |

Findings from reading the merged B1 code that change the earlier proposal in `docs/social-publishing-persistence.md`. Each is carried into the sections below.

| # | Finding | Effect |
|---|---|---|
| C1 | `InMemoryPublishJobStore.ApplyOwnerEvent` increments `FencingToken` on any job, including one never claimed (token 0, no attempt). The earlier check `(token = 0 AND attempt NULL) OR (token > 0 AND attempt NOT NULL)` would reject that write | Check becomes `CurrentAttemptId IS NULL OR FencingToken > 0` (attempt id set implies token above 0), plus `FencingToken >= 0` |
| C2 | A reconciliation claim, a take-over and an Owner event raise the job's token without creating an attempt, so after them `attempt.FencingToken` (token at its own claim) differs from the token of a later valid claim. The earlier fenced attempt update `WHERE ... FencingToken = @token` would wrongly refuse `ReconcileMatched` after a reconciliation claim | The job row is the fence. Attempt updates match `Id` and `JobId` only, after the job update succeeded in the same transaction. `PublishAttempts.FencingToken` stays an immutable historical value |
| C3 | `RecordOutcomeAsync` with `ReconcileMatched` and `RecordReconciledNoMatchAsync` overwrite an attempt whose outcome is already an uncertain one | Attempt outcome is write-once except one resolution from an uncertain outcome (`TimeoutAfterSend`, `ConnectionLostAfterSend`, `OutcomeUnknown`) to `Succeeded` or `ReconciledNoMatch` |
| C4 | `ApprovalContentHasher` hashes `Remediation.ConfirmedAtUtc`, `PreparedImage.Id`, `SourceType` and `SourceId`, and writes enums as their integer values | Erratum E10 (persistence doc 3.2) wrongly says `ImageConfirmedAtUtc` is not hashed. Not hashed: `PlannedLocalDateTime`, `SchedulingZoneId`, `FallbackOccurrence`, `CreatedBy`, the fingerprint. The numeric values of the hashed enums must be pinned by a test, in addition to their names |
| C5 | Microsoft documents that `SET XACT_ABORT` is ON by default inside a trigger ([SET XACT_ABORT](https://learn.microsoft.com/en-us/sql/t-sql/statements/set-xact-abort-transact-sql), content rephrased). A plain `THROW` in an AFTER trigger therefore rolls back the whole current transaction | Triggers use `THROW` without an explicit `ROLLBACK` (same as the ledger triggers). A rejected write dooms the entire outer transaction. Persistence doc open item 12 is answered by documentation and still proved by test T-TRG-01 |
| C6 | EF Core is 10.0.16 (`PenguinPlank.Infrastructure.csproj`). Public API `SqlServerTableBuilderExtensions.UseSqlOutputClause(TableBuilder, bool)` exists in that package. The repo snapshot already records `SqlServer:UseSqlOutputClause = false` for the two ledger tables that call only `HasTrigger` | Use `HasTrigger` for each trigger (model and snapshot consistency) and explicit `UseSqlOutputClause(false)` on every trigger-bearing table (section 4.3) |
| C7 | A reference creator's foreign-key check takes only a short shared lock on the parent row under READ COMMITTED, so `UPDLOCK` on the image row would not block it | Purge takes `XLOCK` on the `PreparedImages` row. Every reference creator (`ApproveAsync`, delivery link create) takes `UPDLOCK` on the same row first (section 5) |
| C8 | `IPreparedImageStore.SaveAsync` "creates the record", but no B2 to B4 task owns an EF writer for `PreparedImages` rows | Decision 7 |
| C9 | `DROP TABLE` removes a table's triggers | True, but as implemented `Down` still issues an explicit `DROP TRIGGER IF EXISTS` for each of the 13 triggers before the `DROP TABLE` statements, so the reversal is visible in the generated script and does not depend on that side effect |
| C10 | `ApprovalScheduleMetadata.PlannedLocalDateTime` is a `DateTime` | Store as `datetime2(7)` (lossless) instead of `datetime2(0)` |

## 1. Final proposed schema diagram

```mermaid
erDiagram
    SocialDrafts ||--o{ PublishApprovals : "DraftId FK restrict"
    PreparedImages ||--o{ PublishApprovals : "PreparedImageId FK restrict"
    PreparedImages ||--o{ DeliveryLinks : "PreparedImageId FK restrict"
    PublishApprovals ||--o| PublishJobs : "ApprovalId FK unique restrict"
    PublishApprovals ||--o| PublishEvidence : "ApprovalId FK unique restrict"
    PublishApprovals ||--o{ DeliveryLinks : "ApprovalId FK restrict"
    PublishJobs ||--o{ PublishAttempts : "JobId FK restrict"
    PublishApprovals |o--o{ PublishAuditEntries : "ApprovalId nullable FK restrict"
    PublishJobs |o--o{ PublishAuditEntries : "JobId nullable FK restrict"
    SocialDrafts {
        guid Id PK "existing table, not altered"
    }
    PreparedImages {
        guid Id PK
        nvarchar StorageKey UK "immutable, random"
        nvarchar MimeType "CK image/jpeg"
        bigint SizeBytes
        int Width
        int Height
        char Sha256 "CK lower hex 64"
        guid SourcePhotoId "no FK"
        dto PurgedAtUtc "NULL, set once"
        dto CreatedAtUtc
        dto UpdatedAtUtc
    }
    MetaConnections {
        guid Id PK
        nvarchar Route
        bit IsCurrent "filtered unique where 1"
        nvarchar FacebookState
        nvarchar InstagramState
        nvarchar GrantedScopes "names only"
        dto IssuedAtUtc
        dto ExpiresAtUtc
        dto TokenInvalidatedAtUtc
        nchar TokenLastFour "len 4"
        varbinary UserTokenCiphertext "ENCRYPTED"
        varbinary PageTokenCiphertext "ENCRYPTED"
        nvarchar PageId
        nvarchar InstagramAccountId
        binary ConnectStateHash "SHA-256, hash only"
        rowversion RowVersion
    }
    PublishApprovals {
        guid Id PK
        guid DraftId FK
        nvarchar Platform
        nvarchar State "mutable"
        nvarchar Caption "immutable content"
        guid PreparedImageId FK
        char PreparedImageSha256
        dto PlannedAtUtc
        datetime2 PlannedLocalDateTime
        char ContentHash "equals hasher output"
        nvarchar InvalidationFingerprint "versioned JSON"
        nvarchar InvalidatedTrigger "mutable, once"
        dto ApprovedAtUtc "write once"
        dto StateChangedAtUtc "mutable"
        rowversion RowVersion
    }
    PublishJobs {
        guid Id PK
        guid ApprovalId FK,UK "immutable, never deleted"
        nvarchar Status
        nvarchar HoldReason
        nvarchar RemoteContainerId
        nvarchar RemotePostId
        nvarchar RemotePostUrl "D1 nullable, stored as returned"
        bigint FencingToken
        guid CurrentAttemptId "no FK"
        dto LeaseExpiresAtUtc
        dto NextAttemptAtUtc
        dto FailedAtUtc
        dto TerminalAtUtc
        rowversion RowVersion
    }
    PublishAttempts {
        guid Id PK
        guid JobId FK
        nvarchar Destination
        int AttemptNumber "unique with JobId"
        bigint FencingToken "unique with JobId"
        dto PublishCallStartedAtUtc
        dto OutcomeRecordedAtUtc
        nvarchar Outcome
        nvarchar RemoteContainerId
        nvarchar RemotePostId
        rowversion RowVersion
    }
    PublishEvidence {
        guid Id PK
        guid ApprovalId FK,UK
        char ImageSha256
        nvarchar ImageMimeType "CK image/jpeg"
        char ApprovedContentHash
        nvarchar RemotePublicationId "set once, no FK to PreparedImages"
        dto PublishedAtUtc "set once"
    }
    DeliveryLinks {
        guid Id PK
        guid PreparedImageId FK
        guid ApprovalId FK
        binary TokenHash UK "hash only"
        dto ExpiresAtUtc
        dto RevokedAtUtc
        int ServeCount
    }
    PublishAuditEntries {
        guid Id PK
        dto OccurredAtUtc
        nvarchar ActorType
        nvarchar EventType
        guid ApprovalId FK
        guid JobId FK
        nvarchar DetailRedacted "append-only"
    }
```

Not drawn as relationships, by design: `PublishEvidence` to `PreparedImages` (no FK, requirement 28.6); `PublishJobs.CurrentAttemptId` to `PublishAttempts` (an FK would make claim and attempt insert depend on each other); `SourceId`, `SourcePhotoId`, `CreatedBy`, `ActorId` (scalar seams, as `SocialDrafts` does). Unchanged legacy tables `PublishingDrafts`, `PublishingApprovals`, `PublishingResults` have no relationship to any new table.

## 2. Table and column definitions

Conventions for every table. `Id uniqueidentifier NOT NULL` primary key (client-generated, no default). `CreatedAtUtc` and `UpdatedAtUtc` `datetimeoffset NOT NULL` from the `Entity` base class, no database default. "I" means immutable after insert. "RV" means a `rowversion` column `RowVersion` (maps to `StoreVersion.Value` as a big-endian `ulong`). All timestamp columns are `datetimeoffset` and hold UTC values written by the application from `TimeProvider`; no SQL default or `GETUTCDATE()` is used. Enum columns are `nvarchar(n)` holding the member name; `n` is the next size above the longest member name. Entities are Infrastructure `Stored*` classes (D4).

### 2.1 Enum check lists (exact member names)

Every enum check is `CK_<Table>_<Column>` with the predicate `[Column] IN (<list>)`. A NULL passes a CHECK, so nullable columns need no `IS NULL` branch. A pinning test (T-SCH-03) fails when a member is added, removed or renamed, and for the enums the approval hasher writes as integers it also pins the numeric value (C4).

| Enum (namespace) | Column length | Allowed values |
|---|---|---|
| `ApprovalState` (Domain) | 16 | `Pending`, `Approved`, `Invalidated`, `Withdrawn` |
| `PublishingPlatform` (Domain) | 16 | `Facebook`, `Instagram` |
| `PostIntent` (Domain) | 16 | `Announcement`, `HappeningNow`, `Recap` |
| `ImageRemediationKind` (Domain) | 16 | `Crop`, `Pad`, `Replace` |
| `SocialSourceType` (Domain.Marketing) | 16 | `Event`, `Product`, `Variant`, `Batch` |
| `AmbiguousOccurrence` (Domain) | 8 | `First`, `Second` |
| `InvalidationTrigger` (Domain) | 32 | `CaptionEdited`, `PhotosChanged`, `PlannedDateChanged`, `ChannelChanged`, `AvailabilityChanged`, `EventDetailsChanged`, `ProductDetailsChanged`, `StageChanged`, `SourceMissing` |
| `PublishStatus` (Domain) | 32 | `Scheduled`, `Preparing`, `Publishing`, `Published`, `Failed`, `PublishingOutcomeUnknown`, `Held`, `Cancelled` |
| `HoldReason` (Domain) | 32 | `PublishingDisabled`, `ConnectionNeedsRenewal`, `QuotaExhausted`, `QuotaReadFailed`, `MissedPost`, `StaleContent`, `ImageChecksumMismatch`, `ApprovalInvalidated`, `OwnerDisconnected`, `RetriesExhausted` |
| `AttemptOutcome` (Domain) | 32 | `Pending`, `Succeeded`, `TransientFailure`, `RateLimited`, `PlatformRejected`, `TimeoutAfterSend`, `ConnectionLostAfterSend`, `OutcomeUnknown`, `InvalidToken`, `ReconciledNoMatch` |
| `MetaRoute` (Application) | 24 | `FacebookLogin`, `InstagramLogin` |
| `ConnectionState` (Domain) | 16 | `NotConnected`, `Active`, `NeedsRenewal`, `NeedsAttention` |
| `MetaInstagramAccountType` (Application) | 16 | `Unknown`, `Business`, `Creator` |
| `MetaVisibilityStatus` (Application) | 16 | `Unknown`, `RoleUsersOnly`, `Public` |
| `PublishAuditActorType` (Application) | 16 | `Owner`, `System` |

Shared predicates. `HEX64(c)` = `LEN([c]) = 64 AND [c] COLLATE Latin1_General_100_BIN2 NOT LIKE '%[^0-9a-f]%'` (lower-case hexadecimal; the column is `char(64)`, so a shorter value is space-padded and the class test also rejects it; T-SCH-05 proves this). Hash text is stored lower-case (the Domain lower-cases it).

### 2.2 `PreparedImages` (no RV). Maps to `PreparedImageRecord`, `PreparedImageFacts`

| Column | SQL type | Null | Default | I | Domain mapping and notes |
|---|---|---|---|---|---|
| `StorageKey` | nvarchar(200) | no | none | I | File-store key. Not in `PreparedImageRecord` (internal to the file store) |
| `MimeType` | nvarchar(100) | no | none | I | `MimeType`. CK = `image/jpeg` |
| `SizeBytes` | bigint | no | none | I | `SizeBytes`. CK > 0 |
| `Width`, `Height` | int | no | none | I | CK > 0 |
| `Sha256` | char(64) | no | none | I | `Sha256`. CK `HEX64` |
| `SourcePhotoId` | uniqueidentifier | no | none | I | No FK |
| `PurgedAtUtc` | datetimeoffset | yes | NULL | once | NULL to a value once (trigger). `IsPurged` |

Checks: `CK_PreparedImages_MimeType`, `_SizeBytes`, `_Width`, `_Height`, `_Sha256` (5). Encrypted columns: none.

### 2.3 `MetaConnections` (RV). Maps to `NewMetaConnection`, `MetaConnectionView`

| Column | SQL type | Null | Default | I | Domain mapping and notes |
|---|---|---|---|---|---|
| `Route` | nvarchar(24) | no | none | | `MetaRoute`. Enum CK |
| `IsCurrent` | bit | no | 0 | | Filtered unique index gives one current row |
| `FacebookState`, `InstagramState` | nvarchar(16) | no | none | | `ConnectionState`. Enum CK each |
| `GrantedScopes` | nvarchar(2000) | no | none | | Comma-separated permission names. CK `[GrantedScopes] COLLATE Latin1_General_100_BIN2 NOT LIKE '%[^A-Za-z0-9_,]%'` (names only, so a token cannot be stored here) |
| `TokenType` | nvarchar(32) | yes | NULL | | |
| `IssuedAtUtc` | datetimeoffset | no | none | | |
| `ExpiresAtUtc`, `DataAccessExpiresAtUtc` | datetimeoffset | yes | NULL | | |
| `TokenInvalidatedAtUtc` | datetimeoffset | yes | NULL | | New. Feeds `TokenExpiryState.InvalidatedByMeta` |
| `TokenLastFour` | nchar(4) | yes | NULL | | CK `[TokenLastFour] IS NULL OR LEN([TokenLastFour]) = 4` (requirement 4.8) |
| `UserTokenCiphertext`, `PageTokenCiphertext` | varbinary(max) | yes | NULL | | **The only encrypted columns.** Data Protection output (`ProtectedToken`). Never plaintext |
| `PageId`, `InstagramAccountId` | nvarchar(64) | yes | NULL | | Identifiers, not secrets |
| `InstagramAccountType` | nvarchar(16) | no | `'Unknown'` | | Enum CK |
| `VisibilityStatus` | nvarchar(16) | no | `'Unknown'` | | Enum CK |
| `InstagramAccountTypeConfirmedAtUtc` | datetimeoffset | yes | NULL | | `OwnerConfirmations.InstagramAccountTypeConfirmedAtUtc` |
| `PagePublishingAuthorizationConfirmedAtUtc` | datetimeoffset | yes | NULL | | `OwnerConfirmations.PageAuthorizationConfirmedAtUtc` |
| `PageTwoFactorConfirmedAtUtc` | datetimeoffset | yes | NULL | | `OwnerConfirmations.TwoFactorConfirmedAtUtc` |
| `ConnectStateHash` | binary(32) | yes | NULL | | SHA-256 of the single-use connect state. No B1 port uses it (task 5.2). Decision 9 |
| `ConnectStateExpiresAtUtc` | datetimeoffset | yes | NULL | | As above |

Checks (10): the five enum CKs (`Route`, `FacebookState`, `InstagramState`, `InstagramAccountType`, `VisibilityStatus`); `CK_MetaConnections_GrantedScopes`; `CK_MetaConnections_TokenLastFour`; `CK_MetaConnections_CiphertextOnlyWhenCurrent` = `[IsCurrent] = 1 OR ([UserTokenCiphertext] IS NULL AND [PageTokenCiphertext] IS NULL)` (`SaveCurrentAsync` strips the previous connection); `CK_MetaConnections_CiphertextNotEmpty` = each ciphertext is NULL or `DATALENGTH(...) > 0`; `CK_MetaConnections_NotConnectedHasNoCiphertext` = `[FacebookState] <> 'NotConnected' OR [InstagramState] <> 'NotConnected' OR (both ciphertexts NULL)`. No immutable columns, no trigger.

### 2.4 `PublishApprovals` (RV). Maps to `ApprovalRecord`, `ApprovalSnapshot`, `ApprovalContent`, `ApprovalScheduleMetadata`

| Column | SQL type | Null | I | Domain mapping and notes |
|---|---|---|---|---|
| `DraftId` | uniqueidentifier | no | I | `DraftId`. FK to `SocialDrafts(Id)` |
| `Platform` | nvarchar(16) | no | I | `Content.Platform`. Enum CK |
| `State` | nvarchar(16) | no | **mutable** | `State`. Enum CK, transitions by trigger |
| `Caption` | nvarchar(max) | no | I | `Content.Caption` |
| `PreparedImageId` | uniqueidentifier | no | I | `Content.PreparedImage.Id`. FK to `PreparedImages(Id)` |
| `PreparedImageSha256` | char(64) | no | I | `Content.PreparedImage.Sha256`. CK `HEX64` |
| `PlannedAtUtc` | datetimeoffset | no | I | `Content.PlannedAtUtc` |
| `PlannedLocalDateTime` | datetime2(7) | no | I | `Schedule.PlannedLocalDateTime`. Display metadata, not hashed (C10) |
| `SchedulingZoneId` | nvarchar(64) | no | I | `Schedule.SchedulingZoneId`. Not hashed |
| `FallbackOccurrence` | nvarchar(8) | yes | I | `Schedule.FallbackOccurrence`. Enum CK. Not hashed |
| `PostIntent` | nvarchar(16) | yes | I | `Content.PostIntent`. Enum CK |
| `ImageRemediationKind` | nvarchar(16) | yes | I | `Content.Remediation.Kind` (NULL means none). Enum CK |
| `ImageRemediationParameters` | nvarchar(200) | no | I | `Content.Remediation.Parameters` (plain text such as `crop:x=..`). Empty string allowed |
| `ImageConfirmedAtUtc` | datetimeoffset | no | I | `Content.Remediation.ConfirmedAtUtc`. **Hashed** (C4) |
| `SourceType` | nvarchar(16) | no | I | `Content.SourceType`. Enum CK |
| `SourceId` | uniqueidentifier | no | I | `Content.SourceId`. No FK |
| `AcknowledgedWarningCodes` | nvarchar(1000) | no | I | Sorted comma-separated `SocialWarningCode` names, empty string for none. CK letters and commas only |
| `ContentHash` | char(64) | no | I | `Snapshot.ContentHash`. CK `HEX64`. Must equal `ApprovalContentHasher.Hash` of the stored columns (checked by mapper test, not SQL) |
| `InvalidationFingerprint` | nvarchar(max) | no | I | Versioned JSON of `Snapshot.Fingerprint` through an Infrastructure DTO |
| `InvalidatedTrigger` | nvarchar(32) | yes | once | `InvalidatedTrigger`. Enum CK. Set only when `State = 'Invalidated'` |
| `CreatedBy` | uniqueidentifier | no | I | `CreatedBy` |
| `ApprovedAtUtc` | datetimeoffset | yes | once | `Snapshot.ApprovedAtUtc` (the value inside the snapshot, written at the Approved step, not a new "now") |
| `StateChangedAtUtc` | datetimeoffset | no | **mutable** | `StateChangedAtUtc` |

Mutable set: `State`, `InvalidatedTrigger`, `ApprovedAtUtc` (once), `StateChangedAtUtc`, `UpdatedAtUtc`, `RowVersion`. Domain `JobId` comes from a join to `PublishJobs`. Encrypted columns: none.

Checks (12): enum CKs `Platform`, `State`, `FallbackOccurrence`, `PostIntent`, `ImageRemediationKind`, `SourceType`, `InvalidatedTrigger` (7); `_PreparedImageSha256`, `_ContentHash` (`HEX64`); `_AcknowledgedWarningCodes` = `NOT LIKE '%[^A-Za-z,]%'` (binary collation); `_ApprovedAtMatchesState` = `([State] = 'Pending' AND [ApprovedAtUtc] IS NULL) OR ([State] = 'Approved' AND [ApprovedAtUtc] IS NOT NULL) OR [State] IN ('Invalidated','Withdrawn')` (an approval Invalidated or Withdrawn straight from Pending has no `ApprovedAtUtc`; one that was Approved first keeps it); `_InvalidatedTriggerMatchesState` = `([State] = 'Invalidated') = ([InvalidatedTrigger] IS NOT NULL)` written as an explicit OR of both branches.

### 2.5 `PublishJobs` (RV). Maps to `PublishJobRecord`

| Column | SQL type | Null | Default | I | Domain mapping and notes |
|---|---|---|---|---|---|
| `ApprovalId` | uniqueidentifier | no | none | I | `ApprovalId`. FK to `PublishApprovals(Id)`, unique. Platform comes from the join |
| `Status` | nvarchar(32) | no | none | | `Status`. Enum CK |
| `HoldReason` | nvarchar(32) | yes | NULL | | `HoldReason`. Enum CK |
| `RemoteContainerId`, `RemotePostId` | nvarchar(128) | yes | NULL | write-once by conditional UPDATE | |
| `RemotePostUrl` | nvarchar(2048) | yes | NULL | write-once by conditional UPDATE | **D1.** The URL as the platform returned it or the Owner entered; never derived from the post id; kept regardless of image retention |
| `ContainerReadyAtUtc` | datetimeoffset | yes | NULL | | |
| `FencingToken` | bigint | no | 0 | | Incremented by claim, reconciliation claim, take-over and Owner events |
| `CurrentAttemptId` | uniqueidentifier | yes | NULL | | No FK (see section 1) |
| `ClaimedAtUtc`, `LeaseExpiresAtUtc` | datetimeoffset | yes | NULL | | |
| `NextAttemptAtUtc` | datetimeoffset | yes | NULL | | |
| `FailedAtUtc` | datetimeoffset | yes | NULL | | Set on Failed, cleared otherwise |
| `TerminalAtUtc` | datetimeoffset | yes | NULL | | Set on Published or Cancelled |
| `LastErrorRedacted` | nvarchar(2000) | yes | NULL | | Redactor output only |

Checks (9): `_Status`, `_HoldReason` (enum); `_FencingToken` = `[FencingToken] >= 0`; `_AttemptRequiresToken` = `[CurrentAttemptId] IS NULL OR ([FencingToken] > 0 AND [CurrentAttemptId] <> '00000000-0000-0000-0000-000000000000')` (C1, Owner decision 2; a lease that names no valid attempt of the same job is refused by trigger 5b); `_HoldReasonMatchesStatus` = `([Status] = 'Held' AND [HoldReason] IS NOT NULL) OR ([Status] <> 'Held' AND [HoldReason] IS NULL)` (confirmed against `InMemoryPublishJobStore.ApplyStatus` and `ApproveAsync`; if a B3 path needs Held without a reason, relax this one check); `_LeasePair` = both lease columns NULL or both set; `_PublishedHasRemoteReference` = `[Status] <> 'Published' OR [RemotePostId] IS NOT NULL OR [RemotePostUrl] IS NOT NULL`; `_TerminalAtMatchesStatus` = `([Status] IN ('Published','Cancelled')) = ([TerminalAtUtc] IS NOT NULL)` as an explicit OR; `_FailedAtMatchesStatus` = `([Status] = 'Failed') = ([FailedAtUtc] IS NOT NULL)` as an explicit OR. Dropped from the design: `ClaimId` (duplicates `CurrentAttemptId`).

### 2.6 `PublishAttempts` (RV). Maps to `PublishAttemptRecord`

| Column | SQL type | Null | Default | I | Domain mapping and notes |
|---|---|---|---|---|---|
| `JobId` | uniqueidentifier | no | none | I | FK to `PublishJobs(Id)`. `Platform` via join job to approval |
| `Destination` | nvarchar(64) | no | none | I | Page id or Instagram account id at claim time (E1) |
| `AttemptNumber` | int | no | none | I | Job-wide, `MAX + 1` under the job row lock. CK >= 1 |
| `FencingToken` | bigint | no | none | I | Job token issued by this claim. CK > 0. Not used as a write fence (C2) |
| `StartedAtUtc` | datetimeoffset | no | none | I | |
| `PublishCallStartedAtUtc` | datetimeoffset | yes | NULL | once | |
| `OutcomeRecordedAtUtc`, `CompletedAtUtc` | datetimeoffset | yes | NULL | | Set together |
| `Outcome` | nvarchar(32) | no | `'Pending'` | | Enum CK, transitions per C3 |
| `RemoteContainerId`, `RemotePostId` | nvarchar(128) | yes | NULL | once | |
| `DetailRedacted` | nvarchar(2000) | yes | NULL | | |

Checks (7): `_Outcome` (enum); `_AttemptNumber` (>= 1); `_FencingToken` (> 0); `_DestinationNotBlank` = `LEN(LTRIM(RTRIM([Destination]))) > 0`; `_OutcomeRecordedMatchesOutcome` = `([Outcome] = 'Pending') = ([OutcomeRecordedAtUtc] IS NULL)` as an explicit OR; `_CompletedMatchesRecorded` = `([CompletedAtUtc] IS NULL) = ([OutcomeRecordedAtUtc] IS NULL)` as an explicit OR; `_UncertainAfterSendHasCallStart` = `[Outcome] NOT IN ('TimeoutAfterSend','ConnectionLostAfterSend') OR [PublishCallStartedAtUtc] IS NOT NULL` (from `OutcomeEventPairing.Uncertain`). `OutcomeUnknown` is excluded because a take-over can set it on an attempt reached without a recorded call.

### 2.7 `PublishEvidence` (no RV). Maps to `PublishEvidenceRecord`, `PublishEvidence`

| Column | SQL type | Null | I | Domain mapping and notes |
|---|---|---|---|---|
| `ApprovalId` | uniqueidentifier | no | I | FK to `PublishApprovals(Id)`, unique. **No FK to `PreparedImages`.** `Platform` via join |
| `ImageSha256` | char(64) | no | I | CK `HEX64` |
| `ImageWidth`, `ImageHeight` | int | no | I | CK > 0 |
| `ImageSizeBytes` | bigint | no | I | CK > 0 |
| `ImageMimeType` | nvarchar(100) | no | I | `MimeType`. CK = `image/jpeg` (requirement 12.15) |
| `ApprovedContentHash` | char(64) | no | I | CK `HEX64`. E3 |
| `RemotePublicationId` | nvarchar(128) | yes | once | NULL to a value once |
| `PublishedAtUtc` | datetimeoffset | yes | once | Set with `RemotePublicationId` |

Checks (7): `_ImageMimeType`, `_ImageSha256`, `_ApprovedContentHash`, `_ImageWidth`, `_ImageHeight`, `_ImageSizeBytes`, `_PublicationPair` = both publication columns NULL or both set. Container id, post id and post URL are not stored here (requirement 12.15, D1).

### 2.8 `DeliveryLinks` (no RV). Maps to `DeliveryLinkRecord`, `NewDeliveryLink`

| Column | SQL type | Null | Default | I | Domain mapping and notes |
|---|---|---|---|---|---|
| `PreparedImageId` | uniqueidentifier | no | none | I | FK to `PreparedImages(Id)` |
| `ApprovalId` | uniqueidentifier | no | none | I | FK to `PublishApprovals(Id)` |
| `TokenHash` | binary(32) | no | none | I | `DeliveryTokenHash`. Unique. Hash only; the token is never stored |
| `IssuedAtUtc`, `ExpiresAtUtc` | datetimeoffset | no | none | I | |
| `RevokedAtUtc` | datetimeoffset | yes | NULL | once (conditional UPDATE) | `State.IsRevoked` |
| `ServeCount` | int | no | 0 | | `ServeCount + 1` in one statement |

Checks (3): `_ExpiresAfterIssued` (`[ExpiresAtUtc] > [IssuedAtUtc]`), `_ServeCount` (>= 0), `_RevokedNotBeforeIssued` (`[RevokedAtUtc] IS NULL OR [RevokedAtUtc] >= [IssuedAtUtc]`). `State.IsImagePurged` comes from the joined image. No trigger.

### 2.9 `PublishAuditEntries` (no RV). Maps to `PublishAuditEntry`

| Column | SQL type | Null | I | Domain mapping and notes |
|---|---|---|---|---|
| `OccurredAtUtc` | datetimeoffset | no | I | |
| `ActorType` | nvarchar(16) | no | I | Enum CK |
| `ActorId` | uniqueidentifier | yes | I | |
| `EventType` | nvarchar(64) | no | I | No enum CK (the event set grows in G2-D to G2-F). CK not blank |
| `ApprovalId` | uniqueidentifier | yes | I | FK to `PublishApprovals(Id)` |
| `JobId` | uniqueidentifier | yes | I | FK to `PublishJobs(Id)` |
| `DetailRedacted` | nvarchar(2000) | no | I | Redactor output only |
| `OwnerAuthorizationRef` | nvarchar(200) | yes | I | `OwnerAuthorizationReference` |

Checks (3): `_ActorType`, `_OwnerHasActor` = `[ActorType] <> 'Owner' OR [ActorId] IS NOT NULL`, `_EventTypeNotBlank`. Every column is immutable; there is no mutable set.

### 2.10 Encrypted-column summary

Exactly two columns hold ciphertext: `MetaConnections.UserTokenCiphertext` and `MetaConnections.PageTokenCiphertext` (`varbinary(max)`, Data Protection output only). Hash-only columns: `MetaConnections.ConnectStateHash`, `DeliveryLinks.TokenHash`. Plain but allowed by requirement 4.8: `MetaConnections.TokenLastFour`. No other table can hold a secret; the audit interceptor writes property names only.

## 3. Indexes, foreign keys and constraints

### 3.1 Indexes

| Table | Name | Definition | Purpose |
|---|---|---|---|
| `PreparedImages` | `UX_PreparedImages_StorageKey` | unique (`StorageKey`) | One row per stored file key |
| `PreparedImages` | `IX_PreparedImages_Unpurged` | (`CreatedAtUtc`) where `PurgedAtUtc IS NULL` | `ListCandidatesAsync` scan of unpurged images |
| `MetaConnections` | `UX_MetaConnections_Current` | unique (`IsCurrent`) where `IsCurrent = 1` | At most one current connection |
| `PublishApprovals` | `UX_PublishApprovals_Live` | unique (`DraftId`, `Platform`) where `State IN ('Pending','Approved')` | One live approval per draft and platform (requirement 12.2); `GetLiveAsync` |
| `PublishApprovals` | `IX_PublishApprovals_DraftId_Platform` | (`DraftId`, `Platform`, `CreatedAtUtc`) | `ListByDraftAsync`, FK support for `DraftId` |
| `PublishApprovals` | `IX_PublishApprovals_PreparedImageId` | (`PreparedImageId`) | FK support, purge reference check |
| `PublishJobs` | `UX_PublishJobs_ApprovalId` | unique (`ApprovalId`) | One job per approval; `GetJobByApprovalAsync` |
| `PublishJobs` | `IX_PublishJobs_Status_NextAttemptAtUtc` | (`Status`, `NextAttemptAtUtc`) | Scheduler scan for due Scheduled jobs (design) |
| `PublishJobs` | `IX_PublishJobs_LeaseExpiresAtUtc` | (`LeaseExpiresAtUtc`) where `LeaseExpiresAtUtc IS NOT NULL` | Expired-lease sweep for take-over |
| `PublishAttempts` | `UX_PublishAttempts_JobId_AttemptNumber` | unique (`JobId`, `AttemptNumber`) | Attempt numbering backstop; `GetAttemptHistoryAsync` |
| `PublishAttempts` | `UX_PublishAttempts_JobId_FencingToken` | unique (`JobId`, `FencingToken`) | One claim, one attempt |
| `PublishAttempts` | `IX_PublishAttempts_Outstanding` | (`JobId`) where `PublishCallStartedAtUtc IS NOT NULL AND OutcomeRecordedAtUtc IS NULL` | Outstanding publish call scan (`HasOutstandingPublishCall`) |
| `PublishEvidence` | `UX_PublishEvidence_ApprovalId` | unique (`ApprovalId`) | One evidence row per approval |
| `DeliveryLinks` | `UX_DeliveryLinks_TokenHash` | unique (`TokenHash`) | `FindByTokenHashAsync` |
| `DeliveryLinks` | `IX_DeliveryLinks_ExpiresAtUtc` | (`ExpiresAtUtc`) | Expiry sweep (design) |
| `DeliveryLinks` | `IX_DeliveryLinks_PreparedImageId` | (`PreparedImageId`) | FK support, purge reference check |
| `DeliveryLinks` | `IX_DeliveryLinks_ApprovalId` | (`ApprovalId`) | `RevokeForApprovalAsync`, FK support |
| `PublishAuditEntries` | `IX_PublishAuditEntries_ApprovalId_OccurredAtUtc` | (`ApprovalId`, `OccurredAtUtc`) | `ListForApprovalAsync` (design) |
| `PublishAuditEntries` | `IX_PublishAuditEntries_JobId_OccurredAtUtc` | (`JobId`, `OccurredAtUtc`) | `ListForJobAsync` |

All filtered indexes need `QUOTED_IDENTIFIER ON` on every writing connection. SqlClient defaults to ON, and `deploy/Apply-Migrations.ps1` already runs `sqlcmd -I`. No covering `INCLUDE` list is proposed: every table is small (single-owner workload) and the filtered indexes already narrow the hot scans.

### 3.2 Foreign keys (all `NO ACTION`, test T-SCH-04 asserts `delete_referential_action = 0` for every FK on the eight tables)

| FK | Referenced | Notes |
|---|---|---|
| `FK_PublishApprovals_SocialDrafts_DraftId` | `SocialDrafts(Id)` | The only reference to an existing table |
| `FK_PublishApprovals_PreparedImages_PreparedImageId` | `PreparedImages(Id)` | |
| `FK_PublishJobs_PublishApprovals_ApprovalId` | `PublishApprovals(Id)` | Unique |
| `FK_PublishAttempts_PublishJobs_JobId` | `PublishJobs(Id)` | |
| `FK_PublishEvidence_PublishApprovals_ApprovalId` | `PublishApprovals(Id)` | Unique. No FK to `PreparedImages` |
| `FK_DeliveryLinks_PreparedImages_PreparedImageId` | `PreparedImages(Id)` | |
| `FK_DeliveryLinks_PublishApprovals_ApprovalId` | `PublishApprovals(Id)` | |
| `FK_PublishAuditEntries_PublishApprovals_ApprovalId` | `PublishApprovals(Id)` | Nullable. An audit row for an approval that failed to insert must use a NULL id |
| `FK_PublishAuditEntries_PublishJobs_JobId` | `PublishJobs(Id)` | Nullable |

### 3.3 Check constraints

56 named checks, listed per table in section 2 (5 + 10 + 12 + 9 + 7 + 7 + 3 + 3). The specific ones the brief names: fencing token above 0 when an attempt id is set (`CK_PublishJobs_AttemptRequiresToken`, C1); `TokenLastFour` length 4 (`CK_MetaConnections_TokenLastFour`); `MimeType = 'image/jpeg'` on both `PreparedImages` and `PublishEvidence`; hash formats (`HEX64`) on `Sha256`, `PreparedImageSha256`, `ContentHash`, `ImageSha256`, `ApprovedContentHash`; `TokenHash` is `binary(32)` by type.

## 4. Triggers

### 4.1 Rules common to all triggers

- Every trigger begins with `SET NOCOUNT ON`, performs no DML and returns no result set. EF reads the affected-row count; a trigger that ran DML with `NOCOUNT OFF` could add to it.
- Every rule is set-based over `inserted` and `deleted` joined on `Id`. No scalar variable is assigned from `inserted` or `deleted`, so a multi-row statement is checked row by row. A changed `Id` cannot be matched; the update triggers refuse it with `(SELECT COUNT(*) FROM inserted) <> (SELECT COUNT(*) FROM inserted JOIN deleted ON deleted.Id = inserted.Id)`.
- Null-safe column comparison uses `NOT EXISTS (SELECT i.A, i.B, ... INTERSECT SELECT d.A, d.B, ...)`. `INTERSECT` treats NULLs as equal and works with `nvarchar(max)`. `rowversion` and `UpdatedAtUtc` are left out of the compared list. Text columns are compared as `CAST(column AS varbinary(max))` on both sides, because `<>`, `=` and `INTERSECT` on text ignore trailing spaces and, on a column without a binary collation (`Caption`, `ImageRemediationParameters`, `InvalidationFingerprint`, `DetailRedacted`), ignore case, so a case-only or trailing-space rewrite of a protected value would otherwise pass. `CAST(NULL AS varbinary(max))` is NULL, so the form stays null-safe. The hash columns are `char(64)` (a trailing space cannot be stored) and their hex check refuses a case change.
- Errors are raised with `THROW` and a fixed message without row data. Because `XACT_ABORT` is ON inside a trigger (C5), the whole current transaction is rolled back and the batch ends; no explicit `ROLLBACK` is written. Error numbers: `50001` append-only or never deleted (same number as the existing ledger triggers), `50010` immutable column changed, `50011` illegal state change, `50012` write-once column changed, `50013` approval lifecycle (D3), `50020` migration `Down` guard.
- Triggers are created with `migrationBuilder.Sql("EXEC(N'CREATE TRIGGER ...');")` as `20261203153147_AddLedgerAppendOnlyTriggers` does, because `CREATE TRIGGER` must be first in its batch and idempotent scripts wrap migrations in `IF ... BEGIN ... END`. Single quotes inside the text are doubled by one helper so each trigger is authored once as plain SQL.
- The runtime login keeps `INSERT`, `UPDATE` and `DELETE` through `db_datawriter` today, so the triggers are the first line of defence until the optional script of section 8 is adopted. `TRUNCATE TABLE` is not blocked by DML triggers (it needs `ALTER`, which the runtime login lacks).

### 4.2 Trigger list

| # | Trigger | Table | Timing and events | Rule enforced |
|---|---|---|---|---|
| 1 | `TR_PublishApprovals_NoInsertApproved` | `PublishApprovals` | AFTER INSERT | Reject (50013) any inserted row with `State <> 'Pending'`, or with `ApprovedAtUtc` or `InvalidatedTrigger` set. This is half of D3: there is no insert as Approved |
| 2 | `TR_PublishApprovals_Guard` | `PublishApprovals` | AFTER UPDATE | (a) Key unchanged (50010). (b) Immutable columns unchanged (50010): `DraftId`, `Platform`, `Caption`, `PreparedImageId`, `PreparedImageSha256`, `PlannedAtUtc`, `PlannedLocalDateTime`, `SchedulingZoneId`, `FallbackOccurrence`, `PostIntent`, `ImageRemediationKind`, `ImageRemediationParameters`, `ImageConfirmedAtUtc`, `SourceType`, `SourceId`, `AcknowledgedWarningCodes`, `ContentHash`, `InvalidationFingerprint`, `CreatedBy`, `CreatedAtUtc`. (c) State change only `Pending -> {Approved, Invalidated, Withdrawn}` or `Approved -> {Invalidated, Withdrawn}` (50011); Invalidated and Withdrawn are terminal (requirement 13.8 "never revive"). (d) `ApprovedAtUtc` and `InvalidatedTrigger` once set never change, and `ApprovedAtUtc` is first set only by the `Pending -> Approved` change (50012). (e) **D3:** a row that becomes `Approved` must already have a `PublishJobs` row and a `PublishEvidence` row (50013) |
| 3 | `TR_PublishApprovals_NoDelete` | `PublishApprovals` | INSTEAD OF DELETE | `THROW 50001` for any delete |
| 4 | `TR_PublishJobs_Guard` | `PublishJobs` | AFTER UPDATE | `Id`, `ApprovalId`, `CreatedAtUtc` cannot change (50010). With the unique FK and trigger 5, the job an Approved approval requires can never be reassigned |
| 5 | `TR_PublishJobs_NoDelete` | `PublishJobs` | INSTEAD OF DELETE | `THROW 50001` for any delete. The design says a job is never deleted; withdrawal sets `Cancelled` |
| 6 | `TR_PreparedImages_Guard` | `PreparedImages` | AFTER UPDATE | Every column except `PurgedAtUtc`, `UpdatedAtUtc` unchanged (50010). `PurgedAtUtc` may change only from NULL to a value; once set it cannot change or clear (50012) |
| 7 | `TR_PreparedImages_NoDelete` | `PreparedImages` | INSTEAD OF DELETE | `THROW 50001` |
| 5b | `TR_PublishJobs_LeaseAttempt` (added by Owner decision 2) | `PublishJobs` | AFTER INSERT, UPDATE | A row with `LeaseExpiresAtUtc` set must name a `CurrentAttemptId` that exists in `PublishAttempts` with the same `JobId` (50014). Set-based. A job with a NULL lease (owner events, takeover, after an outcome) is not constrained |
| 8 | `TR_PublishEvidence_Guard` | `PublishEvidence` | AFTER UPDATE | Image columns, `ApprovedContentHash`, `ApprovalId`, `CreatedAtUtc` unchanged (50010). `RemotePublicationId` and `PublishedAtUtc` change only from NULL to a value, once (50012) |
| 9 | `TR_PublishEvidence_NoDelete` | `PublishEvidence` | INSTEAD OF DELETE | `THROW 50001` |
| 10 | `TR_PublishAuditEntries_AppendOnly` | `PublishAuditEntries` | INSTEAD OF UPDATE, DELETE | `THROW 50001`, same pattern as the ledger triggers |
| O1 | `TR_PublishAttempts_Guard` (Owner decision 3: implemented) | `PublishAttempts` | AFTER UPDATE | `JobId`, `Destination`, `AttemptNumber`, `FencingToken`, `StartedAtUtc`, `CreatedAtUtc` immutable (50010); `PublishCallStartedAtUtc`, `RemoteContainerId`, `RemotePostId` write-once (50012); `Outcome` transition only `Pending -> any other value` or `{TimeoutAfterSend, ConnectionLostAfterSend, OutcomeUnknown} -> {Succeeded, ReconciledNoMatch}` (50011), per C3 |
| O2 | `TR_PublishAttempts_NoDelete` (Owner decision 3: implemented) | `PublishAttempts` | INSTEAD OF DELETE | `THROW 50001` |
| O3 | `TR_PublishEvidence_ConsistentInsert` (DEFERRED by decision 5, not implemented) | `PublishEvidence` | AFTER INSERT | The row's `ImageSha256` equals the approval's `PreparedImageSha256`, `ApprovedContentHash` equals the approval's `ContentHash`, and the approval is `Pending` (50013) |

Triggers 1 to 10 are required by task 2.2 and D3 (task 2.2 lists approvals, audit, prepared images and evidence; trigger 4 and 5 are the D3 "never deleted or reassigned" rule). O1 to O3 go beyond D5 ("no extra triggers on jobs and attempts") and need the Owner's answer in decisions 3 and 5. Delivery links get no trigger; hardening for them is the optional permission script.

### 4.3 Multi-row correctness, shown for the D3 trigger

```sql
CREATE TRIGGER [dbo].[TR_PublishApprovals_Guard] ON [dbo].[PublishApprovals] AFTER UPDATE AS
BEGIN
    SET NOCOUNT ON;
    IF (SELECT COUNT(*) FROM inserted) <> (SELECT COUNT(*) FROM inserted AS i INNER JOIN deleted AS d ON d.Id = i.Id)
        THROW 50010, N'PublishApprovals: the key cannot change.', 1;

    IF EXISTS (SELECT 1 FROM inserted AS i INNER JOIN deleted AS d ON d.Id = i.Id
               WHERE NOT EXISTS (SELECT i.DraftId, i.Platform, i.Caption, i.PreparedImageId /* ...every immutable column... */
                                 INTERSECT
                                 SELECT d.DraftId, d.Platform, d.Caption, d.PreparedImageId /* ... */))
        THROW 50010, N'PublishApprovals: immutable columns cannot change.', 1;

    IF EXISTS (SELECT 1 FROM inserted AS i INNER JOIN deleted AS d ON d.Id = i.Id
               WHERE i.State <> d.State
                 AND NOT ((d.State = N'Pending'  AND i.State IN (N'Approved', N'Invalidated', N'Withdrawn'))
                       OR (d.State = N'Approved' AND i.State IN (N'Invalidated', N'Withdrawn'))))
        THROW 50011, N'PublishApprovals: this state change is not allowed.', 1;

    IF EXISTS (SELECT 1 FROM inserted AS i INNER JOIN deleted AS d ON d.Id = i.Id
               WHERE (d.ApprovedAtUtc IS NOT NULL AND (i.ApprovedAtUtc IS NULL OR i.ApprovedAtUtc <> d.ApprovedAtUtc))
                  OR (d.InvalidatedTrigger IS NOT NULL AND (i.InvalidatedTrigger IS NULL OR i.InvalidatedTrigger <> d.InvalidatedTrigger))
                  OR (d.ApprovedAtUtc IS NULL AND i.ApprovedAtUtc IS NOT NULL
                      AND NOT (d.State = N'Pending' AND i.State = N'Approved')))
        THROW 50012, N'PublishApprovals: a write-once column changed.', 1;

    IF EXISTS (SELECT 1 FROM inserted AS i INNER JOIN deleted AS d ON d.Id = i.Id
               WHERE i.State = N'Approved' AND d.State <> N'Approved'
                 AND (NOT EXISTS (SELECT 1 FROM dbo.PublishJobs AS j WHERE j.ApprovalId = i.Id)
                   OR NOT EXISTS (SELECT 1 FROM dbo.PublishEvidence AS e WHERE e.ApprovalId = i.Id)))
        THROW 50013, N'PublishApprovals: an approval needs its job and evidence before it is Approved.', 1;
END
```

The job and evidence rows inserted earlier in the same transaction are visible to the trigger, so the D3 sequence passes inside one transaction; the same `UPDATE` run alone, with no job, is refused. A multi-row `UPDATE` that makes ten approvals Approved is refused if any one lacks its job. The other triggers follow the same shape: `TR_PreparedImages_Guard` compares the eight immutable columns with `INTERSECT` and tests `d.PurgedAtUtc IS NOT NULL AND (i.PurgedAtUtc IS NULL OR i.PurgedAtUtc <> d.PurgedAtUtc)`; the `NoDelete` and `AppendOnly` triggers are the ledger pattern (`INSTEAD OF ... AS BEGIN THROW 50001, N'<Table> is append-only: rows cannot be updated or deleted.', 1; END`).

### 4.4 D3 sequence and why there is no circular insert

Within one transaction: insert the approval as `Pending` (trigger 1 allows it), insert the job (FK to the existing approval row), insert the evidence row (same), update the approval to `Approved` (trigger 2 checks job and evidence exist). After commit: the approval cannot be deleted (trigger 3), cannot lose its job (triggers 4, 5 and the unique FK), cannot lose its evidence (trigger 9), and cannot return to `Pending` (trigger 2(c)). A failure after the approval insert rolls back all three inserts (section 5, `ApproveAsync`). Test T-D3-01 to T-D3-05 prove each step.

### 4.5 EF Core compatibility (OUTPUT clause)

SQL Server rejects a DML statement that has an `OUTPUT` clause without `INTO` when the target table has an enabled trigger for that action (error 334). EF Core 8 and later use such an `OUTPUT` clause by default to read back generated values such as `rowversion`.

- Version in this repo: `Microsoft.EntityFrameworkCore.SqlServer` 10.0.16 (`src/PenguinPlank.Infrastructure/PenguinPlank.Infrastructure.csproj`), `Microsoft.EntityFrameworkCore.Design` 10.0.16, model snapshot `ProductVersion` 10.0.16.
- API, confirmed in the 10.0.16 package documentation: `TableBuilder.UseSqlOutputClause(bool)` (`SqlServerTableBuilderExtensions`). Repo precedent: `Inventory/InventoryMovementConfiguration.cs` and `InventoryMovementLineConfiguration.cs` call `table.HasTrigger(name)`, and the snapshot then holds `HasAnnotation("SqlServer:UseSqlOutputClause", false)` for both tables, so the convention already switches the clause off for a table that declares a trigger. `InventoryLedgerSchemaTests` writes to those tables through EF, which is the existing proof.
- Required configuration for B2, on every trigger-bearing table (`PublishApprovals`, `PublishJobs`, `PreparedImages`, `PublishEvidence`, `PublishAuditEntries`, and `PublishAttempts` if O1 is accepted): `builder.ToTable(name, table => { table.HasTrigger("TR_..."); /* one call per trigger */ table.UseSqlOutputClause(false); })`. `HasTrigger` keeps the model and snapshot honest; the explicit `UseSqlOutputClause(false)` removes reliance on the convention. The setting is table-wide although SQL Server's rule is per action; the cost is one extra `SELECT` per insert or update on those five tables.
- Resulting EF behaviour: `INSERT` or `UPDATE` followed by `SELECT [RowVersion] FROM [T] WHERE @@ROWCOUNT = 1 AND [Id] = @p`. `ExecuteUpdateAsync`, `ExecuteDeleteAsync` and raw SQL never use `OUTPUT` and are unaffected. Tables without triggers (`MetaConnections`, `DeliveryLinks`, and `PublishAttempts` if O1 is declined) keep the default.
- Tests: T-EF-01 (an EF `SaveChanges` insert and update succeed on each trigger table and return a `RowVersion` where one exists), T-EF-02 (the model reports the OUTPUT clause as not used for those tables), T-EF-03 (a rejected EF write surfaces as `DbUpdateException` with `SqlException.Number` equal to the trigger number, and the connection is usable afterwards on a new transaction).

## 5. Transaction boundaries

### 5.1 Rules for every composite operation

| Rule | Statement |
|---|---|
| R1 Transaction ownership | The store joins `Database.CurrentTransaction` if one exists and otherwise begins its own, at the default `READ COMMITTED` (no `READ_COMMITTED_SNAPSHOT` anywhere in the repo). When it joins, it never commits, and it creates an EF savepoint so a refusal after a partial write (for example `LeaseLost` at statement 2) undoes only its own writes. A trigger error dooms the whole outer transaction (C5) and is not handled |
| R2 Lock order | `PreparedImages` row, then `PublishApprovals`, then `PublishJobs` row, then `PublishAttempts`, `PublishEvidence`, `DeliveryLinks`. Every write to an attempt takes the job row first, so attempt and history reads made under the job lock cannot change underneath a decision |
| R3 Time | Callers pass `nowUtc` from `TimeProvider`. SQL never calls `GETUTCDATE()` |
| R4 Fence predicate F | `j.Id = @job AND j.FencingToken = @tok AND j.CurrentAttemptId = @att AND @tok > 0 AND @att <> '00000000-0000-0000-0000-000000000000'` on the job update. Zero rows then re-read: no job gives `NotFound`, otherwise `LeaseLost` (or a more specific result named per operation) |
| R5 Rows affected | Taken from `ExecuteUpdateAsync` or `ExecuteSqlInterpolatedAsync`. Never inferred from EF's change tracker |
| R6 Errors | 2601 and 2627 map to the unique-index outcome of the operation; 547 on `PublishApprovals.DraftId` is an invariant violation (the B1 `ApproveOutcome` has no "draft missing" value), raised as an exception; trigger errors propagate |
| R7 Fault injection | Test-only `DbCommandInterceptor` that throws `InjectedFailureException` when a command text matches a marker (for example `INSERT INTO [PublishJobs]`). No production hook |
| R8 Retry strategy | None is configured today (`Api/Composition/ServiceCollectionExtensions.cs` line 297 `UseSqlServer(connectionString)`). Composite stores still run inside `CreateExecutionStrategy().ExecuteAsync` as `EfTransactionRunner` does, so adding retries later is safe |

### 5.2 Operations

**`ApproveAsync(NewApproval)`**, one transaction.
1. `SELECT Sha256, MimeType, SizeBytes, Width, Height, PurgedAtUtc FROM PreparedImages WITH (UPDLOCK, ROWLOCK) WHERE Id = @image`. No row or `PurgedAtUtc` set: roll back, `PreparedImageUnavailable`. Facts differ from `Evidence`: `EvidenceMismatch`.
2. `INSERT PublishApprovals` with `State = 'Pending'`, `ApprovedAtUtc` NULL. 2601 on `UX_PublishApprovals_Live`: roll back, `LiveApprovalExists`. 2627 on the key: `DuplicateId`.
3. `INSERT PublishJobs` (`Status` and `HoldReason` from the request, `FencingToken` 0, `CurrentAttemptId` NULL).
4. `INSERT PublishEvidence` (image facts from the locked image row, `ApprovedContentHash = snapshot.ContentHash`).
5. `UPDATE PublishApprovals SET State = 'Approved', ApprovedAtUtc = @snapshotApprovedAt, StateChangedAtUtc = @now, UpdatedAtUtc = @now WHERE Id = @id AND State = 'Pending'`. Rows must be 1, otherwise throw (programming error). Trigger 2 checks the job and evidence.
6. COMMIT. Return the record built from the written values.
Isolation: READ COMMITTED; the `UPDLOCK` on the image row and the unique index are the guards. Statements 2 to 4 may be one `SaveChanges` (EF orders by FK); statement 5 is `ExecuteUpdateAsync`. Tests: `ApproveAsync_FailureAfterApprovalInsert_LeavesNoRowsAsync` (injected failure on the job insert and on the evidence insert); `ApproveAsync_TwoConcurrentCallsForSameDraftAndPlatform_ExactlyOneApprovedAsync`; `ApproveAsync_RawApprovedWithoutJob_IsRefusedByTriggerAsync`; and every `PublishingApprovalStoreContractTests` method through the SQL harness.

**`TryClaimAsync(ClaimRequest)`**, one transaction. **Implementation note (B2, trigger 5b): step 3 (insert the attempt) must run before step 2 (update the job row), because a job that holds a lease must name an existing attempt of the same job. Take the job row lock first with an `UPDLOCK` read so attempt numbering stays serialised.**
1. `SELECT Status, FencingToken, LeaseExpiresAtUtc, NextAttemptAtUtc, RowVersion FROM PublishJobs WHERE Id = @job` (plain read). No row: `NotFound`. Lease not past `request.NowUtc`: `LeaseHeld`. `NextAttemptAtUtc` in the future: `NotDue`. `PublishStatusMachine.Apply(status, ClaimEvent)` has no new status: `IllegalTransition`.
2. `UPDATE PublishJobs SET Status = @new, HoldReason = NULL, FencingToken = FencingToken + 1, CurrentAttemptId = @attempt, ClaimedAtUtc = @now, LeaseExpiresAtUtc = @now + @lease, UpdatedAtUtc = @now WHERE Id = @job AND RowVersion = @observed`. Zero rows: roll back, re-read once and report the classification of step 1 (typically `LeaseHeld`); no automatic retry.
3. `INSERT PublishAttempts (Id = @attempt, JobId, Destination, AttemptNumber = (SELECT ISNULL(MAX(AttemptNumber), 0) + 1 FROM PublishAttempts WHERE JobId = @job), FencingToken = @observedToken + 1, StartedAtUtc = @now, Outcome = 'Pending')`. The job row lock from statement 2 serialises numbering; the two unique indexes are the backstop.
4. COMMIT. `ClaimResult.Won`.
Isolation: READ COMMITTED; the guard is the `RowVersion` predicate plus the held row lock. Tests: `TryClaimAsync_SixteenConcurrentCallers_ExactlyOneWinsAndOneAttemptExistsAsync`; `TryClaimAsync_AttemptInsertFails_RollsBackJobUpdateAsync`; `TryClaimAsync_LeaseHeld_ChangesNothingAsync`; contract tests `TryClaimAsync_*`.

**`TryClaimForReconciliationAsync`**, one statement after a read.
1. Read job and its current attempt. Not `PublishingOutcomeUnknown`, or no current attempt: `IllegalTransition`. Lease not expired: `LeaseHeld`. No job: `NotFound`.
2. `UPDATE PublishJobs SET FencingToken = FencingToken + 1, ClaimedAtUtc = @now, LeaseExpiresAtUtc = @now + @lease, UpdatedAtUtc = @now WHERE Id = @job AND Status = 'PublishingOutcomeUnknown' AND RowVersion = @observed`. Zero rows: re-read, `LeaseHeld` or `IllegalTransition`.
No attempt row is created; the claim carries the existing `CurrentAttemptId`. Tests: `TryClaimForReconciliationAsync_ConcurrentCallers_ExactlyOneWinsAsync`; `TryClaimForReconciliationAsync_CreatesNoAttemptAsync`; contract `TryClaimForReconciliationAsync_JobNotUnknown_*`.

**`TryTakeOverExpiredLeaseAsync(TakeoverRequest)`**, one transaction.
1. Read job and current attempt. Observed token, attempt id or version differ: `StaleRead`. Lease not past `NowUtc`: `LeaseNotExpired`. `AttemptTakeoverPolicy.ToEvent(Decide(attempt, lease, now))` differs from `request.TakeoverEvent`: `StaleRead`. Machine has no transition: `IllegalTransition`.
2. `UPDATE PublishJobs SET Status = @new, FencingToken = FencingToken + 1, ClaimedAtUtc = NULL, LeaseExpiresAtUtc = NULL, UpdatedAtUtc = @now WHERE Id = @job AND FencingToken = @obsToken AND CurrentAttemptId = @obsAttempt AND RowVersion = @obsVersion AND LeaseExpiresAtUtc <= @now`. Zero rows: roll back, `StaleRead`.
3. `UPDATE PublishAttempts SET Outcome = @settled, OutcomeRecordedAtUtc = @now, CompletedAtUtc = @now, UpdatedAtUtc = @now WHERE Id = @obsAttempt AND JobId = @job AND OutcomeRecordedAtUtc IS NULL` (`TransientFailure` for `LeaseExpiredReRunSafe`, `OutcomeUnknown` otherwise). Rows must be 1 or roll back with `StaleRead`.
4. COMMIT. `TakenOver` with the abandoned attempt (as read) and the new token.
The `RowVersion` term is what makes a stale `ReRunSafe` decision lose to a call start that committed after the read. Tests: `TryTakeOverExpiredLeaseAsync_CallStartCommitsAfterRead_ReturnsStaleReadAsync` (two connections, gated by an interceptor); `RecordPublishCallStartedAsync_AfterTakeover_ReturnsLeaseLostAsync`; `TryTakeOverExpiredLeaseAsync_TwoConcurrentFromSameRead_OnlyFirstWinsAsync`; `TryTakeOverExpiredLeaseAsync_AttemptUpdateFails_RollsBackJobUpdateAsync`; contract `TryTakeOverExpiredLeaseAsync_*`.

**`RecordPublishCallStartedAsync(claim, startedAtUtc)`**, one transaction.
1. `UPDATE PublishJobs SET Status = 'Publishing', UpdatedAtUtc = @now WHERE <F> AND Status = 'Preparing' AND LeaseExpiresAtUtc > @startedAt`. (`PublishStatusMachine` gives the same target for `PublishStarted`.) Zero rows: roll back, re-read in this order: no job `NotFound`; token, attempt id or lease check failing `LeaseLost`; attempt already started or has an outcome `Conflict`; otherwise `IllegalTransition`.
2. `UPDATE PublishAttempts SET PublishCallStartedAtUtc = @startedAt, UpdatedAtUtc = @now WHERE Id = @att AND JobId = @job AND PublishCallStartedAtUtc IS NULL AND OutcomeRecordedAtUtc IS NULL`. Rows must be 1 or roll back with `Conflict`.
3. COMMIT. `Ok(Publishing)`.
Tests: `RecordPublishCallStartedAsync_AttemptUpdateFails_NeitherChangePersistsAsync`; contract `RecordPublishCallStartedAsync_*` and `Writes_*`.

**`RecordRemoteIdsAsync(claim, RemoteIdWrite)`**, one transaction.
1. `UPDATE PublishJobs SET RemoteContainerId = COALESCE(RemoteContainerId, @c), RemotePostId = COALESCE(RemotePostId, @p), RemotePostUrl = COALESCE(RemotePostUrl, @u), ContainerReadyAtUtc = COALESCE(@ready, ContainerReadyAtUtc), UpdatedAtUtc = @now WHERE <F> AND (@c IS NULL OR RemoteContainerId IS NULL OR RemoteContainerId = @c) AND (same for @p and @u)`. Zero rows: `LeaseLost` if the fence fails, otherwise `Conflict` ("a different remote value is already stored").
2. `UPDATE PublishAttempts SET RemoteContainerId = COALESCE(...), RemotePostId = COALESCE(...), UpdatedAtUtc = @now WHERE Id = @att AND JobId = @job AND OutcomeRecordedAtUtc IS NULL AND (same compatibility terms)`. Rows must be 1 or roll back with `Conflict`.
3. COMMIT, so the ids are durable before the next step (requirement 15.2). Tests: `RecordRemoteIdsAsync_SecondAttemptUpdateFails_NothingPersistsAsync`; `RecordRemoteIdsAsync_DifferentValue_ConflictsAsync`; contract `RecordRemoteIdsAsync_ValuesWrittenOnce_*`.

**`RecordOutcomeAsync(claim, OutcomeWrite)`**, one transaction.
1. `SELECT ... FROM PublishJobs AS j WITH (UPDLOCK, ROWLOCK) LEFT JOIN PublishAttempts AS a ON a.Id = j.CurrentAttemptId WHERE j.Id = @job`. `FencingPolicy.Accept(...)` false, or the attempt does not belong to the job: `LeaseLost`. The row lock freezes the attempt and history for the decision.
2. In Domain: `OutcomeEventPairing.IsAllowed(outcome, event, a.PublishCallStartedAtUtc IS NOT NULL, hasRemotePostId)` else `Invalid`; `PublishStatusMachine.Apply` else `IllegalTransition`; hold reason rule else `Invalid`; merge `RemoteIds`; `Published` without a remote id or URL else `Invalid`.
3. `UPDATE PublishJobs SET Status, HoldReason, ClaimedAtUtc = NULL, LeaseExpiresAtUtc = NULL, NextAttemptAtUtc = (@new = 'Scheduled' ? @next : NULL), FailedAtUtc = (@new = 'Failed' ? @now : NULL), TerminalAtUtc = (terminal ? @now : TerminalAtUtc), LastErrorRedacted = COALESCE(@detail, LastErrorRedacted), remote ids as in `RecordRemoteIdsAsync`, UpdatedAtUtc WHERE <F>`. Zero rows: roll back, `LeaseLost`.
4. `UPDATE PublishAttempts SET Outcome = @o, OutcomeRecordedAtUtc = @now, CompletedAtUtc = @now, remote ids COALESCE, DetailRedacted = @d, UpdatedAtUtc WHERE Id = @att AND JobId = @job AND (OutcomeRecordedAtUtc IS NULL OR (@event = 'ReconcileMatched' AND Outcome IN ('TimeoutAfterSend','ConnectionLostAfterSend','OutcomeUnknown')))`. Rows must be 1 or roll back with `Conflict` (second outcome for one attempt).
5. COMMIT. `Ok(newStatus)`.
Tests: `RecordOutcomeAsync_AttemptUpdateFails_JobStatusUnchangedAsync`; `RecordOutcomeAsync_StaleToken_ReturnsLeaseLostAndChangesNothingAsync`; `RecordOutcomeAsync_UninitialisedTokenAndEmptyAttemptId_NeverAuthoriseAsync`; `RecordOutcomeAsync_AfterReconciliationClaim_ReconcileMatchedPublishesAsync` (regression for C2); contract tests including `RecordOutcomeAsync_EveryOutcomeAndEventPair_*` and `PublishOutcomePairingPropertyTests`.

**`RecordReconciledNoMatchAsync(claim, ReconciledNoMatchWrite)`**, one transaction.
1. Lock and read job, attempt and same-job, same-destination history as in `RecordOutcomeAsync` step 1. Fence fails: `LeaseLost`. `RepeatAttemptPolicy.Decide(platform, history)` spent: `RepeatBudgetSpent`, no write. Attempt outcome not uncertain or not recorded: `Conflict`.
2. `UPDATE PublishJobs SET Status = 'Scheduled', ClaimedAtUtc = NULL, LeaseExpiresAtUtc = NULL, NextAttemptAtUtc = @next, LastErrorRedacted = COALESCE(@detail, LastErrorRedacted), UpdatedAtUtc WHERE <F>`. Zero rows: `LeaseLost`.
3. `UPDATE PublishAttempts SET Outcome = 'ReconciledNoMatch', OutcomeRecordedAtUtc = @now, CompletedAtUtc = @now, DetailRedacted = @d WHERE Id = @att AND JobId = @job AND Outcome IN ('TimeoutAfterSend','ConnectionLostAfterSend','OutcomeUnknown')`. Rows must be 1 or roll back with `Conflict`.
4. COMMIT.
Tests: `RecordReconciledNoMatchAsync_AttemptUpdateFails_JobStaysUnknownAsync`; `RecordReconciledNoMatchAsync_ConcurrentCallsSameClaim_ExactlyOneAppliesAsync`; contract `RecordReconciledNoMatchAsync_*`.

**`ApplyOwnerEventAsync(OwnerStatusChange)`**, one statement after a read.
1. Read job. No job `NotFound`; `ExpectedVersion` differs `Conflict`; event not in the Owner set `Invalid`; lease held at `NowUtc` `Conflict`; `Hold` on a non-Scheduled job or without a reason `Invalid`; machine rejection `IllegalTransition`; `OwnerResolvedPublished` without a post URL, stored id or stored URL `Invalid`.
2. `UPDATE PublishJobs SET Status, HoldReason, FencingToken = FencingToken + 1, ClaimedAtUtc = NULL, LeaseExpiresAtUtc = NULL, NextAttemptAtUtc, FailedAtUtc, TerminalAtUtc, RemotePostUrl = COALESCE(@url, RemotePostUrl), LastErrorRedacted, UpdatedAtUtc WHERE Id = @job AND RowVersion = @expected AND (LeaseExpiresAtUtc IS NULL OR LeaseExpiresAtUtc <= @now)`. Zero rows: `Conflict`.
The token increment is why a worker holding an older claim then gets `LeaseLost`. Tests: `ApplyOwnerEventAsync_ClaimedWorkerWritesAfterwards_ReturnsLeaseLostAsync`; `ApplyOwnerEventAsync_UnclaimedJob_RaisesTokenWithoutAttemptAndSatisfiesChecksAsync` (C1); `ApplyOwnerEventAsync_ConcurrentWithClaim_OneWinsAsync`; contract `ApplyOwnerEventAsync_*`.

**`TryPurgeAsync(PurgeRequest, deleteBytesAsync)`**, one transaction held across the callback.
1. `SELECT PurgedAtUtc FROM PreparedImages WITH (XLOCK, ROWLOCK) WHERE Id = @image`. No row: `NotFound`. Already purged: `Retained` (`AlreadyPurged`).
2. Read references while holding that lock: approvals referencing the image with their state and whether a job exists; those jobs' status and `TerminalAtUtc`; delivery links with `ExpiresAtUtc`. Build `ImageReference` values and run `PreparedImagePurgePolicy.Evaluate`. Not purgeable: roll back, `Retained(reasons)`.
3. Run `deleteBytesAsync` with the lock still held. An exception: roll back and rethrow. A failed `Result`: roll back, `DeleteFailed`, `PurgedAtUtc` stays NULL.
4. `UPDATE PreparedImages SET PurgedAtUtc = @now, UpdatedAtUtc = @now WHERE Id = @image AND PurgedAtUtc IS NULL`. Rows must be 1. COMMIT. `Purged`.
Reference creators (`ApproveAsync` step 1, delivery link create) take `UPDLOCK` on the same image row and refuse a purged image, so a reference created during the delete waits and then finds the image purged (C7). The lock covers one image row and only for a local file delete. If the commit fails after the bytes are gone, `MarkPurgedAsync` is the recovery: it re-takes the lock and runs statement 4 without the callback. As delivered in B3 it takes a `PurgeMarkMode`: `PolicyChecked` re-runs the policy first, and `BytesConfirmedMissing` (used only by the purge-recovery caller) marks the image purged even when a reference was created after the failed commit and appends an audit entry, so a reference cannot keep an unreadable image unpurged; see `docs/social-publishing-persistence.md` section 14.5. Tests: `TryPurgeAsync_ApprovalCreatedWhileDeleteRuns_WaitsThenSeesPurgedImageAsync`; `TryPurgeAsync_DeleteCallbackThrows_RollsBackAndPropagatesAsync`; `TryPurgeAsync_DeleteFails_LeavesPurgedAtNullAsync`; `MarkPurgedAsync_ReferenceAppearedMeanwhile_RetainsAsync`; contract purge tests.

**Evidence publication, `CompletePublicationAsync` (B3, Owner decision 6).** The separate `RecordPublicationAsync` was removed from the port. The evidence publication pair is written inside `IPublishJobStore.CompletePublicationAsync`, in the same transaction as the `Published` job update, the attempt outcome, the remote ids and the audit entry, for the worker, reconciliation and Owner paths. Its statement is `UPDATE PublishEvidence SET RemotePublicationId = @p, PublishedAtUtc = @t, UpdatedAtUtc = @now WHERE ApprovalId = @a AND RemotePublicationId IS NULL`, one row required; a stored pair that differs from the completion is a `Conflict` that rolls the whole transaction back, an equal pair is idempotent. Trigger 8 is the second guard. A URL-only Owner resolution leaves the pair NULL. There is no G2-D ambient transaction. See `docs/social-publishing-persistence.md` section 14 for the delivered semantics and the tests (`PublicationCompletionContractTests`, the SQL completion and rollback tests).

**Other composite or single-statement operations (short form).**

| Operation | Statements | Zero rows or failure |
|---|---|---|
| `WithdrawAsync` | Tx. Lock job row (`UPDLOCK`), `PublishStatusMachine.Apply(status, Cancel)`; `UPDATE PublishJobs ... Status = 'Cancelled', TerminalAtUtc = @now WHERE Id AND RowVersion = @observed`; `UPDATE PublishApprovals SET State = 'Withdrawn', StateChangedAtUtc, UpdatedAtUtc WHERE Id AND State = 'Approved'`; COMMIT | No live approval `NotLive`; job not cancellable (for example Preparing) `JobNotCancellable`, nothing written. Test `WithdrawAsync_JobUpdateFails_ApprovalStaysApprovedAsync` |
| `InvalidateAsync` | Same shape; job `Scheduled -> Held` with `HoldReason = 'ApprovalInvalidated'` through the machine, approval `Invalidated` with `InvalidatedTrigger` | As above. Test `InvalidateAsync_ApprovalUpdateFails_JobStaysScheduledAsync` |
| `IMetaConnectionStore.SaveCurrentAsync` | Tx. `UPDATE MetaConnections SET IsCurrent = 0, UserTokenCiphertext = NULL, PageTokenCiphertext = NULL, UpdatedAtUtc WHERE IsCurrent = 1`; `INSERT` the new row with `IsCurrent = 1` | The filtered unique index forbids the order insert-then-demote. Test `SaveCurrentAsync_InsertFails_PreviousConnectionStaysCurrentAsync` |
| Other `IMetaConnectionStore` writes | One `UPDATE ... WHERE Id = @id` each, with `RowVersion` where the port supplies a version | `NotFound` on zero rows |
| `IDeliveryLinkStore.CreateAsync` | Tx. `UPDLOCK` on the image row, refuse a purged image, `INSERT`. Duplicate hash 2601: failure `Result` | |
| `TryRecordServeAsync` | `UPDATE DeliveryLinks SET ServeCount = ServeCount + 1 WHERE Id AND RevokedAtUtc IS NULL AND ExpiresAtUtc > @now AND EXISTS (image with PurgedAtUtc IS NULL)` | Zero rows returns `false` |
| `RevokeAsync`, `RevokeForApprovalAsync` | `UPDATE DeliveryLinks SET RevokedAtUtc = @now WHERE ... AND RevokedAtUtc IS NULL` | Return the rows affected |
| `IPublishAuditLog.AppendAsync` | One `INSERT`. A caller that must record an event atomically with a state change uses the composite store operation (`CompletePublicationAsync` appends its own entry in its transaction); there is no ambient transaction | An FK 547 on `FK_PublishAuditEntries_*` means a wrong id (`NotFound`); any other 547 (a CHECK) propagates |

## 6. Migration plan

**Name and order.** One migration, `AddSocialPublishing`, with a timestamp after `20261212155008_AddSocialDrafts` (the latest, and the snapshot's current head). One migration because the eight tables, their FKs and triggers depend on each other, `Migrate` runs a migration in one transaction on SQL Server, and `Down` is one reversal. Generating it is a B2 task; this review did not run `dotnet ef`.

**`Up` operations, in order.**
1. `CreateTable PreparedImages` (primary key, 5 checks).
2. `CreateTable MetaConnections` (primary key, 10 checks).
3. `CreateTable PublishApprovals` (primary key, 12 checks, FKs to `SocialDrafts` and `PreparedImages`).
4. `CreateTable PublishJobs` (primary key, 9 checks, FK to `PublishApprovals`).
5. `CreateTable PublishAttempts` (primary key, 7 checks, FK to `PublishJobs`).
6. `CreateTable PublishEvidence` (primary key, 7 checks, FK to `PublishApprovals`).
7. `CreateTable DeliveryLinks` (primary key, 3 checks, FKs to `PreparedImages` and `PublishApprovals`).
8. `CreateTable PublishAuditEntries` (primary key, 3 checks, FKs to `PublishApprovals` and `PublishJobs`).
9. 19 `CreateIndex` operations (section 3.1), filtered ones with `filter:`.
10. 13 `Sql` operations, one `EXEC(N'CREATE TRIGGER ...')` per trigger of section 4.2 (triggers 1 to 10, 5b, O1 and O2; O3 is deferred).
EF adds the `__EFMigrationsHistory` row. There is no `AlterTable`, `AlterColumn`, `AddColumn`, `AddForeignKey` on an existing table, `DropX`, `RenameX`, `UpdateData`, `DeleteData` or `InsertData`. Test T-MIG-01 reads `Migration.UpOperations` and fails on any operation that is not `CreateTable`, `CreateIndex` or `SqlOperation`, on any `CreateTable` whose name is not one of the eight, and on any `SqlOperation` text that does not start with `EXEC(N'CREATE TRIGGER`.

**`Down` strategy.**
1. First statement, before anything is dropped (`migrationBuilder.Sql`): `IF EXISTS (SELECT 1 FROM dbo.PublishApprovals) OR EXISTS (SELECT 1 FROM dbo.PublishJobs) OR EXISTS (SELECT 1 FROM dbo.PublishAttempts) OR EXISTS (SELECT 1 FROM dbo.PublishEvidence) OR EXISTS (SELECT 1 FROM dbo.PublishAuditEntries) OR EXISTS (SELECT 1 FROM dbo.DeliveryLinks) OR EXISTS (SELECT 1 FROM dbo.PreparedImages) OR EXISTS (SELECT 1 FROM dbo.MetaConnections) THROW 50020, N'AddSocialPublishing cannot be reversed while publishing data exists. Restore from backup instead.', 1;`. The guard is stricter than "evidence or audit" because any row in these tables is history, a stored image record that points at bytes in `publish-prepared`, or a connection that may hold ciphertext (decision 8).
2. `DropTable` in reverse dependency order: `PublishAuditEntries`, `DeliveryLinks`, `PublishEvidence`, `PublishAttempts`, `PublishJobs`, `PublishApprovals`, `MetaConnections`, `PreparedImages`. Dropping a table drops its indexes, checks and triggers (C9), so no explicit `DROP TRIGGER` is needed.
3. What `Down` drops: only the eight new tables. It touches nothing else; the FK on `SocialDrafts` disappears with `PublishApprovals`.
After real use the only supported rollback is a restore from the pre-migration backup (section 8). Tests: T-MIG-03 (migrate to `20261212155008_AddSocialDrafts`, assert the eight tables, their triggers and the new FK are gone, existing tables unchanged); T-MIG-04 (one row in any of the eight tables, `Down` throws 50020 and every table and trigger is still present).

## 7. Behaviour on an existing database with production planner data

**What the migration touches.**

| Existing object | Touched? | Detail |
|---|---|---|
| `SocialDrafts` (planner data) | Referenced only | One new FK `FK_PublishApprovals_SocialDrafts_DraftId` is created on the new table. No column, index, constraint or row of `SocialDrafts` changes. The FK adds one referencing-key entry to its metadata |
| `SocialDraftPhotos`, `MediaAssets`, every other planner, catalog, inventory or sales table | No | |
| `PublishingDrafts`, `PublishingApprovals`, `PublishingResults` (legacy, `InitialSchema`) | No | Left as they are; no FK in either direction. The new `PublishApprovals` is one word away from `PublishingApprovals`, so configurations stay in `Infrastructure/Marketing/Publishing/` |
| `__EFMigrationsHistory` | One inserted row | Normal for any migration |
| Triggers on `InventoryMovements`, `InventoryMovementLines` | No | |
| `AuditEntries` | No | New writes through EF later add rows through the existing interceptor |

Confirmed against the snapshot: the head migration is `20261212155008_AddSocialDrafts`; `SocialDrafts` and `SocialDraftPhotos` exist there with `ToTable(..., t => ...)` check constraints; the three legacy `Publishing*` tables are mapped without checks or triggers; the snapshot's only trigger entries are the two ledger tables.

**Locks and duration.**
- The eight tables are created empty, so their `CREATE TABLE`, index and trigger statements take locks only on objects nobody else uses. Expected total on an empty database of this size: a few seconds at most (measured on a test database in section 13: a fraction of a second).
- Adding an FK that references `SocialDrafts` needs a schema-modification (`Sch-M`) lock on `SocialDrafts` for the moment of the statement. It does not scan `SocialDrafts`: validation checks the referencing table, which is empty. The lock waits for any open query or transaction on `SocialDrafts` to end, and queries that arrive meanwhile queue behind it. With a planner workload of short requests this is milliseconds; a long-running transaction on `SocialDrafts` would extend it. This is an expectation from SQL Server's locking rules, not a measurement; verification item V3.
- Running API: the API never migrates on startup. The deployed old build never references the new tables, so it keeps working before, during and after the migration, apart from the brief wait above. Apply the migration before the new build; the new build's new `DbSet`s are not queried while `PublishingEnabled` is false. For zero risk, apply while the API is stopped; the backup script already requires a quiet window.
- No data is rewritten, so the planner data is byte-for-byte unchanged. Test T-MIG-02: migrate to `20261212155008_AddSocialDrafts`, seed drafts and photos with the existing `SocialSeed` helper, record `COUNT(*)` and `CHECKSUM_AGG(BINARY_CHECKSUM(*))` of every non-new table plus the column list of `SocialDrafts` from `sys.columns`, migrate forward, assert they are identical.
- Behaviour change for existing code once approvals exist: a row in `SocialDrafts` that an approval references can no longer be hard-deleted (restrict). No code path deletes a `SocialDraft` today (`EfSocialDraftStore` removes only photos), and no approval can exist before G2-D, so there is no change now. Measured and tested in section 13, "SocialDrafts and approval history".

**Irreversible or potentially destructive operations.** None against existing data. The migration contains no drop, alter, rename, rewrite, backfill, encryption or permission change.

| Operation | Assessment |
|---|---|
| `Down` | Drops the eight new tables only; refused by the guard when any row exists |
| Triggers | Intentionally make approvals, evidence, prepared images and audit entries impossible to edit or delete from the application. A data correction later needs a DDL administrator to disable a trigger, which is deliberate |
| `TRUNCATE TABLE` | Not blocked by DML triggers; needs `ALTER`, which the runtime login lacks |
| Enum rename | A data migration (stored names and the check change); T-SCH-03 fails on any rename |

**Residual risks.**
1. `Down` after real rows: a restore from backup is the only path; the guard makes a mistaken `Down` fail safely.
2. Triggers change EF write behaviour on the five or six trigger-bearing new tables: no `OUTPUT` read-back (one extra `SELECT`), and a rejected write dooms the whole transaction (C5). Mitigated by T-EF-01 to T-EF-03 and T-TRG-01. No existing table's write path changes.
3. The generated idempotent script's transaction wrapping, and `db_ddladmin`'s right to create triggers, are unconfirmed here (V1, V2).
4. Filtered indexes and indexed predicates need `QUOTED_IDENTIFIER ON` on every writer; SqlClient and `sqlcmd -I` satisfy it.
5. Until the optional permission script is applied, the runtime login can issue `UPDATE` and `DELETE` and relies on the triggers alone.
6. Hash-format stability: stored `ContentHash` values depend on the integer values of five enums (C4); a reorder would invalidate stored approvals. T-SCH-03 pins them.

## 8. Deployment and permissions

Nothing in this document, in the B2 PR, or in the generated migration is applied to any database. Applying is an Owner action with a backup, as follows.

1. **Backup first.** `deploy/backup/Backup-PenguinPlank.ps1` (full database backup `WITH CHECKSUM`, verified with `RESTORE VERIFYONLY`, plus a media copy and a SHA-256 manifest; run with `-SqlServerInstance`, `-Database`, `-MediaRoot`, `-BackupRoot`, `-OffHostRoot`). Restore path: `deploy/backup/Restore-PenguinPlank.ps1`. Rollback of this migration after real use is that restore.
2. **Review the script.** `deploy/Apply-Migrations.ps1 -ScriptOnly` prints the idempotent SQL path. Review it for: only `CREATE TABLE`, `CREATE INDEX`, `EXEC(N'CREATE TRIGGER ...')`, `INSERT INTO __EFMigrationsHistory`; no statement against an existing table other than the FK reference; whether the migration is wrapped in a transaction (V1).
3. **Migration principal.** `deploy/sql/01-create-migration-principal.sql` makes the login a member of `db_ddladmin`, `db_datareader`, `db_datawriter`. `CREATE TRIGGER` on the new tables and the FK to `SocialDrafts` should be within `db_ddladmin`; the earlier ledger trigger migration was applied by the same kind of login, but confirm on the first dev run (V2). If it is not, the Owner grants `ALTER` on the eight tables or applies with the integrated account; no script change is proposed unless V2 fails.
4. **Apply.** `Apply-Migrations.ps1 -SqlServerInstance ... -Database ...` (add `-UseIntegratedSecurity -TrustServerCertificate` for a local dev database). The script already uses `sqlcmd -I`.
5. **Runtime principal, optional (D5).** A new file `deploy/sql/04-harden-social-publishing.sql`, reviewed separately, never called by `Apply-Migrations.ps1`, never merged into `02-create-runtime-principal.sql` (that script is re-run after every restore and by `RuntimePrincipalGrantsTests`, so adding lines there would apply them implicitly). Proposed content, guarded by `IF OBJECT_ID(...) IS NOT NULL` like the existing lines:
   ```sql
   DENY UPDATE, DELETE ON OBJECT::[dbo].[PublishAuditEntries] TO [$(LoginName)];
   DENY DELETE ON OBJECT::[dbo].[PublishApprovals]   TO [$(LoginName)];
   DENY DELETE ON OBJECT::[dbo].[PublishJobs]        TO [$(LoginName)];
   DENY DELETE ON OBJECT::[dbo].[PublishAttempts]    TO [$(LoginName)];
   DENY DELETE ON OBJECT::[dbo].[PublishEvidence]    TO [$(LoginName)];
   DENY DELETE ON OBJECT::[dbo].[PreparedImages]     TO [$(LoginName)];
   DENY DELETE ON OBJECT::[dbo].[DeliveryLinks]      TO [$(LoginName)];
   DENY DELETE ON OBJECT::[dbo].[MetaConnections]    TO [$(LoginName)];
   ```
   `INSERT` and `SELECT` stay through `db_datawriter` and `db_datareader`; `UPDATE` stays on every table except the audit table because approvals, jobs, attempts, images, evidence and links are updated by design. Optional column-level `DENY UPDATE` on the immutable approval and evidence columns is possible but duplicates the triggers and must be revisited whenever a column is added; recommend leaving it out. A test modelled on `RuntimePrincipalGrantsTests` (run twice, DENYs hold, `INSERT` and `SELECT` work) accompanies the script.
6. **Owner gate.** Nothing is applied, and no flag, token or certificate is touched, without the Owner. Applying to a development database needs the Owner's instruction and the backup of step 1.

## 9. Test plan for B2 and B3

All SQL tests use `SqlServerDatabaseFixture` (a real isolated database, the real migrations through `MigrateAsync`, never EF InMemory) in `tests/IntegrationTests/Marketing/Publishing/`, named `Method_Scenario_ExpectedBehavior`. Migration tests follow `LumberRecipePartsMigrationTests` (`IMigrator.MigrateAsync(<previous>)`). CI already runs integration tests against SQL Server 2025 on `ubuntu-latest`.

| ID | Group | Test (class) | Proves |
|---|---|---|---|
| T-SCH-01 | Schema (B2) | `Migrate_CreatesEightTablesWithExpectedColumnsAsync` (`PublishingSchemaTests`) | Column names, SQL types, nullability, defaults from section 2 via `sys.columns` |
| T-SCH-02 | Schema | `Migrate_CreatesExpectedIndexesAndForeignKeysAsync` | The 19 indexes (unique, filter text) and 9 FKs |
| T-SCH-03 | Schema | `StoredEnums_NamesAndHashedNumericValues_ArePinnedAsync` | CK text equals `Enum.GetNames` for each enum of 2.1; numeric values pinned for `PublishingPlatform`, `SocialSourceType`, `PostIntent`, `SocialWarningCode`, `ImageRemediationKind` |
| T-SCH-04 | Schema | `Migrate_NoForeignKeyCascadesAndEvidenceHasNoImageForeignKeyAsync` | `delete_referential_action = 0` everywhere; no FK from `PublishEvidence` to `PreparedImages` |
| T-SCH-05 | Schema | `Insert_InvalidValues_ViolateCheckConstraintsAsync` (theory) | Each CK rejects a bad value: enum name, `image/jpeg`, `HEX64` (upper-case, 63 chars, padded), `TokenLastFour`, ciphertext rules, token above 0, lease pair, Published reference, terminal and failed times, outcome pairs |
| T-SCH-06 | Schema | `Insert_DuplicateKeys_ViolateUniqueIndexesAsync` | `UX_PublishApprovals_Live` (and that Invalidated and Withdrawn rows do not block), one job per approval, attempt number and token pair, token hash, storage key, one current connection |
| T-TRG-01 | Triggers | `RejectedWrite_InsideTransaction_RollsBackTheWholeTransactionAsync` | C5: after a trigger error the earlier statements in the same transaction are gone and the connection is usable |
| T-TRG-02 | Triggers (multi-row) | `UpdateAcrossManyRows_OneViolatingRow_IsRefusedAsync` (per guard trigger) | Set-based checks: ten-row `UPDATE` with one bad row is refused entirely; a ten-row valid `UPDATE` succeeds; nulls compare equal |
| T-TRG-03 | Triggers | `Approval_ImmutableColumnUpdate_IsRefusedAsync` (one theory row per column group), `Approval_IllegalStateChange_IsRefusedAsync`, `Approval_WriteOnceColumns_AreRefusedAsync`, `Approval_Delete_IsRefusedAsync` | Triggers 1 to 3 |
| T-TRG-04 | Triggers | `PreparedImage_OnlyPurgedAtFromNull_IsAllowedOnceAsync`, `PreparedImage_Delete_IsRefusedAsync` | Triggers 6 and 7 |
| T-TRG-05 | Triggers | `Evidence_ImageColumnUpdate_AndDelete_AreRefusedAsync`, `Evidence_PublicationFieldsSetOnce_ThenRefusedAsync` | Triggers 8 and 9 |
| T-TRG-06 | Triggers | `AuditEntry_UpdateAndDelete_AreRefusedAndRowUnchangedAsync` | Trigger 10; insert still works |
| T-TRG-07 | Triggers | `Job_ReassignApprovalAndDelete_AreRefusedAsync` | Triggers 4 and 5 |
| T-TRG-08 | Triggers (O1 and O2, Owner decision 3) | `Attempt_OutcomeTransitionsAndWriteOnceFields_*` | Allowed: `Pending -> x`, uncertain `-> Succeeded` or `ReconciledNoMatch`; everything else refused |
| T-D3-01 | D3 invariant | `Approval_InsertAsApproved_IsRefusedAsync` | Trigger 1 |
| T-D3-02 | D3 | `Approval_UpdateToApprovedWithoutJobOrEvidence_IsRefusedAsync` | Trigger 2(e), job missing, evidence missing, both missing |
| T-D3-03 | D3 | `Approval_PendingJobEvidenceThenApproved_InOneTransaction_SucceedsAsync` | The D3 sequence, no circular insert |
| T-D3-04 | D3 | `ApproveAsync_FailureAfterApprovalInsert_LeavesNoApprovedWithoutJobAsync` | Requirement 28.12: injected failure after each statement leaves no row |
| T-D3-05 | D3 | `Approved_JobDeleteOrReassign_AndEvidenceDelete_AreRefusedAsync` | Triggers 4, 5, 9 |
| T-EF-01 | EF compatibility | `SaveChanges_InsertAndUpdate_OnEveryTriggerTable_SucceedsAsync` | No error 334; `RowVersion` populated |
| T-EF-02 | EF compatibility | `Model_TriggerTables_DoNotUseSqlOutputClauseAsync` | `UseSqlOutputClause(false)` is configured on all trigger tables |
| T-EF-03 | EF compatibility | `SaveChanges_RejectedByTrigger_ThrowsDbUpdateExceptionWithTriggerNumberAsync` | Error number reaches the caller |
| T-MIG-01 | Migration | `Up_OnlyCreatesTablesIndexesAndTriggersAsync` (`PublishingMigrationTests`) | `UpOperations` guard (section 6) |
| T-MIG-02 | Migration | `Up_ExistingPlannerData_IsUnchangedAsync` | Section 7 checksum comparison |
| T-MIG-03 | Migration | `Down_EmptyTables_RemovesOnlyTheNewObjectsAsync` | Section 6 |
| T-MIG-04 | Migration | `Down_AnyRowInTheNewTables_IsRefusedAndNothingDroppedAsync` (theory over the eight tables) | Down guard, 50020 |
| T-MIG-05 | Migration | `ModelSnapshot_HasNoPendingChangesAsync` | `Database.HasPendingModelChanges()` is false after the migration |
| T-CON-01 | Concurrency (B3) | `TryClaimAsync_SixteenConcurrentCallers_ExactlyOneWinsAsync` | Section 5, claim |
| T-CON-02 | Concurrency | `TryTakeOverExpiredLeaseAsync_*` (stale read, call start interleaving, two takeovers) | Section 5, takeover, fencing |
| T-CON-03 | Concurrency | `ApproveAsync_TwoConcurrentCallsForSameDraftAndPlatform_ExactlyOneApprovedAsync` | Live-approval index |
| T-CON-04 | Concurrency | `TryPurgeAsync_ApprovalCreatedWhileDeleteRuns_WaitsThenSeesPurgedImageAsync` | Purge lock, C7 |
| T-CON-05 | Concurrency | `ApplyOwnerEventAsync_*` versus a claim and versus a worker write | Token increment, version check |
| T-ATM-01 | Atomicity (B3) | One test per composite operation with an injected failure at each statement (`ApproveAsync`, `TryClaimAsync`, `TryTakeOverExpiredLeaseAsync`, `RecordPublishCallStartedAsync`, `RecordRemoteIdsAsync`, `RecordOutcomeAsync`, `RecordReconciledNoMatchAsync`, `WithdrawAsync`, `InvalidateAsync`, `SaveCurrentAsync`) | SQL equivalent of `InMemoryPublishingFaultTests` and `InMemoryPublishingFaultPropertyTests` |
| T-ATM-02 | Atomicity | `CompositeOperation_JoinsAmbientTransactionAndSavepointsAsync` | R1, both the own-transaction and the ambient path |
| T-RAW-01 | Raw guards (B3) | SQL versions of `Database_RawApprovedStateWithoutJobOrEvidence_IsRefused_AndRawDeletesAreRefusedAsync` and `Database_RawDeleteOrReassignOfTheJobOfAnApprovedApproval_IsRefusedAsync` | Trigger behaviour through raw statements on a separate connection |
| T-PERM-01 | Permissions (script 04, if adopted) | `HardeningScript_AppendOnlyTables_RefuseDeleteForRuntimeAsync` | D5 script, idempotent |

**Mapping to the B1 contract tests.** A `SqlPublishingStoreHarness : IPublishingStoreHarness` exposes the EF stores through `Approvals`, `Jobs`, `Images`, `Purge`, `Evidence`, `Links`, `Audit`, `Connections` (decision 7 covers `Images`). It runs, unchanged, `PublishingApprovalStoreContractTests`, `PublishJobStoreContractTests`, `DeliveryLinkStoreContractTests`, `PublishAuditLogContractTests`, `MetaConnectionStoreContractTests`, `PublishOutcomePairingPropertyTests` and `PublishingStorePropertyTests`, so EF and in-memory implementations satisfy one contract. `PreparedImageStoreContractTests` and `TokenVaultContractTests` belong to B4. `InMemoryPublishingFaultTests`, `InMemoryPublishingFaultPropertyTests` and the `Database_Raw*` tests use hooks only the in-memory harness has and get the SQL versions above (T-ATM-01, T-RAW-01). B2 ships T-SCH, T-TRG, T-D3 (trigger-level parts), T-EF, T-MIG; B3 ships the store-level T-D3, T-CON, T-ATM, T-RAW and the contract runs.

## 10. Decisions or confirmations needed from the Owner

| # | Decision | Recommendation |
|---|---|---|
| 1 | Approve the schema of sections 2 and 3 (8 tables, 56 checks, 9 FKs, 19 indexes) as the basis for generating `AddSocialPublishing` | Approve |
| 2 | Replace the fencing check by `CurrentAttemptId IS NULL OR FencingToken > 0` plus `FencingToken >= 0` (C1), and make the job row the only write fence with attempt updates matched on `Id` and `JobId` (C2) | Approve. The B1 behaviour is already tested; the earlier check contradicts it |
| 3 | Triggers on `PublishAttempts` (O1 outcome transitions and write-once fields, O2 no delete). The outcome is write-once except one resolution of an uncertain outcome (C3), which is not what the brief's "write-once" literally says | Add O1 and O2. They are cheap, set-based and protect the duplicate-prevention history. Decision D5 said no extra triggers on jobs and attempts beyond D3, so this needs an explicit yes. If no, rely on conditional updates plus the `DENY DELETE` script |
| 4 | Job triggers limited to D3 (trigger 4 `ApprovalId` immutable, trigger 5 never deleted). Optional: also make remote ids write-once by trigger | Keep to D3 only. The conditional `UPDATE ... COALESCE` and tests already enforce write-once |
| 5 | Optional trigger O3 (evidence insert must match the approval's image hash and content hash) | Decline for B2. `ApproveAsync` already refuses a mismatch (`EvidenceMismatch`) and tests cover it; revisit if script 04 is not adopted |
| 6 | Atomicity of the `Published` job outcome with the evidence publication pair | DECIDED (Owner, 2026-12-15) and implemented in B3: one transaction, `IPublishJobStore.CompletePublicationAsync`. `RecordPublicationAsync` was removed from the port and there is no G2-D ambient transaction. The earlier proposal (wrap `RecordOutcomeAsync` and `RecordPublicationAsync` in an ambient transaction in G2-D) is superseded |
| 7 | Owner of the `PreparedImages` row writer (insert and `GetAsync`): no B2 to B4 task covers it, although `IPreparedImageStore.SaveAsync` "creates the record" | B3 adds a narrow internal Infrastructure port with an EF implementation (insert, get, used by the purge store); B4's `LocalPreparedImageStore` writes bytes and calls it. Record the order: insert row after bytes are written, so a failure leaves an orphan file, not a row without bytes |
| 8 | `Down` guard scope: any row in the eight tables (proposed) versus only evidence, audit and ciphertext rows | Any row. A stored image record or a connection is data that points at files or secrets |
| 9 | Keep `MetaConnections.ConnectStateHash` and `ConnectStateExpiresAtUtc` in B2 although no B1 port uses them (task 5.2 owns them) | Keep. They are in the design, nullable, and avoid a later migration on the table that holds ciphertext |
| 10 | `PlannedLocalDateTime` as `datetime2(7)` instead of the proposed `datetime2(0)` (C10) | Approve `datetime2(7)` |
| 11 | Correct erratum E10 in `docs/social-publishing-persistence.md` and the design data model note: `ImageConfirmedAtUtc` is hashed (C4); add the numeric-value pin to the B2 tests. Documentation-only change in the B2 PR | Approve |
| 12 | `deploy/sql/04-harden-social-publishing.sql` as a separate, Owner-run file with the table-level `DENY` lines of section 8 and no column-level denies | Approve as a separate file, applied only on the Owner's instruction |
| 13 | Audit FKs to approvals and jobs (as in the design) mean audit rows must use NULL ids for events about an approval or job that was never created | Keep the FKs; the B3 audit writer and G2-D callers follow the rule |
| 14 | Apply order and window for the first real database: dev database first with a backup; production in a quiet window with the API stopped, because of the brief `Sch-M` lock on `SocialDrafts` | Approve |

Verification items for the B2 PR (not answerable without a database; the PR must attach the evidence): V1 the idempotent script from `-ScriptOnly` wraps each migration in a transaction or states otherwise; V2 the migration login can create the triggers and the FK; V3 the lock taken on `SocialDrafts` and its duration on a database holding real draft volume; V4 T-TRG-01 result for C5; V5 EF's `@@ROWCOUNT` read-back passes with each AFTER trigger (T-EF-01); V6 `HEX64` rejects padded and upper-case text (T-SCH-05).

## 11. Trigger reference as implemented (13 triggers)

All triggers are created by `migrationBuilder.Sql("EXEC(N'CREATE TRIGGER ...')")` in `AddSocialPublishing`, are set-based over `inserted` and `deleted` (no scalar variable is assigned from either), begin with `SET NOCOUNT ON` and raise their error with `THROW` and a fixed message that contains no row data. Inside a trigger `XACT_ABORT` is on, so a refused statement rolls back the whole current transaction and ends the batch (proved by `RejectedWrite_InsideATransaction_RollsBackTheWholeTransactionAndTheConnectionStaysUsableAsync`). Null-safe comparison of immutable columns uses `NOT EXISTS (SELECT i.A, i.B ... INTERSECT SELECT d.A, d.B ...)`, with every text column compared byte for byte as `CAST(col AS varbinary(max))` (case-only and trailing-space rewrites are refused; `PublishingExactComparisonTests` covers each guarded text column for one row and several rows, plus an update that keeps the bytes); the update triggers refuse a changed `Id` because a changed key cannot be paired. Every trigger-bearing table is configured with `HasTrigger` for each trigger and `UseSqlOutputClause(false)`, which `PublishingEfTests` proves with EF inserts and updates.

Error numbers: `50001` append-only or never deleted; `50010` immutable column changed; `50011` illegal state or outcome change; `50012` write-once column changed; `50013` approval lifecycle (D3); `50014` job lease without a valid attempt of the same job; `50020` migration `Down` guard (not a trigger); `50030` script 04 precondition (not a trigger).

Test classes: `PublishingApprovalTriggerTests` (A), `PublishingJobAttemptTriggerTests` (J), `PublishingImageEvidenceAuditTriggerTests` (I), `PublishingEfTests` (E), `PublishingMigrationTests` (M), `PublishingSchemaTests` (S), `PublishingExactComparisonTests` (X), all in `tests/IntegrationTests/Marketing/Publishing/`.

| Trigger | Invariant protected | Why a CHECK, unique index or FK is not enough | Multi-row behaviour | Failure | Tests |
|---|---|---|---|---|---|
| `TR_PublishApprovals_NoInsertApproved` (AFTER INSERT) | An approval enters the table as `Pending`, with no `ApprovedAtUtc` and no `InvalidatedTrigger` (half of D3) | A CHECK on `State` cannot tell an insert from an update: `Approved` is a legal stored value | One bad row in a multi-row `INSERT` refuses the whole statement | `50013`, "an approval must be inserted as Pending" | A: `Insert_ApprovalAsApproved_IsRefusedAndNothingIsStoredAsync`, `Insert_ManyApprovalsOneAlreadyApproved_RefusesTheWholeStatementAsync`, `Insert_ManyPendingApprovals_IsAcceptedAsync` |
| `TR_PublishApprovals_Guard` (AFTER UPDATE) | (a) the key never changes; (b) the 20 content columns and `CreatedAtUtc` are immutable; (c) `State` moves only `Pending -> Approved, Invalidated, Withdrawn` and `Approved -> Invalidated, Withdrawn` (Invalidated and Withdrawn are terminal); (d) `ApprovedAtUtc` and `InvalidatedTrigger` never change once set and `ApprovedAtUtc` is first set only by `Pending -> Approved`; (e) D3: a row that becomes `Approved` already has its job and its evidence | A CHECK sees only the new row, never the old one, so it cannot express "unchanged", "only from X to Y" or "set once". An FK cannot require that a child row exists, and a second table must be consulted for (e) | Each rule is a set-based `EXISTS` over `inserted` joined to `deleted`, so one violating row in a ten-row update refuses all ten. A ten-row update of mutable columns only is accepted. Ten rows to `Approved` are accepted only when every row has job and evidence | `50010` key or content column, `50011` state change, `50012` write-once, `50013` D3 | A: `Update_ImmutableApprovalColumn_IsRefusedAndTheValueIsUnchangedAsync` (20 columns), `Update_ManyApprovalsOneRowViolatesImmutability_RefusesAllRowsAsync`, `Update_ManyApprovalsMutableColumnOnly_IsAcceptedAsync`, `Update_PrimaryKey_IsRefusedAsync`, `Update_AllowedStateChange_IsAcceptedAsync`, `Update_IllegalStateChange_IsRefusedAsync`, `Update_ApprovedAtAfterApproval_IsRefusedAsync`, `Update_ApprovedAtSetWithoutTheApprovedStep_IsRefusedAsync`, `Update_InvalidatedTriggerAfterInvalidation_IsRefusedAsync`, `Update_ToApprovedWithoutJobOrEvidence_IsRefusedAsync`, `Update_ManyToApprovedOneLacksItsJob_RefusesAllRowsAsync`, `Sequence_PendingApprovalJobEvidenceThenApproved_InOneTransaction_SucceedsAsync`, `Sequence_FailureAfterTheApprovalInsert_LeavesNoApprovalAsync`; E: `SaveChangesAsync_InsertsAndUpdatesOnEveryTable_SucceedAndReadBackTheRowVersionAsync` |
| `TR_PublishApprovals_NoDelete` (INSTEAD OF DELETE) | Approvals are never deleted; withdrawal is a state | No constraint can forbid `DELETE` | Any delete statement is refused, whatever the number of rows | `50001` | A: `Delete_Approval_IsRefusedForOneOrManyRowsAsync`, `Delete_JobOrEvidenceOfAnApprovedApproval_IsRefusedAsync` |
| `TR_PublishJobs_Guard` (AFTER UPDATE) | A job's `Id`, `ApprovalId` and `CreatedAtUtc` never change, so the job an Approved approval requires cannot be reassigned (D3) | The unique FK allows a change to another approval that has no job | Set-based; one violating row refuses all | `50010` | A: `Update_JobApprovalIdOfAnApprovedApproval_IsRefusedAsync`; J: `Update_JobKeyOrCreatedAt_IsRefusedAsync` |
| `TR_PublishJobs_NoDelete` (INSTEAD OF DELETE) | A job is never deleted (D3); cancellation is a status | No constraint can forbid `DELETE` | Any delete is refused | `50001` | J: `Delete_Job_IsRefusedForOneOrManyRowsAsync`; A: `Delete_JobOrEvidenceOfAnApprovedApproval_IsRefusedAsync` |
| `TR_PublishJobs_LeaseAttempt` (AFTER INSERT, UPDATE) | A job that holds a lease (`LeaseExpiresAtUtc` set) names a `CurrentAttemptId` that exists in `PublishAttempts` with the same `JobId` (Owner decision 2). Unclaimed jobs, Owner events (token raised, attempt and lease NULL), takeovers and outcomes (lease cleared) and reconciliation claims (existing attempt kept) are unaffected | There is deliberately no FK from `CurrentAttemptId` to attempts (claim and attempt insert would depend on each other, and Owner events keep it NULL). A CHECK cannot look at another table | `EXISTS` over `inserted` rows with a lease and no matching attempt; one such row refuses all rows of the statement. A claim must insert its attempt before it updates the job | `50014` | J: `Update_ClaimWithItsAttemptInserted_IsAcceptedAndCreatesTheLeaseAsync`, `Update_LeaseWithoutAnAttempt_IsRefusedAsync`, `Update_LeaseReferencingAnAttemptThatDoesNotExist_IsRefusedAsync`, `Update_LeaseReferencingAnAttemptOfAnotherJob_IsRefusedAsync`, `Insert_JobWithALeaseAndNoMatchingAttempt_IsRefusedAsync`, `Update_ManyJobsOneLeaseHasNoValidAttempt_RefusesAllRowsAsync`, `Update_ReconciliationClaimKeepsTheExistingAttemptAndRaisesTheToken_IsAcceptedAsync`, `Update_OwnerEventRaisesTheTokenOfAnUnclaimedJobWithoutAnAttempt_IsAcceptedAsync`; the token checks are CHECKs: `Update_NegativeToken_IsRefusedByTheCheckAsync`, `Update_AttemptIdWithTokenZero_IsRefusedByTheCheckAsync`, `Update_EmptyGuidAsAttemptId_IsRefusedByTheCheckAsync` |
| `TR_PublishAttempts_Guard` (AFTER UPDATE) | `Id`, `JobId`, `Destination` (ordinal), `AttemptNumber`, `FencingToken`, `StartedAtUtc`, `CreatedAtUtc` are immutable; `PublishCallStartedAtUtc`, `RemoteContainerId` and `RemotePostId` change only from NULL to a value; `Outcome` moves only from `Pending` to any other value, or once from `TimeoutAfterSend`, `ConnectionLostAfterSend` or `OutcomeUnknown` to `Succeeded` or `ReconciledNoMatch`; a recorded attempt whose outcome did not change is frozen in every protected column (only `UpdatedAtUtc` and `RowVersion` may change) | CHECKs see one row, not the old value | Set-based; one violating row refuses all | `50010` immutable, `50011` outcome change or rewrite of a recorded attempt, `50012` write-once | J: `Update_AttemptPendingToSucceededWithRemoteIds_IsAcceptedAsync`, `Update_OnlyUpdatedAtOfAFinalAttempt_IsAcceptedAsync`, `Update_OutcomeOfAFinalAttempt_IsRefusedAsync`, `Update_OtherColumnsOfARecordedAttempt_AreRefusedAsync`, `Update_UncertainOutcome_CanBeResolvedExactlyOnceAsync`, `Update_UncertainOutcomeToAnotherOutcome_IsRefusedAsync`, `Update_PendingAttemptRecordsAnUncertainOutcome_IsAcceptedAsync`, `Update_PublishCallStartedAndRemoteIds_AreWriteOnceAsync`, `Update_ProtectedAttemptColumns_AreRefusedAsync`, `Update_ManyAttemptsOneViolates_RefusesAllRowsAsync`, `Update_ManyPendingAttempts_AreAcceptedAsync` |
| `TR_PublishAttempts_NoDelete` (INSTEAD OF DELETE) | Attempt history, which drives the duplicate-prevention budget, is never deleted | No constraint can forbid `DELETE` | Any delete is refused | `50001` | J: `Delete_Attempt_IsRefusedForOneOrManyRowsAsync` |
| `TR_PreparedImages_Guard` (AFTER UPDATE) | Every column except `PurgedAtUtc` and `UpdatedAtUtc` is immutable; `PurgedAtUtc` goes from NULL to a value once and never changes or clears | Same as above | Set-based; one violating row refuses all | `50010`, `50012` | I: `Update_PurgedAtFromNull_IsAcceptedOnceAsync`, `Update_ImmutablePreparedImageColumn_IsRefusedAsync`, `Update_ManyPreparedImagesOneViolates_RefusesAllRowsAsync` |
| `TR_PreparedImages_NoDelete` (INSTEAD OF DELETE) | Image rows are retired by `PurgedAtUtc`, never deleted | No constraint can forbid `DELETE` | Any delete is refused | `50001` | I: `Delete_PreparedImage_IsRefusedForOneOrManyRowsAsync` |
| `TR_PublishEvidence_Guard` (AFTER UPDATE) | `ApprovalId`, the image facts, `ApprovedContentHash` and `CreatedAtUtc` are immutable; `RemotePublicationId` and `PublishedAtUtc` are set once | Same as above | Set-based; one violating row refuses all | `50010`, `50012` | I: `Update_EvidencePublicationFields_AreSetOnceThenRefusedAsync`, `Update_EvidenceImageColumns_AreRefusedAsync`, `Update_EvidenceApprovalId_IsRefusedAsync`, `Update_ManyEvidenceOneViolates_RefusesAllRowsAsync` |
| `TR_PublishEvidence_NoDelete` (INSTEAD OF DELETE) | Evidence outlives the image and is never deleted | No constraint can forbid `DELETE` | Any delete is refused | `50001` | I: `Delete_Evidence_IsRefusedForOneOrManyRowsAsync` |
| `TR_PublishAuditEntries_AppendOnly` (INSTEAD OF UPDATE, DELETE) | The audit trail is append-only | No constraint can forbid `UPDATE` or `DELETE` | Any update or delete is refused; inserts are unaffected | `50001` | I: `Update_PublishAuditEntry_IsRefusedForOneOrManyRowsAndTheRowIsUnchangedAsync`, `Delete_PublishAuditEntry_IsRefusedForOneOrManyRowsAsync`, `Insert_AuditEntryWithNullApprovalAndJob_IsAcceptedAsync` |

The `Down` guard is not a trigger but is documented here with the same fields. Invariant: rolling the migration back never loses data. A CHECK or FK cannot protect against a schema operation. It is `SET XACT_ABORT ON;` followed by a single `IF EXISTS (...) OR EXISTS (...) THROW 50020` statement, first in `Down`, over all eight tables, so a refused `Down` has dropped nothing. `SET XACT_ABORT ON` makes the `THROW` roll back the surrounding transaction, so when the generated `docs/social-publishing-migration-down.sql` is run by hand (SSMS, sqlcmd) the session is left with `@@TRANCOUNT = 0` and no locks (test `DownScript_RunManuallyWithARowPresent_RollsBackAndLeavesNoOpenTransactionAsync` runs that file with a row present and asserts it, and that nothing was dropped); EF's own `Down` still rolls back through the migrator. The guard takes no lock: `Down` is Owner-run only with the API stopped, as the approved deployment procedure requires, so no row can be committed between the guard and the `DROP TABLE` statements. Tests: `PublishingMigrationTests.Down_OneRowInOnlyThisNewTable_ThrowsTheGuardErrorAndDropsNothingAsync` (one case per table: the foreign keys of the table under test are disabled so that its single row needs no parent row, every other table stays empty), `Down_EmptyTables_RemovesExactlyTheNewObjectsAndUpCanBeReappliedAsync`, `Down_StartsWithTheSingleGuardThenDropsOnlyTheNewTriggersAndTables`.

## 12. Differences between the review text and the implementation

| Topic | Review text (sections 0 to 10) | Implemented |
|---|---|---|
| Triggers | 10 required plus three optional | 13: the ten, the job lease trigger (Owner decision 2) and the two attempt triggers (Owner decision 3); the evidence-consistency trigger O3 is deferred |
| `CK_PublishJobs_AttemptRequiresToken` | `[CurrentAttemptId] IS NULL OR [FencingToken] > 0` | Also requires the attempt id not to be the empty guid |
| Claim order | Job update, then attempt insert | Attempt insert, then job update (trigger `TR_PublishJobs_LeaseAttempt`); B3 must take the job row lock with an `UPDLOCK` read first |
| Enum and id columns | Default collation | `Latin1_General_100_BIN2` on destinations, remote ids, storage keys, hashes, zone ids, account ids and every enum-name column (Owner decision F) |
| Default-constraint names | not specified | EF creates unnamed defaults (six of them), which SQL Server names `DF__...__<hash>`; the tests ignore the random suffix |
| `PublishAttempts` recorded attempt freeze | `Outcome` write-once with one resolution | Also freezes `OutcomeRecordedAtUtc`, `CompletedAtUtc`, `DetailRedacted` and the write-once columns of a recorded attempt whose outcome did not change |
| Visibility of `Stored*` types | internal | internal; `InternalsVisibleTo("IntegrationTests")` is added to the Infrastructure project so the integration tests can exercise the EF mapping |
| Filtered index text | not specified | `UX_PublishApprovals_Live` is `UNIQUE (DraftId, Platform) WHERE State IN ('Pending', 'Approved')` |
| Review scripts | `docs/social-publishing-migration.sql` and `-down.sql` | Also `docs/social-publishing-migration-idempotent.sql` (CLI output, scoped from `AddSocialDrafts`, checked against the migration by a test) |
| Hard delete of a draft | A draft with approval history cannot be deleted (new foreign key) | Also true before this migration for a draft with photos: `SocialDraftPhotos` references `SocialDrafts` with restrict. Section 13, "SocialDrafts and approval history" |

## 13. Verification evidence

Environment: isolated databases created and dropped by the test infrastructure on a local SQL Server Express instance. No development or production database was connected to, migrated or modified, and `dotnet ef database update` was never run.

**No unrelated schema change.**
- `dotnet ef migrations add AddSocialPublishing` produced `20261215170323_AddSocialPublishing` whose `Up` has only `CreateTable` (8), `CreateIndex` (19) and the hand-added `Sql` operations (13 triggers). Test `Up_OnlyCreatesTheEightTablesTheirIndexesAndTheTriggers` fails on any other operation, any table outside the eight, any foreign key to a table outside the eight plus `SocialDrafts`, and any non-restrict foreign key.
- `git diff --numstat` of `PenguinPlankDbContextModelSnapshot.cs` against `main` is 857 insertions and 0 deletions. The added entity types are exactly `StoredDeliveryLink`, `StoredMetaConnection`, `StoredPreparedImage`, `StoredPublishApproval`, `StoredPublishAttempt`, `StoredPublishAuditEntry`, `StoredPublishEvidence`, `StoredPublishJob`, and the only relationship that points at an existing type is `StoredPublishApproval.DraftId` to `SocialDraft` (no navigation is added to `SocialDraft`).
- `PublishingMigrationTests.Up_ChangesNoExistingObjectAndCreatesTheNewOnesAsync` migrates to `20261212155008_AddSocialDrafts`, records every user object, then migrates forward: no object disappears, the columns, indexes and check constraints of every existing table are identical, and exactly 8 tables, 13 triggers, 9 foreign keys and 56 check constraints are added.
- `Migrate_ModelSnapshotHasNoPendingChangesAsync` proves the snapshot matches the model.

**Generated SQL for review** (not idempotent, not applied anywhere): `docs/social-publishing-migration.sql` (Up, from `20261212155008_AddSocialDrafts`) and `docs/social-publishing-migration-down.sql` (Down).

**Test results** (`dotnet test`, build with `-warnaserror`, `dotnet format --verify-no-changes`): the tests in `tests/IntegrationTests/Marketing/Publishing/` ran as 340 test cases (262 from the first pass, 77 in `PublishingExactComparisonTests` and the manual Down-script test added after review), and three consecutive runs of that folder each gave 340 of 340. The two principal tests (`MigrationPrincipal_...` and `HardeningScript_RunTwice_...`) ran 20 times in separate test processes with no failure. They previously failed once with "currently logged in" when dropping the login and leaked it; the drop now ends the login's sessions, clears the connection pools, retries, and runs in a `finally` block (`tests/IntegrationTests/Support/TestLogins.cs`), and the shared fixture removes `pp_test_` logins that are older than the current test run. Full `UnitTests`: 6865 passed. Full `IntegrationTests`: 1330 passed, 2 skipped, 0 failed.

**Verification items of section 10.**
- V1: done. `PublishingIdempotentScriptTests` generates the idempotent script with `IMigrator.GenerateScript(..., Idempotent)`, the call `dotnet ef migrations script --idempotent` makes, scoped from `20261212155008_AddSocialDrafts` to `20261215170323_AddSocialPublishing`, and applies it only to isolated test databases. The review copy `docs/social-publishing-migration-idempotent.sql` was produced by the CLI (`dotnet ef` 10.0.12) into a temporary file that was never applied to anything; `ReviewScripts_InTheDocsFolder_MatchTheMigrationAsGeneratedAsync` fails if either review script differs from what the migration generates. Structure: `BEGIN TRANSACTION;`, then `IF NOT EXISTS (SELECT * FROM [__EFMigrationsHistory] WHERE [MigrationId] = N'20261215170323_AddSocialPublishing') BEGIN ... END;`, `COMMIT;`, `GO`. Results: it applies cleanly to a database at `AddSocialDrafts` and leaves the same objects and history as `MigrateAsync` (`IdempotentScript_FromThePreviousMigration_AppliesCleanlyAndMatchesWhatTheMigratorBuildsAsync`); run a second time it changes nothing (`IdempotentScript_RunTwiceOnTheSameDatabase_IsANoOpTheSecondTimeAsync`); on a database already migrated by EF, holding an approved approval with its job and evidence, it changes no object, no history row and no data (`IdempotentScript_OnADatabaseAlreadyAtTheMigration_ChangesNothingAndKeepsItsRowsAsync`); the full-history idempotent script, which is what `Apply-Migrations.ps1` really runs, applied to a database at `AddSocialDrafts` adds exactly one history row (`FullHistoryIdempotentScript_OnADatabaseAtThePreviousMigration_AddsOnlyThePublishingMigrationAsync`); and the scoped script contains no `DROP`, `ALTER TABLE` or `TRUNCATE`.
- V2: done on isolated databases. `MigrationPrincipal_AppliesTheMigrationScript_CreatesTheTablesTriggersAndTheDraftForeignKeyAsync` runs the shipped `deploy/sql/01-create-migration-principal.sql` with a temporary login (dropped afterwards; the connection acts as the database user with `EXECUTE AS USER`, as `RuntimePrincipalGrantsTests` does), checks that the user belongs to exactly `db_datareader`, `db_datawriter` and `db_ddladmin` and not to `db_owner`, and applies `docs/social-publishing-migration.sql` as that user. It succeeded: the eight tables, 13 enabled triggers, `FK_PublishApprovals_SocialDrafts_DraftId` (to `SocialDrafts`) and the history row exist, and the model has no pending changes. `db_ddladmin` is therefore enough for `CREATE TRIGGER` and the foreign key reference, and script 01 needs no change. `RuntimePrincipal_CannotCreateAlterOrDropTheNewObjectsAsync` runs `02-create-runtime-principal.sql` and, as the runtime user, tries 12 statements: `CREATE TABLE`, `ALTER TABLE ... ADD`, `NOCHECK CONSTRAINT`, dropping the draft foreign key, `DROP TABLE`, `TRUNCATE TABLE`, `CREATE TRIGGER`, `DROP TRIGGER`, `DISABLE TRIGGER` on one trigger and on `ALL`, `CREATE INDEX` and `DROP INDEX`. Every one is refused (SQL Server errors 262, 1088, 2104 and 3701), and afterwards every object, all 13 triggers (enabled) are unchanged and no column was added. Script 04 was run only against the isolated database, by the part-1 test.
- V3: measured on a test database, hardware unspecified, not a guarantee (see "Duration and locks" below).
- V4: confirmed by `RejectedWrite_InsideATransaction_RollsBackTheWholeTransactionAndTheConnectionStaysUsableAsync`: for a client transaction (ADO.NET) a trigger error leaves `@@TRANCOUNT` at 0, the earlier insert of the same transaction is gone and the connection is usable. Observed separately on a scratch database: inside T-SQL `BEGIN TRY ... BEGIN CATCH`, the same error leaves the transaction doomed, with `XACT_STATE() = -1` and `@@TRANCOUNT = 1`, so the CATCH block must `ROLLBACK` it. Code that wraps a refused write in T-SQL TRY/CATCH must not assume the rollback already happened.
- V5: confirmed by `PublishingEfTests`: EF inserts and updates succeed on every trigger-bearing table, the row version is read back, and the model reports no `OUTPUT` clause on those six tables.
- V6: confirmed by `Insert_InvalidValues_ViolateTheNamedCheckConstraintAsync`: upper-case, 63-character (padded) and non-hexadecimal hashes are rejected.

**Empty and populated database comparison.**
- `Migrate_EmptyDatabaseThroughTheFullHistory_SucceedsAndTheSchemaMatchesTheModelAsync`: an empty database migrated through the whole history (`MigrateAsync()`). The applied migrations equal the declared ones, none is pending, `HasPendingModelChanges()` is false, and 8 tables and 13 triggers exist.
- `Up_PopulatedDatabase_LeavesEveryExistingTableIdenticalAndAddsOnlyOneHistoryRowAsync`: a database migrated to `AddSocialDrafts` is seeded through EF with a product and two variants, a location with a stock balance, an event, a sale and its line, a media asset, three social drafts (Draft/Draft, Scheduled/Draft, Published/Published) with three photos (one library asset, two uploads), and one row each in the legacy `PublishingDrafts`, `PublishingApprovals` and `PublishingResults`. For each of the 91 user tables except `__EFMigrationsHistory` the test records the row count, `CHECKSUM_AGG(BINARY_CHECKSUM(*))` and a SHA2-256 hash of all rows ordered by primary key (as XML). After `AddSocialPublishing` all 91 triples are identical, the eight new tables are empty, and `__EFMigrationsHistory` went from 43 to 44 rows with only `20261215170323_AddSocialPublishing` added. The test also asserts that eleven of the compared tables are non-empty, so the comparison is not vacuous.

**Duration and locks (measured on a test database, hardware unspecified; diagnostic, not a guarantee).** `Up_TenThousandDrafts_MeasuresDurationAndTheLocksTakenOnSocialDraftsAsync` clones one draft into 10,000 `SocialDrafts` rows at `AddSocialDrafts`, then:
- Runs every statement of the migration script in one explicit transaction (all but the final `COMMIT`), reads `sys.dm_tran_locks` for that session before the commit, and rolls back. Locks on `SocialDrafts`: one object-level `Sch-M` lock with status `GRANT`, taken by the foreign key and held until the transaction ends. No `Sch-S`, no other mode, no waiting request. Each of the eight new tables also holds one `Sch-M` lock.
- Runs the real `Up` through EF Core `MigrateAsync` while a second connection samples `sys.dm_tran_locks` in a loop without sleeps. The sampler made one or two samples and caught no lock because the migration finished first, so sampling is diagnostic only.
- Five runs: the statements inside the explicit transaction took 46 to 170 ms; the whole `MigrateAsync` took 231 to 544 ms (it includes reading the history table, the connection and the history insert). `SocialDrafts` held 10,000 rows before and after with identical row count and checksum.
The test asserts that the lock query returned rows, that the new tables exist after `Up`, that the rollback restored the previous state and that `SocialDrafts` is unchanged. It never asserts on time. Because the migration wraps all statements in one transaction, the `Sch-M` lock on `SocialDrafts` is held until the commit, so a concurrent query on `SocialDrafts` would be expected to wait for about the statement time measured here. That wait was not measured under concurrent load.

**SocialDrafts and approval history.**
- Hard delete: `Delete_DraftWithAnApprovedApprovalAndItsHistory_IsRejectedAndNothingIsRemovedAsync` deletes a draft that has an Approved approval, its job, evidence and an audit entry. SQL Server rejects it with error 547 naming `FK_PublishApprovals_SocialDrafts_DraftId` (`delete_referential_action = 0`, NO ACTION, no cascade); the draft, approval, job, evidence and audit rows are all still there. The same holds for approvals in Pending, Invalidated and Withdrawn (`Delete_DraftWhoseApprovalIsInAnyState_IsRejectedAsync`).
- Control: a draft that never had an approval can still be deleted with SQL (`Delete_DraftThatNeverHadAnApproval_IsStillAllowedAsync`). A draft with photos is already refused today by the `SocialDraftPhotos` foreign key, which is also restrict (`Delete_DraftWithPhotos_IsRejectedByThePhotoForeignKeyAlreadyBeforeAnyApprovalAsync`). That is existing behaviour, not an effect of this migration.
- Application code: a search of `src` (excluding migrations) for `Remove`, `RemoveRange`, `ExecuteDelete`, `ExecuteSql*`, `SqlQuery`, `DELETE FROM`, `TRUNCATE` and `EntityState.Deleted` finds no path that deletes a `SocialDraft`. `ISocialDraftStore` offers list, get, insert, content update, channel status update, content replace and photo count, add, remove and reorder. `EfSocialDraftStore.RemovePhotoAsync` removes one `SocialDraftPhoto`. The only raw SQL that names `SocialDrafts` is a `SELECT ... WITH (UPDLOCK, HOLDLOCK)`. `SocialDraftEndpoints` maps GET, POST and PUT routes and one DELETE (`/{id}/photos/{photoId}`); none deletes a draft. So there is no application operation that could surface error 547, no application-level typed-failure test was needed and no production code was changed. `DraftStore_Contract_OffersNoWayToDeleteADraft` fails if a method with `Delete`, or `Remove` without `Photo`, is added to `ISocialDraftStore`, so a future delete operation has to be designed with a typed failure for drafts that have approval history.
- Withdrawal: `Withdraw_ApprovedApprovalWithItsJobCancelled_KeepsTheDraftAndAllHistoryAsync` applies, in one transaction through raw SQL, `Approved -> Withdrawn` (allowed by trigger `TR_PublishApprovals_Guard`, rule (c); `ApprovalState` documents Withdrawn as "withdrawn by the Owner"), the job set to `Cancelled` with `TerminalAtUtc`, and an audit row. The draft, the approval (Withdrawn), the job (Cancelled), the evidence and both audit rows remain; deleting the draft is still refused; and a new approval for the same draft and platform is accepted because the live-approval index excludes Withdrawn.
- Retention: the purge code in the application is `PurgeExpiredImportPreviewsUseCase` (import previews) and the prepared-image purge (`IPreparedImagePurgeStore`, which stamps `PurgedAtUtc` on `PreparedImages`). Nothing purges drafts, so the retention of drafts with approval history is unaffected.

**Concurrency with independent connections.** `PublishingConcurrencyTests` opens two connections, each with its own transaction. The first inserts; the second starts its insert; the test then waits until `sys.dm_exec_requests` reports the second session as blocked by the first (a 60 second safety limit that only turns a defect into a failure and never decides the outcome); then the first commits or rolls back. No sleeps and no timing assertions.
- `Insert_TwoConnectionsApproveTheSameDraftAndPlatform_ExactlyOneSucceedsAndTheOtherViolatesTheLiveIndexAsync`: the second insert fails with error 2601 and a message naming `UX_PublishApprovals_Live`; exactly one live approval exists.
- `Insert_TwoConnectionsCreateAJobForTheSameApproval_ExactlyOneSucceedsAndTheOtherViolatesTheUniqueIndexAsync`: error 2601 naming `UX_PublishJobs_ApprovalId`; exactly one job exists.
- `Insert_FirstApprovalRollsBack_TheSecondConnectionSucceedsAsync`: the other order; the second insert succeeds once the first rolled back.

**Destination case sensitivity.** Already covered before this change, on the shared test database: `Insert_DestinationsDifferingOnlyByCase_AreDistinctAndHistoryQueriesDoNotMergeThemAsync` (SQL) and `Query_AttemptHistoryByDestination_DoesNotMergeDestinationsThatDifferOnlyByCaseAsync` (EF). That database uses the server's default collation, so `Collation_OrdinalColumnsInACaseInsensitiveDatabase_DoNotFollowTheDatabaseDefaultAsync` was added. It creates a database with an explicit `Latin1_General_CI_AS` default, migrates it, and asserts through `sys.columns` that 14 representative columns (destination, outcome, status, platform, state, zone id, hashes, storage key, remote and account ids) are `Latin1_General_100_BIN2` and differ from the default. It also asserts that `dest-A` and `DEST-A` are two rows, each found by its own exact filter and not by `Dest-a`; that the same filter forced to `COLLATE Latin1_General_CI_AS` returns both (so the test would notice a column that followed the default); and that a unique index over `StorageKey` keeps `Key-Case` and `key-case` apart but still refuses a true duplicate.

## 14. Open questions

1. Decision 4 (job triggers) and decisions 9, 10 and 13 are implemented as recommended but still need the Owner's confirmation (decision table at the top).
2. `TR_PublishJobs_LeaseAttempt` checks the attempt only while a lease is held, as decided. It does not require `CurrentAttemptId` to exist when the lease is NULL. Requiring it always would be stricter but would also bind jobs after a takeover or outcome; ask the Owner if the stricter rule is wanted.
3. B3 must insert the attempt row before it updates the job row on a claim (section 12). `CurrentAttemptId` has no foreign key, so EF Core has no dependency edge between the attempt `INSERT` and the job `UPDATE` and does not order them inside one `SaveChanges`: B3 inserts the attempt in a separate `SaveChanges` (same transaction) first, or uses explicit SQL, and adds an EF-level claim ordering test (the existing trigger tests use raw SQL for this sequence).
9. B3 `MetaConnections.SetStateAsync`: `CK_MetaConnections_NotConnectedHasNoCiphertext` refuses both platform states `NotConnected` while a ciphertext column is set, so the same `UPDATE` must clear the ciphertext columns. The B1 `InMemoryMetaConnectionStore.SetStateAsync` does not clear tokens and so accepts a write the database refuses. B3 aligns the fake and adds a contract test that both implementations pass. The fake is not changed in B2.
10. The `Down` guard takes no lock. `Down` runs only with the API stopped, as the approved deployment procedure requires; with that, no row can be committed between the guard and the `DROP TABLE` statements. A `TABLOCKX, HOLDLOCK` hint on the eight tables would close the gap for a run with the API up, and is not used.
4. `deploy/sql/04-harden-social-publishing.sql` is covered by `PublishingHardeningScriptTests`, which creates and drops a temporary login on the test server, as `RuntimePrincipalGrantsTests` already does.
5. The duration and lock figures come from a 10,000-draft database on a development machine with no concurrent load. To see the real figure, restore the pre-migration backup to a scratch database and run the same measurement there; it needs no change to the tests beyond the data.
6. No application operation deletes a draft. If G2-D or later adds one, it must return a typed failure for drafts that have approval history instead of letting error 547 reach the caller.
7. Without script 04 the runtime login can still `UPDATE` and `DELETE` the publishing tables through `db_datawriter`; only the triggers stop a refused change, and the login cannot disable them (checked). Applying script 04 stays an Owner decision.
8. The principal checks act as the database user with `EXECUTE AS USER`; they do not sign in with a SQL login, so server-level login properties and the password policy are not exercised.
