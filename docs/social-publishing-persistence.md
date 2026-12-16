# Social publishing persistence plan (G2-B, tasks 2.1 to 2.11)

> **Status: the B2 schema in this document (sections 3 to 6) is a PROPOSAL pending Owner approval. No migration exists yet, no table has been created and nothing has been applied to any database.** Owner decisions D1 to D8 (dated 2026-12-14) are recorded in section 1.1 as Decided. The B1 Application ports and in-memory fakes are implemented and described in section 12.

Review and planning document for G2-B. It is not a spec change. It was written from `origin/main` at `68dcccd` ("G2-A3 corrections", PR #67), before any B code. Sources: `.kiro/specs/social-publishing-g2/{requirements,design,tasks}.md`, `src/PenguinPlank.Domain/Marketing/Publishing/*` (A1 to A3), `src/PenguinPlank.Infrastructure/**`, `src/PenguinPlank.Application/Marketing/Publishing/*`, `deploy/**`, `tests/IntegrationTests/**`, `.github/workflows/ci.yml`.

## 1. Summary recommendation and PR plan

Build G2-B as four PRs in the order the design already lists, with one change: merge B1 (ports and fakes) first and alone, so G2-D and G2-E can start against fakes while B2 and B3 are reviewed. B2 is one additive migration, `AddSocialPublishing`, which creates eight new tables, their indexes, check constraints and SQL triggers, and touches no existing table. B3 implements the EF stores with conditional single-statement claims, fencing-token-guarded outcome writes and composite store methods for the three one-transaction obligations. B4 (vault, certificate loader, prepared-image store, secret source) is independent of B2 and B3 and can be built in parallel after B1, using only generated test certificates and fake tokens. Persistence entities live in Infrastructure as `Stored*` classes mapped to the A1 to A3 Domain types, not as new Domain entities (D4). Enums are stored as strings with named check constraints, as `SocialDrafts` does (D4). The design errata of section 3.2 are approved (D2): the design data model omitted columns the merged Domain types and the purge policy need (attempt `Destination`, job terminal time, evidence content hash, Instagram account-type confirmation), and it contradicted D15 on evidence columns. No part of the plan drops, rewrites or encrypts existing data (section 10).

### 1.1 Owner decisions (2026-12-14)

All eight open decisions of section 11 were answered by the Owner on 2026-12-14. They are **Decided**; the sections below were updated to match.

| # | Decision | Decided |
|---|---|---|
| D1 | Post URL | Add a nullable `PublishJobs.RemotePostUrl` column and store the actual remote post URL. It is never assumed reconstructible from the post id, and it is kept independently of prepared-image retention. It is not copied to evidence or attempts. |
| D2 | Design alignment | Approved. The design data model and the traceability are aligned with the merged Domain types (errata E1 to E10, section 3.2): attempt `Destination`, job `TerminalAtUtc`, evidence `ApprovedContentHash`, `RemotePublicationId` and `MimeType`, nullable `RemotePostUrl`, and the others. |
| D3 | Approval and job invariant | Enforced in the database and by tests. The persistence sequence is: insert the approval as Pending, insert the job (and the evidence row), then transition the approval to Approved, all in ONE atomic transaction. There is no circular insert, and no later deletion or reassignment of the required job. The B1 port `IPublishingApprovalStore.ApproveAsync` has exactly this shape. |
| D4 | Persistence shape | String enums with named check constraints, Infrastructure persistence entities (`Stored*`), bounded lengths, explicit value conversions and constraints. **Renaming an enum member afterwards is a data migration** (stored names must be rewritten and the check constraint replaced), so a pinning test fails on any rename. |
| D5 | Permissions hardening | An optional least-privilege permission script (the `DENY` lines of section 5), reviewed separately from the migration. It is never applied automatically and is not part of any PR's apply step. |
| D6 | Data Protection package | Add a pinned `Microsoft.AspNetCore.DataProtection` reference only in B4, after checking its transitive dependencies (and `dotnet list package --vulnerable`). No package is added in B1, B2 or B3. |
| D7 | Vault initialisation | The vault requires explicit first-time initialisation. An existing installation with missing or unreadable keys fails closed. An initialisation marker alone never permits silent replacement of a missing key ring. B4 tests missing keys, a wrong certificate, an incomplete restore, rotation and host migration, using fake credentials only. |
| D8 | Key ring location | Configurable, in a dedicated directory outside the FileStore root, source control, deployment directories and media backups. Suggested default for the production host: `C:\ProgramData\PenguinPlank\DataProtection\SocialPublishing`. The location is validated at startup (B4). The B1 port and health contract express the states (`VaultStatus.KeyRingLocationInvalid`, `KeysMissing`, `KeysUnreadable`, `NotInitialised`). |

| PR | Tasks | Content | Depends on | Applied to a database by the PR |
|---|---|---|---|---|
| B1 | 2.1 | Application ports, claim and result types, in-memory fakes, fake vault, contract tests (implemented, section 12) | G2-A | No |
| B2 | 2.2, schema half of 2.10 | `Stored*` entities, configurations, DbSets, migration `AddSocialPublishing`, triggers, schema/migration tests against real SQL Server | B1 (types only) | No (tests use throwaway databases) |
| B3 | 2.3, behavior half of 2.10 | EF stores, concurrency, fencing, atomicity, purge re-check tests | B1, B2 | No |
| B4 | 2.4 to 2.9, 2.11 | `DataProtectionTokenVault`, certificate loader, `LocalPreparedImageStore`, `ISecretSource`, vault tests, recovery-cycle test | B1 | No |

## 2. Existing persistence infrastructure: reuse versus new

| Concern | Reuse (path) | Genuinely new |
|---|---|---|
| Context and model | `Infrastructure/Persistence/PenguinPlankDbContext.cs`: `ApplyConfigurationsFromAssembly`, `ApplyBaseEntityConvention` (Guid key, `datetimeoffset` timestamps, `rowversion` for `VersionedEntity`), `ApplyNoCascadeDeleteConvention` (restrict by default) | Eight `DbSet` properties; one configuration class per table in a new folder `Infrastructure/Marketing/Publishing/` |
| Base types | `Domain/Common/Entity.cs` (`Id`, `CreatedAtUtc`, `UpdatedAtUtc`), `VersionedEntity.cs` (`byte[] RowVersion`) | `Stored*` classes deriving from them |
| Enum and check convention | `Marketing/SocialDraftConfiguration.cs`: `HasConversion<string>()`, `HasMaxLength`, named `CK_<Table>_<Column>` constraints | Same, applied to the publishing enums |
| Immutable columns in EF | `Auditing/AuditEntryConfiguration.cs`: `SetAfterSaveBehavior(PropertySaveBehavior.Throw)` | Same, applied to immutable approval, evidence and image columns |
| Triggers | `Migrations/20261203153147_AddLedgerAppendOnlyTriggers.cs` (`INSTEAD OF UPDATE, DELETE` with `THROW 50001`, created through `EXEC(N'...')`); `Inventory/InventoryMovementConfiguration.cs` uses `table.HasTrigger(name)` | Triggers for approvals, prepared images, evidence, audit; `HasTrigger` on each of those tables |
| Filtered indexes | `Catalog/ProductVariantConfiguration.cs` (`HasFilter`), `deploy/Apply-Migrations.ps1` already runs `sqlcmd -I` for them | Filtered unique indexes for approvals and the current connection |
| Conditional single-statement writes | `ExecuteUpdateAsync` in `Integrations/EfSyncCheckpointStore.cs`, `Catalog/Import/EfImportPreviewStore.cs`; `ExecuteSqlInterpolatedAsync` in `Inventory/EfStockCommandService.cs`; lease SQL in `Integrations/EfWorkLeaseStore.cs` | Claim, take-over, fenced outcome writes |
| Transactions and concurrency | `Persistence/EfTransactionRunner.cs` (throws on nesting), `Persistence/Concurrency/EfConcurrentUpdateExecutor.cs` (`If-Match` rowversion to `StaleVersion`) | Composite store methods that join an ambient transaction when one exists |
| Duplicate-key handling | `Idempotency/EfIdempotencyStore.cs` (SQL errors 2627 and 2601) | Same translation for the unique indexes |
| Audit | `Auditing/AuditSaveChangesInterceptor.cs` (records property names only, never values; needs an `ActorContext`); `AuditEntries` | `PublishAuditEntries` (separate, append-only, domain events). Interceptor unchanged |
| File stores | `Marketing/LocalSocialPhotoStore.cs`, `Media/LocalAttachmentFileStore.cs` (root `FileStore:RootPath`, random keys, folder constant) | `LocalPreparedImageStore`, folder `publish-prepared` |
| Data Protection | `Api/Composition/ServiceCollectionExtensions.cs:209` `services.AddDataProtection()` for Identity only (left untouched) | A separate `DataProtectionProvider` inside the vault; the `Microsoft.AspNetCore.DataProtection` package is not referenced by `PenguinPlank.Infrastructure.csproj` today (D6: added in B4 only) |
| Options | `Application/Marketing/Publishing/SocialPublishingOptions.cs` and `SocialPublishingDataProtectionOptions.cs` (A2, validated, not yet bound or registered anywhere in the Api) | Binding and DI registration |
| Hosted services | `ImportPreviewRetentionHostedService`, `IntegrationWorkerHostedService` patterns | None in G2-B (scheduler and purge services belong to G2-D) |
| Deploy | `deploy/Apply-Migrations.ps1` (idempotent script, migration login `db_ddladmin`), `deploy/backup/Backup-PenguinPlank.ps1` (database plus media root), `deploy/sql/02-create-runtime-principal.sql` (`DENY UPDATE, DELETE` on `AuditEntries`) | Optional `DENY` lines for the new append-only tables (Owner-run, outside the migration) |
| Tests | `tests/IntegrationTests/Persistence/SqlServerDatabaseFixture.cs` (one real database per class, `MigrateAsync`), `LumberRecipePartsMigrationTests.cs` (migrate to a previous migration, seed, migrate forward, test `Down`), `Support/SqlServerTestEnvironment.cs`; CI `ubuntu-latest` with a real SQL Server container | Publishing store and trigger test classes under `tests/IntegrationTests/Marketing/Publishing/` |

Legacy tables to leave alone: `PublishingDrafts`, `PublishingApprovals` and `PublishingResults` already exist from `InitialSchema` ("designed-only", configurations in `Infrastructure/Publishing/`, entities in `Domain/Publishing/`). Nothing else uses them. Their names are one word away from the new `PublishApprovals`. Recommendation: do not edit or drop them in G2, and use the folder `Infrastructure/Marketing/Publishing/` for the new work so the two do not mix.

## 3. Proposed SQL Server tables

Conventions for every table: `Id uniqueidentifier` primary key, `CreatedAtUtc` and `UpdatedAtUtc` `datetimeoffset NOT NULL` (from `Entity`). Enums are stored as their member names (`nvarchar`) with a named check constraint listing the allowed names; a pinning test fails when an enum gains or renames a member. Every foreign key is `ON DELETE NO ACTION` (EF `Restrict`). No cascades. `[I]` marks a column that is immutable after insert. "RV" means `rowversion` (class derives from `VersionedEntity`).

### 3.1 Tables

**`MetaConnections`** (RV). Maps to `ConnectionState`, `OwnerConfirmations`, `TokenExpiryState` inputs, `PermissionSetEvaluator` inputs.

| Column | Type | Null | Notes |
|---|---|---|---|
| `Route` | nvarchar(24) | no | `FacebookLogin` or `InstagramLogin` (`MetaRoutePolicy`); CK |
| `IsCurrent` | bit | no | New. Filtered unique index `UX_MetaConnections_Current` on `IsCurrent` where `IsCurrent = 1` gives "one active row" |
| `FacebookState`, `InstagramState` | nvarchar(16) | no | `ConnectionState` names; CK |
| `GrantedScopes` | nvarchar(2000) | no | Permission names only |
| `TokenType` | nvarchar(32) | yes | |
| `IssuedAtUtc`, `ExpiresAtUtc`, `DataAccessExpiresAtUtc` | datetimeoffset | `ExpiresAtUtc`, `DataAccessExpiresAtUtc` yes | |
| `TokenInvalidatedAtUtc` | datetimeoffset | yes | New. Records "Meta reported the token invalid" (`TokenExpiryState.InvalidatedByMeta`) |
| `TokenLastFour` | nchar(4) | yes | Requirement 4.8 |
| `UserTokenCiphertext`, `PageTokenCiphertext` | varbinary(max) | yes | **The only encrypted columns.** Data Protection output |
| `PageId`, `InstagramAccountId` | nvarchar(64) | yes | Identifiers, not secrets |
| `InstagramAccountType`, `VisibilityStatus` | nvarchar(16) | no | `Unknown` default; CK |
| `InstagramAccountTypeConfirmedAtUtc`, `PagePublishingAuthorizationConfirmedAtUtc`, `PageTwoFactorConfirmedAtUtc` | datetimeoffset | yes | The first is new; `OwnerConfirmations` has three timestamps and the design lists two |
| `ConnectStateHash` | binary(32) | yes | SHA-256 of the single-use connect state. No B1 port reads or writes it; task 5.2 [G2-E2] (`ConnectionService`) owns its storage operations |
| `ConnectStateExpiresAtUtc` | datetimeoffset | yes | |

Check: ciphertext columns null when the matching platform state is `NotConnected`. No immutable columns.

**`PreparedImages`** (not RV). `PreparedImageRef`, `PreparedImageFacts`, `PreparedImagePurgePolicy`.

| Column | Type | Null | Notes |
|---|---|---|---|
| `StorageKey` | nvarchar(200) | no | [I], unique index; random key |
| `MimeType` | nvarchar(100) | no | [I], CK = `image/jpeg` |
| `SizeBytes` | bigint | no | [I], CK > 0 |
| `Width`, `Height` | int | no | [I], CK > 0 |
| `Sha256` | char(64) | no | [I], lower-case hex CK (binary collation) |
| `SourcePhotoId` | uniqueidentifier | no | [I], no FK (original may be removed from the draft) |
| `PurgedAtUtc` | datetimeoffset | yes | Settable once from NULL |

**`PublishApprovals`** (RV). Immutable snapshot. `ApprovalSnapshot`, `ApprovalContent`, `ApprovalState`, `InvalidationFingerprint`, `InvalidationTrigger`.

| Column | Type | Null | Notes |
|---|---|---|---|
| `DraftId` | uniqueidentifier | no | [I], FK to `SocialDrafts` |
| `Platform` | nvarchar(16) | no | [I], `PublishingPlatform` |
| `State` | nvarchar(16) | no | **Mutable.** `ApprovalState` names |
| `Caption` | nvarchar(max) | no | [I] |
| `PreparedImageId` | uniqueidentifier | no | [I], FK to `PreparedImages` |
| `PreparedImageSha256` | char(64) | no | [I] |
| `PlannedAtUtc` | datetimeoffset | no | [I] |
| `PlannedLocalDateTime` | datetime2(0) | no | [I], display metadata |
| `SchedulingZoneId` | nvarchar(64) | no | [I] |
| `FallbackOccurrence` | nvarchar(8) | yes | [I], `First` or `Second` |
| `PostIntent` | nvarchar(16) | yes | [I], `PostIntent` names |
| `ImageRemediationKind` | nvarchar(16) | yes | [I], `Crop`, `Pad`, `Replace`; NULL means none (`ImageRemediation.Kind` is nullable) |
| `ImageRemediationParameters` | nvarchar(200) | no | [I]. Plain text such as `crop:x=..;y=..;w=..;h=..` (the design says JSON; the Domain type produces text) |
| `ImageConfirmedAtUtc` | datetimeoffset | no | [I] |
| `SourceType` | nvarchar(16) | no | [I], same CK values as `SocialDrafts` |
| `SourceId` | uniqueidentifier | no | [I], no FK (source may be deleted) |
| `AcknowledgedWarningCodes` | nvarchar(1000) | no | [I], sorted comma-separated `SocialWarningCode` names |
| `ContentHash` | char(64) | no | [I]. Must equal `ApprovalContentHasher.Hash(content)` of the stored columns |
| `InvalidationFingerprint` | nvarchar(max) | no | [I], versioned JSON of `InvalidationFingerprint` (same approach as `SocialDrafts.FactsSnapshot`) |
| `InvalidatedTrigger` | nvarchar(32) | yes | **Mutable**, `InvalidationTrigger` names |
| `CreatedBy` | uniqueidentifier | no | [I], Owner actor id |
| `ApprovedAtUtc` | datetimeoffset | yes | New. Write-once when state moves to `Approved` (feeds `ApprovalSnapshot.ApprovedAtUtc`) |
| `StateChangedAtUtc` | datetimeoffset | no | **Mutable** |

Mutable set: `State`, `InvalidatedTrigger`, `StateChangedAtUtc`, `ApprovedAtUtc` (once), `UpdatedAtUtc`, `RowVersion`.
Indexes: `UX_PublishApprovals_Live` unique on (`DraftId`, `Platform`) where `[State] IN ('Pending','Approved')`; index on `PreparedImageId`.
Note (corrected, erratum E10): `ApprovalContentHasher.Hash` DOES hash `ImageConfirmedAtUtc`. The exact field is `content.Remediation.ConfirmedAtUtc.UtcTicks`, written as the last field of the hash (after the remediation kind and parameters). `ApprovalContent` (and so `ContentHash`) does not include `PlannedLocalDateTime`, `SchedulingZoneId`, `FallbackOccurrence`, `CreatedBy` or the invalidation fingerprint. Those columns are immutable and not covered by the hash. If the Owner wants them hashed, that is an A2 change, not a B change.

**`PublishJobs`** (RV). `PublishStatus`, `HoldReason`, `FencingPolicy`.

| Column | Type | Null | Notes |
|---|---|---|---|
| `ApprovalId` | uniqueidentifier | no | [I], FK to `PublishApprovals`, **unique** (one job per snapshot and platform) |
| `Status` | nvarchar(32) | no | `PublishStatus` names; CK |
| `RemoteContainerId`, `RemotePostId` | nvarchar(128) | yes | Written once each |
| `RemotePostUrl` | nvarchar(2048) | yes | Decided (D1): the actual URL as the platform returned it, never derived from the post id, independent of image retention |
| `ContainerReadyAtUtc` | datetimeoffset | yes | |
| `FencingToken` | bigint | no | Default 0, incremented in the claim statement |
| `CurrentAttemptId` | uniqueidentifier | yes | Attempt of the latest claim. No FK (avoids a job/attempt cycle) |
| `ClaimedAtUtc`, `LeaseExpiresAtUtc` | datetimeoffset | yes | Lease |
| `HoldReason` | nvarchar(32) | yes | `HoldReason` names; CK |
| `LastErrorRedacted` | nvarchar(2000) | yes | Redactor output only |
| `NextAttemptAtUtc` | datetimeoffset | yes | |
| `FailedAtUtc` | datetimeoffset | yes | Set on Failed, cleared on retry |
| `TerminalAtUtc` | datetimeoffset | yes | New. Set when `Published` or `Cancelled`. `ImageReference.ForJob(status, terminalAtUtc)` needs it and the design has no column for Cancelled |

The design's `ClaimId` duplicates `CurrentAttemptId`; recommend dropping it.
Checks: `(FencingToken = 0 AND CurrentAttemptId IS NULL) OR (FencingToken > 0 AND CurrentAttemptId IS NOT NULL)`; `(LeaseExpiresAtUtc IS NULL) = (ClaimedAtUtc IS NULL)` written as an explicit OR; `Status = 'Published'` requires `RemotePostId` or `RemotePostUrl` (the design check, which allows manual resolution with a URL only); `(Status IN ('Published','Cancelled')) = (TerminalAtUtc IS NOT NULL)`; `(Status = 'Failed') = (FailedAtUtc IS NOT NULL)`. Add the `Held` implies `HoldReason` check only after confirming it against `PublishStatusMachine.ImpliedHoldReason`.
Index: `IX_PublishJobs_Status_NextAttemptAtUtc` (design). The scheduler joins `PublishApprovals` for `PlannedAtUtc` and `Platform`.

**`PublishAttempts`** (RV). `PublishAttemptRecord`, `AttemptOutcome`.

| Column | Type | Null | Notes |
|---|---|---|---|
| `JobId` | uniqueidentifier | no | [I], FK to `PublishJobs` |
| `Destination` | nvarchar(64) | no | [I]. **New.** `PublishAttemptRecord.Destination` is required and the policies throw on a mixed destination, but the design table has no such column. Value: the Page id or Instagram account id in force at claim time |
| `AttemptNumber` | int | no | [I], CK >= 1 |
| `FencingToken` | bigint | no | [I], CK > 0, equals the job's token at claim |
| `StartedAtUtc` | datetimeoffset | no | [I] |
| `PublishCallStartedAtUtc` | datetimeoffset | yes | Write-once |
| `OutcomeRecordedAtUtc` | datetimeoffset | yes | |
| `CompletedAtUtc` | datetimeoffset | yes | |
| `Outcome` | nvarchar(32) | no | `AttemptOutcome` names, default `Pending`; CK. `(Outcome = 'Pending') = (OutcomeRecordedAtUtc IS NULL)` |
| `RemoteContainerId`, `RemotePostId` | nvarchar(128) | yes | Written once each |
| `DetailRedacted` | nvarchar(2000) | yes | |

Indexes: unique (`JobId`, `AttemptNumber`); unique (`JobId`, `FencingToken`) as a second backstop (one claim, one attempt); filtered index on `JobId` where `PublishCallStartedAtUtc IS NOT NULL AND OutcomeRecordedAtUtc IS NULL` for the outstanding-call scan. `Platform` for the Domain record comes from the join job to approval. `HasOutstandingPublishCall` maps to the filtered-index predicate.

**`PublishEvidence`** (not RV). `PublishEvidence` record.

| Column | Type | Null | Notes |
|---|---|---|---|
| `ApprovalId` | uniqueidentifier | no | [I], FK to `PublishApprovals`, unique. **No FK to `PreparedImages`** |
| `ImageSha256` | char(64) | no | [I] |
| `ImageWidth`, `ImageHeight` | int | no | [I], CK > 0 |
| `ImageSizeBytes` | bigint | no | [I], CK > 0 |
| `ImageMimeType` | nvarchar(100) | no | [I], CK = `image/jpeg` |
| `ApprovedContentHash` | char(64) | no | [I]. **New.** The Domain record has it; the design table does not |
| `RemotePublicationId` | nvarchar(128) | yes | Write-once. The design calls it `RemotePostId`; the Domain record uses `RemotePublicationId` |
| `PublishedAtUtc` | datetimeoffset | yes | Write-once |

Drop the design's `RemoteContainerId` and `RemotePostUrl` columns from evidence: D15, Requirement 12.15 and task 1.24 say container and post identifiers stay on `PublishAttempts` and evidence does not duplicate them. The Domain `PublishEvidence` record can only be constructed once published, so the mapper builds it from complete rows.

**`DeliveryLinks`** (not RV). `DeliveryLink` record, `DeliveryUrlPolicy`.

| Column | Type | Null | Notes |
|---|---|---|---|
| `PreparedImageId` | uniqueidentifier | no | [I], FK to `PreparedImages` |
| `ApprovalId` | uniqueidentifier | no | [I], FK to `PublishApprovals` (the design lists the column without saying FK; recommend FK) |
| `TokenHash` | binary(32) | no | [I], unique index. Only the hash is stored |
| `IssuedAtUtc`, `ExpiresAtUtc` | datetimeoffset | no | [I], CK `ExpiresAtUtc > IssuedAtUtc` |
| `RevokedAtUtc` | datetimeoffset | yes | Settable once |
| `ServeCount` | int | no | Default 0, incremented with `ServeCount = ServeCount + 1` |

Index: `IX_DeliveryLinks_ExpiresAtUtc`. `DeliveryLink.IsRevoked` comes from `RevokedAtUtc`, `IsImagePurged` from the joined `PreparedImages.PurgedAtUtc`.

**`PublishAuditEntries`** (append-only, not RV).

| Column | Type | Null | Notes |
|---|---|---|---|
| `OccurredAtUtc` | datetimeoffset | no | |
| `ActorType` | nvarchar(16) | no | `Owner` or `System`; CK |
| `ActorId` | uniqueidentifier | yes | |
| `EventType` | nvarchar(64) | no | No CK: the event set grows in G2-D to G2-F |
| `ApprovalId`, `JobId` | uniqueidentifier | yes | Recommend FKs (restrict), since approvals and jobs are never deleted |
| `DetailRedacted` | nvarchar(2000) | no | Redactor output only |
| `OwnerAuthorizationRef` | nvarchar(200) | yes | |

Indexes: (`ApprovalId`, `OccurredAtUtc`) per design; add (`JobId`, `OccurredAtUtc`). Every column immutable.

**Not needed as tables.** Reconciliation records: outcomes live on `PublishAttempts` (`Outcome`, remote ids, `ReconciledNoMatch`) and the job status, with the audit entry; no table. Credential and certificate warnings: computed on read by `TokenExpiryPolicy` and `CertificateExpiryPolicy` with `TimeProvider`; nothing is persisted. Idempotency reuses the existing `IdempotencyRecords`. The Owner-decision "unresolved failure attention" is derived from `FailedAtUtc`.

### 3.2 Design errata (approved by the Owner on 2026-12-14, D2): design data model versus merged Domain and tasks

| # | Item | Design says | Domain or task needs | Recommendation |
|---|---|---|---|---|
| E1 | Attempt destination | No column | `PublishAttemptRecord.Destination` required | Add `PublishAttempts.Destination` |
| E2 | Job terminal time | None | `ImageReference.ForJob(status, terminalAtUtc)`; Cancelled has no time anywhere | Add `PublishJobs.TerminalAtUtc` |
| E3 | Evidence columns | Container id, post id, post URL | D15, 12.15, task 1.24: no duplication; Domain has `RemotePublicationId`, `ApprovedContentHash` | Use the Domain set (section 3.1) |
| E4 | Instagram account-type confirmation | Two confirmation timestamps | `OwnerConfirmations` has three | Add `InstagramAccountTypeConfirmedAtUtc` |
| E5 | Token invalid report | None | `TokenExpiryState.InvalidatedByMeta` needs stored knowledge | Add `TokenInvalidatedAtUtc` |
| E6 | "One active row" | No column | A filtered index needs a column | Add `IsCurrent` |
| E7 | `ClaimId` | Present | Duplicates `CurrentAttemptId` | Drop `ClaimId` |
| E8 | Remediation parameters | JSON | `ImageRemediation.Parameters` is text | `nvarchar(200)` text |
| E9 | `ApprovedAtUtc` | Not listed | `ApprovalSnapshot.ApprovedAtUtc` | Add write-once column (needed for D3) |
| E10 | Hash coverage | Local time, zone, fallback, confirmed-at columns | **Corrected (Owner decision 2026-12-15).** `ApprovalContentHasher` hashes `Remediation.ConfirmedAtUtc.UtcTicks` (stored as `ImageConfirmedAtUtc`), so that column is hashed. `PlannedLocalDateTime`, `SchedulingZoneId`, `FallbackOccurrence`, `CreatedBy` and the fingerprint are not hashed | Keep all of them as immutable columns; `ImageConfirmedAtUtc` is covered by the hash and by the immutability trigger. The numeric values of the integer-hashed enums are pinned by test |

**Post URL (Decided, D1).** Tasks 2.2 and Requirement 12.15 intend a URL derived from `RemotePostId` and the platform. A Facebook post URL can be derived from the post id. An Instagram permalink cannot be derived from the media id through any documented Graph API rule; it comes from the `permalink` field of a read. The planner already stores `FacebookPostUrl` and `InstagramPostUrl` (2048) on `SocialDrafts`, and the design's `PublishJobs` check allows a job to be `Published` with a URL only (manual resolution). **Decided (D1):** keep the nullable `PublishJobs.RemotePostUrl` (design already has it, set by the gateway read or by manual resolution), derive nothing in SQL, and keep URL out of `PublishEvidence` and `PublishAttempts`. The alternative (derive only) saves one column but cannot serve Instagram or manual resolution.

## 4. Schema diagram

```mermaid
erDiagram
    SocialDrafts ||--o{ PublishApprovals : "DraftId (restrict)"
    PreparedImages ||--o{ PublishApprovals : "PreparedImageId (restrict)"
    PreparedImages ||--o{ DeliveryLinks : "PreparedImageId (restrict)"
    PublishApprovals ||--o| PublishJobs : "ApprovalId unique (restrict)"
    PublishApprovals ||--o| PublishEvidence : "ApprovalId unique (restrict)"
    PublishApprovals ||--o{ DeliveryLinks : "ApprovalId (restrict)"
    PublishJobs ||--o{ PublishAttempts : "JobId (restrict)"
    PublishApprovals ||--o{ PublishAuditEntries : "ApprovalId nullable (restrict)"
    PublishJobs ||--o{ PublishAuditEntries : "JobId nullable (restrict)"
    MetaConnections {
        uniqueidentifier Id PK
        bit IsCurrent "unique where 1"
        varbinary UserTokenCiphertext "encrypted"
        varbinary PageTokenCiphertext "encrypted"
        rowversion RowVersion
    }
    PreparedImages {
        uniqueidentifier Id PK
        nvarchar StorageKey UK
        char Sha256
        datetimeoffset PurgedAtUtc "set once"
    }
    PublishApprovals {
        uniqueidentifier Id PK
        uniqueidentifier DraftId FK
        nvarchar Platform
        nvarchar State "only mutable column group"
        char ContentHash
        rowversion RowVersion
    }
    PublishJobs {
        uniqueidentifier Id PK
        uniqueidentifier ApprovalId FK,UK
        nvarchar Status
        bigint FencingToken
        uniqueidentifier CurrentAttemptId
        datetimeoffset LeaseExpiresAtUtc
        rowversion RowVersion
    }
    PublishAttempts {
        uniqueidentifier Id PK
        uniqueidentifier JobId FK
        nvarchar Destination
        int AttemptNumber "unique with JobId"
        bigint FencingToken "unique with JobId"
        datetimeoffset PublishCallStartedAtUtc
        datetimeoffset OutcomeRecordedAtUtc
        nvarchar RemoteContainerId
        nvarchar RemotePostId
    }
    PublishEvidence {
        uniqueidentifier Id PK
        uniqueidentifier ApprovalId FK,UK
        char ImageSha256
        nvarchar ImageMimeType
        nvarchar RemotePublicationId "no FK to PreparedImages"
    }
    DeliveryLinks {
        uniqueidentifier Id PK
        binary TokenHash UK "hash only"
        datetimeoffset ExpiresAtUtc
        datetimeoffset RevokedAtUtc
    }
    PublishAuditEntries {
        uniqueidentifier Id PK
        nvarchar EventType
        nvarchar DetailRedacted "append-only"
    }
```

`MetaConnections` has no relationships: tokens are looked up by platform and `IsCurrent`, and `PageId` and `Destination` are copied values.

## 5. EF Core configuration and migration plan

**Classes (new folder `Infrastructure/Marketing/Publishing/`, namespace `PenguinPlank.Infrastructure.Marketing.Publishing`).**

| Class | Role |
|---|---|
| `Stored*` entities (`StoredMetaConnection`, `StoredPublishApproval`, `StoredPublishJob`, `StoredPublishAttempt`, `StoredPreparedImage`, `StoredPublishEvidence`, `StoredDeliveryLink`, `StoredPublishAuditEntry`) | Internal, derive from `Entity` or `VersionedEntity`. Used instead of Domain classes because the A1 to A3 types are immutable records and `PublishEvidence` and `DeliveryLink` names are taken. Audit rows then read `StoredPublishJob`, which is clear enough (D4) |
| One `IEntityTypeConfiguration<T>` per entity | Discovered by `ApplyConfigurationsFromAssembly` |
| `PublishingEnumConversions` | `HasConversion<string>()` plus a helper that builds the `CK_` text from `Enum.GetNames<T>()`, so the check constraint cannot drift from the enum |
| Mappers (`ApprovalRowMapper` and similar), internal | Row to `ApprovalSnapshot`, `PublishAttemptRecord`, `ImageReference`, `DeliveryLink`, `PublishEvidence`; no EF type leaves a store |

**Value conversions.** Enums to string. `AcknowledgedWarningCodes` to sorted CSV of names. `InvalidationFingerprint` to versioned JSON through a dedicated Infrastructure DTO (not by serializing the Domain record directly), with a round-trip property test. `TokenHash` as `binary(32)`. No owned types and no EF `ToJson` columns (consistent with `SocialDrafts.FactsSnapshot` as `nvarchar(max)`). Ciphertext properties are plain `byte[]`.

**Concurrency tokens.** `rowversion` through `VersionedEntity` for `MetaConnections`, `PublishApprovals`, `PublishJobs`, `PublishAttempts`. Not for `PreparedImages`, `PublishEvidence`, `DeliveryLinks` and `PublishAuditEntries`: their writes are single conditional statements (`WHERE ... IS NULL`, `ServeCount = ServeCount + 1`) or inserts.

**Immutability, four layers.**

| Layer | Mechanism |
|---|---|
| Code | Store ports expose no method that updates an immutable column. `PublishApprovals` has only `Invalidate` and `Approve`-time state change; evidence has only "record publication once" |
| EF | `SetAfterSaveBehavior(PropertySaveBehavior.Throw)` on every `[I]` column (precedent: `AuditEntryConfiguration`) |
| SQL trigger | See the table below |
| Permissions (optional, Owner-run) | Add `DENY UPDATE, DELETE ON dbo.PublishAuditEntries` and `DENY DELETE` on approvals, evidence, prepared images, jobs and attempts to `deploy/sql/02-create-runtime-principal.sql`, as is done for `AuditEntries`. Not part of the migration and never applied automatically (D5) |

| Trigger | Type | Rule |
|---|---|---|
| `TR_PublishApprovals_Immutable` | AFTER UPDATE | Reject any change to an `[I]` column; allow `State`, `InvalidatedTrigger`, `StateChangedAtUtc`, `UpdatedAtUtc`, `RowVersion`, and `ApprovedAtUtc` from NULL once. A change of `State` to `Approved` requires an existing `PublishJobs` row and `PublishEvidence` row for the approval (D3) |
| `TR_PublishApprovals_NoInsertApproved` | AFTER INSERT | Reject `State = 'Approved'` on insert (insert as `Pending`, then move to `Approved` after job and evidence exist, inside one transaction). This is what makes the lifecycle invariant (28.11) a database rule |
| `TR_PublishApprovals_NoDelete` | INSTEAD OF DELETE | `THROW` |
| `TR_PreparedImages_NoDelete` and `TR_PreparedImages_PurgeOnly` | INSTEAD OF DELETE; AFTER UPDATE | Allow only `PurgedAtUtc` from NULL to a value (and `UpdatedAtUtc`) |
| `TR_PublishEvidence_NoDelete` and `TR_PublishEvidence_ImmutableImage` | INSTEAD OF DELETE; AFTER UPDATE | Reject image and hash column changes; each remote column may change once from NULL |
| `TR_PublishAuditEntries_AppendOnly` | INSTEAD OF UPDATE, DELETE | `THROW`, same pattern as the ledger triggers |

Every trigger-bearing table gets `table.HasTrigger(name)` so EF does not use a bare `OUTPUT` clause. Create triggers with `EXEC(N'...')` as the ledger migration does. Whether an AFTER trigger needs `ROLLBACK TRANSACTION` before `THROW` is settled by the first integration test (a rejected statement leaves the row unchanged and the connection usable); the plan does not assume it.

**Migration plan.** One migration, `AddSocialPublishing` (timestamp after `20261212155008_AddSocialDrafts`), as the design and task 2.2 say. Reasons for one: all tables and triggers are interdependent, EF runs the migration in one transaction so a failure leaves nothing half-created, and `Down` is a single reversal. Operation order in `Up`: create `PreparedImages`, `MetaConnections`, `PublishApprovals`, `PublishJobs`, `PublishAttempts`, `PublishEvidence`, `DeliveryLinks`, `PublishAuditEntries`; then indexes and check constraints; then triggers (`migrationBuilder.Sql`). `Down` reverses: drop triggers, drop tables in reverse order. Review gate for the PR: the generated migration and the updated `PenguinPlankDbContextModelSnapshot.cs` contain only `CreateTable`, `CreateIndex` and `Sql` operations on the new tables; a test inspects `Migration.UpOperations` and fails on any other operation type or any existing table name. Generating the migration is a B2 task (`dotnet ef migrations add`); this review did not run it.

## 6. Constraints and concurrency protections, mapped to tests

All tests run against real SQL Server (`SqlServerDatabaseFixture`, real migration), never EF InMemory.

| Protection | Mechanism | Integration test |
|---|---|---|
| One live approval per draft and platform | `UX_PublishApprovals_Live` filtered unique | Two concurrent approvals for the same draft and platform: exactly one commits; `Invalidated` and `Withdrawn` rows do not block a new one |
| One job per snapshot and platform | Unique `PublishJobs.ApprovalId` (an approval is one platform) | A second job for an approval fails with 2627 or 2601 |
| Attempt numbering | Unique (`JobId`, `AttemptNumber`) and unique (`JobId`, `FencingToken`) | Duplicate insert rejected |
| Claim | `TryClaimAsync` is one `UPDATE PublishJobs SET FencingToken = FencingToken + 1, CurrentAttemptId = @new, ClaimedAtUtc, LeaseExpiresAtUtc WHERE Id = @id AND Status = @expectedStatus AND (LeaseExpiresAtUtc IS NULL OR LeaseExpiresAtUtc <= @now) AND (NextAttemptAtUtc IS NULL OR NextAttemptAtUtc <= @now)`, rows affected must be 1, then in the same transaction insert the `PublishAttempts` row and read back the token (the update lock is held until commit). The new status comes from `PublishStatusMachine`, not from the store | 16 concurrent callers on separate contexts: exactly one wins, token is 1, one attempt row exists |
| Lease take-over | Same shape with `WHERE FencingToken = @observedToken AND CurrentAttemptId = @observedAttempt AND LeaseExpiresAtUtc <= @now AND RowVersion = @observedRowVersion`. The `RowVersion` term matters: the original worker's call-start write also changes the job row, so a take-over decision made from a stale read (`ReRunSafe`) cannot win after the original worker committed a call start | Interleaving test: take-over reads, original commits call start, take-over write returns lost; then the converse |
| Fenced outcome and remote-id writes | Update `PublishJobs` first with `WHERE Id = @job AND FencingToken = @token AND CurrentAttemptId = @attempt AND @token > 0 AND @attempt <> '00000000-0000-0000-0000-000000000000'`; if rows affected is not 1 return `LeaseLost` and roll back; only then update `PublishAttempts WHERE Id = @attempt AND JobId = @job AND FencingToken = @token`. This is `FencingPolicy.Accept` expressed in SQL | Stale token rejected; matching uninitialised values (0 and empty id) never authorise a write; both token and attempt id must match |
| Call start (obligation 1) | Composite `RecordPublishCallStartedAsync(claim, now)`: attempt `PublishCallStartedAtUtc` and the job's `PublishStarted` status change in one transaction. Recommended extra condition `LeaseExpiresAtUtc > @now` so an expired-lease worker aborts before sending (confirm against Requirements 17.13 to 17.20 in G2-D) | Inject a failure after the first statement: neither change persists |
| Reconciled no-match (obligation 3) | Composite `RecordReconciledNoMatchAsync`: attempt outcome `ReconciledNoMatch` and the `ReconcileNoMatch` job transition in one transaction | Fault injected between the two writes: nothing persists |
| Approval, evidence and job (obligation, 28.11/28.12) | Composite `ApproveAsync(NewApproval)` (D3): in one transaction insert the approval as `Pending`, insert the job, insert the evidence row, then update the state to `Approved`; the trigger guards the last step, and the job is never deleted or reassigned afterwards | Failure after the approval insert leaves no approval rows at all; a direct `UPDATE ... SET State='Approved'` with no job is rejected by the trigger; a direct `INSERT` as `Approved` is rejected |
| Ambient transaction | Composite methods join `Database.CurrentTransaction` if present and otherwise open their own, because `EfTransactionRunner` throws on nesting | Test both paths |
| Append-only audit | `TR_PublishAuditEntries_AppendOnly`, `Throw` after-save behavior, optional `DENY` | Raw `UPDATE` and `DELETE` on a separate connection fail; the row is unchanged |
| Immutable approval and evidence columns | Triggers above | One test per immutable column group; allowed updates succeed |
| `PreparedImages` rules | Trigger above | `DELETE` fails; `PurgedAtUtc` set once succeeds; second set and any other column fail |
| Restrict-delete, no cascade | All FKs `NO ACTION` | `DELETE` of a referenced approval, job, image fails; query `sys.foreign_keys` and assert none has a cascade action |
| Purge re-check (28.7) | Purge store re-reads approvals, jobs, attempts, links for the image inside its transaction and sets `PurgedAtUtc` only after the byte delete | A reference created between the first check and the delete blocks the purge; a failed byte delete leaves `PurgedAtUtc` NULL |
| Token ciphertext only | Columns `varbinary`; audit interceptor records names only | A store round trip never writes plaintext (fake vault output marker); `AuditEntries` summaries contain no ciphertext |
| Idempotent reads and replay | `TryClaimAsync` after a restart resumes the same job without a second attempt | Restart-resume test without duplicates |

`TRUNCATE TABLE` is not blocked by DML triggers (true of the existing ledger triggers too). The migration login and the runtime login lack the permission needed (`ALTER`), so this is documented rather than coded.

## 7. Credential protection and recovery dependencies

| Item | Plan |
|---|---|
| Provider | `DataProtectionTokenVault` builds its own `DataProtectionProvider`, purpose `"PenguinPlank.SocialPublishing.MetaTokens.v1"`, `PersistKeysToFileSystem(KeyRingPath)`, `SetApplicationName(ApplicationName)`, `ProtectKeysWithCertificate(current X509Certificate2)`, `UnprotectKeysWithAnyCertificate(previous)`. Prefer the `X509Certificate2` overloads: they let tests pass generated certificates and avoid depending on the Windows store on `ubuntu-latest`. Exact overloads and any obsolete thumbprint overload are confirmed in B4 against the pinned 10.0.x package |
| Certificate loader | Small adapter that reads the Windows store by thumbprint, store location and name, requires a private key, refuses the TLS thumbprint (A2 options already reject it). Only this adapter needs Windows; it is tested on Windows only and skipped on Linux. The vault takes certificates through a port, so every vault test is cross-platform |
| Key ring | Outside the database and source control. **Decided (D8):** the location is configurable and lives in a dedicated directory outside the FileStore root, source control, deployment directories and media backups (suggested `C:\ProgramData\PenguinPlank\DataProtection\SocialPublishing`), validated at startup in B4 (`KeyRingLocationInvalid`). The reason is that `Backup-PenguinPlank.ps1` copies the media root to the routine backup and would carry the key ring there (Requirement 4.21 requires separation). The ACL (service identity and recovery administrators) is a host action in `docs/social-publishing.md`; the vault health check only reports what is readable |
| Fail closed | `UnprotectAsync` returns a typed `VaultResult` failure (`VaultStatus`), never plaintext, never an unhandled exception, for a missing key ring, certificate, private key or undecryptable ciphertext; the caller sets the connection to `NeedsAttention`. `SecretToken.ToString()` is `[redacted]` |
| Hazard to design out | Data Protection creates a new key ring silently when the directory is empty or missing. After a lost ring, `Protect` would then succeed under a key that is in no backup. **Decided (D7):** the vault requires explicit first-time initialisation (`InitialiseAsync`, an Owner action). `ProtectAsync` is refused with `NotInitialised` until then. An installation that already exists (a marker or earlier key files) is never re-initialised: `InitialiseAsync` returns `AlreadyInitialised`, and `ProtectAsync` returns `KeysMissing` or `KeysUnreadable`. An initialisation marker alone never permits silent replacement of a missing key ring |
| Health | `CheckHealthAsync` probes with a synthetic value or a supplied stored ciphertext and reports which part is missing (ring, certificate, private key) plus certificate expiry, without returning plaintext |
| Not used | DPAPI, DPAPI-NG, machine key for the ring. The existing Identity `AddDataProtection()` is untouched |
| No real credential | No real Meta token, app secret or code is stored, read or required by any B PR. All tokens in tests are fabricated strings; all certificates are generated in memory or in a temporary directory with `CertificateRequest`. `ISecretSource` reads host-protected configuration only and returns nothing in tests except fakes. Requirement 4.15: approving this architecture does not authorize storing a real credential |

| Can be built and tested now (fake credentials, generated certificates) | Blocked until the Owner's G2-G tasks |
|---|---|
| Vault round trip, restart persistence (new instance, same directory), key rotation, certificate rotation with and without the old certificate (Property 44), fail-closed cases (Property 32), the automated recovery cycle in task 2.9 (back up ring and certificate, wipe, restore both, decrypt; restore only one, fail closed), prepared-image store, secret source, certificate expiry policy inputs | Task 7.2: Owner rehearsal of recovery on a clean Windows environment with a test certificate, recorded in `docs/social-publishing.md` (gate for 7.3). Task 7.3: Owner confirms the production certificate (RSA 3072, three years, not the TLS certificate), thumbprint, store, private-key ACL, key ring location, off-host backup destination with the daily change check, PFX password custody, then separately authorizes storing the first real token. Dev-database application of the migration, if wanted, needs the Owner's backup and instruction (section 10) |

## 8. Combining and splitting the B increments

| Combination | Verdict | Reason |
|---|---|---|
| B1 with B2 | Keep separate | Ports must not wait on migration review, and G2-D/E can proceed after B1; a combined diff buries the migration |
| B2 with B3 | Keep separate | The migration, snapshot and triggers need a focused schema review; B3 is behavioral SQL and concurrency review |
| B3 with B4 | Keep separate | Different risks and reviewers (SQL concurrency versus cryptography), and B4 may add a package |
| B1 with B4's `ISecretSource` and `LocalPreparedImageStore` | Acceptable | Low risk, no schema. Still recommend B4 |
| B4 vault with B4 prepared-image store | Same PR, unless the vault PR adds a package reference, in which case split so the package change is reviewed alone |
| Schema tests (2.10, part 1) with B2; behavior tests (2.10, part 2) with B3 | Yes | Each test ships with the code it proves |

Expected coverage per PR (all PRs: `dotnet format --verify-no-changes`, warnings as errors, full unit and integration suites, existing tests unchanged):

| PR | Unit | SQL Server integration | Migration and schema | Concurrency | Fail-closed / recovery |
|---|---|---|---|---|---|
| B1 | Fake job store honors claim, lease, fencing, take-over rules; `SecretToken` redaction; port contracts take `CancellationToken`, expose no `IQueryable` | None | None | Fake-level (deterministic, `FakeTimeProvider`) | Fake vault failure result |
| B2 | Enum-name pinning for every stored enum; CK text equals enum names; Domain-to-row mapping round trip (approval row rehashes to the stored `ContentHash`; fingerprint JSON round trip) | Index, CK and FK behavior; trigger behavior for every rule; no-cascade assertion; `HasTrigger` save paths (EF save succeeds on trigger tables) | Migrate empty database to head; migrate to previous and forward; `Down`; operation-type guard on `UpOperations`; model snapshot has no pending changes | Duplicate unique inserts | None |
| B3 | Mapper tests | Every store method; claim and take-over; fenced writes; composite atomicity with injected failure; ambient transaction path; purge re-check; restart resume; lifecycle invariant | Reuse B2 database | 16-way claim race; take-over versus call-start race; double approval race | Rejected stale token; uninitialised values |
| B4 | Property 5 (round trip hides plaintext), 32 (fail closed), 44 (rotation); restart; key rotation; prepared-image store path safety | None (vault does not touch SQL); optional connection-row ciphertext round trip with the fake vault | None | None | Recovery cycle with ring-only and certificate-only restores; empty-ring `Protect` refusal; ring-inside-media-root validation |

## 9. Changes that touch existing behavior

| Change | Existing area | Inert while `PublishingEnabled` is false? |
|---|---|---|
| Eight new `DbSet`s and configurations in the shared `PenguinPlankDbContext` | Model build, model snapshot | Yes. Tables stay empty; no existing query touches them. Context startup cost rises slightly |
| Migration `AddSocialPublishing` | Database schema | Yes. Additive only; nothing runs it automatically (`Apply-Migrations.ps1` is an explicit step; the API never migrates on startup) |
| `AuditSaveChangesInterceptor` now sees new entity types | Existing interceptor, unchanged | Yes. It records property names only, so ciphertext cannot reach `AuditEntries`. Every `PublishAuditEntries` insert also yields an `AuditEntries` row (accepted duplication; excluding it would mean editing the interceptor). Background writers (G2-D) must set an `ActorContext` or the interceptor throws; `ExecuteUpdateAsync` bypasses the interceptor, so claim and fencing writes rely on explicit `PublishAuditEntries` |
| DI: scoped EF stores, singleton vault or fail-closed vault, `LocalPreparedImageStore`, `ISecretSource` | `Api/Composition/*` (new `AddSocialPublishingPersistence` extension, same style as `SocialPlannerServiceCollectionExtensions`) | Yes if the vault is registered lazily: no certificate or key ring access at startup. Do not call `ValidateOnStart` for the whole `SocialPublishing` section in B (an unconfigured host must still start) |
| Options binding of `SocialPublishing:DataProtection` | Not bound anywhere today | Yes (defaults valid and unused) |
| `appsettings.Production.template.json` | Add a documented `SocialPublishing` block with both flags false and empty Data Protection values | Yes. Empty thumbprint and path leave the vault failing closed, which is the intended default |
| Hosted services | None added in B | n/a (scheduler and purge arrive in G2-D) |
| New folder `publish-prepared` under `FileStore:RootPath` | Routine media backup copies it | Yes (empty). Prepared images enter the routine backup, which is acceptable; the key ring must not |
| `Microsoft.AspNetCore.DataProtection` package reference in Infrastructure | Dependency set | Only in B4 (D6); first-party, pinned to the 10.0.16 line after its transitive dependencies are checked |
| `deploy/sql/02-create-runtime-principal.sql` optional `DENY` lines | Runtime permissions | Yes, and only if the Owner runs it |
| Existing `AddDataProtection()` for Identity, legacy `Publishing*` tables, `ErrorCode` | Not changed | n/a |

## 10. Irreversible or destructive operations

| Operation | Present in the plan? | Detail |
|---|---|---|
| `DROP` anything existing | No | `Up` creates only |
| `ALTER`/`ADD COLUMN`/`NOT NULL` on an existing table | No | The only existing tables referenced are `SocialDrafts` (as an FK target); it is not altered |
| Rewrite, backfill or delete of existing data | No | |
| Encryption of existing data | No | Ciphertext is written only to the new, empty `MetaConnections` columns by a later, Owner-authorized flow |
| Grants, `DENY`, role changes | Not in the migration | The optional `02-create-runtime-principal.sql` lines are a separate Owner-run step; reversible with `REVOKE` |
| Triggers | Yes, on new tables only | Reversible by `DROP TRIGGER`; they intentionally block updates and deletes on those tables |
| `Down` migration | Destroys all rows in the eight new tables | Clean while the tables are empty (always true while publishing is disabled). Once real evidence, audit or token ciphertext exists, `Down` would delete append-only history. Recommendation: `Down` begins with a guard that throws if `PublishEvidence`, `PublishAuditEntries` or any ciphertext column holds rows, so rollback after real use is a restore from backup, not a `Down` |
| `TRUNCATE` risk | Documented only | Not blocked by DML triggers |

Conclusion: the plan contains no destructive or irreversible operation against existing data. The only operation that cannot be cleanly undone after real use is the `Down` of append-only evidence and audit tables, which the guard above prevents.

**Down plan.** Drop triggers, then `PublishAuditEntries`, `DeliveryLinks`, `PublishEvidence`, `PublishAttempts`, `PublishJobs`, `PublishApprovals`, `MetaConnections`, `PreparedImages` (reverse of `Up`), preceded by the data guard. Tested in B2 (migrate up, then to `20261212155008_AddSocialDrafts`, assert the tables and triggers are gone and existing tables are unchanged).

**Backup before applying to the dev database.** Applying is not part of any B PR. When the Owner chooses to apply, after B2 is merged: (1) take a full backup of the dev database with `deploy/backup/Backup-PenguinPlank.ps1` (database `WITH CHECKSUM` plus media copy) or a manual `BACKUP DATABASE ... WITH CHECKSUM`; (2) run `deploy/Apply-Migrations.ps1 -ScriptOnly` and review the script for any statement outside `CREATE TABLE`, `CREATE INDEX`, `EXEC(N'CREATE TRIGGER ...')`; (3) apply with `Apply-Migrations.ps1 -UseIntegratedSecurity -TrustServerCertificate -SqlServerInstance ... -Database ...` (the script already runs `sqlcmd -I`, which the filtered indexes need); (4) optionally re-run `02-create-runtime-principal.sql` if the `DENY` lines were adopted. The migration login is `db_ddladmin`, which can create the triggers; the first dev-database run confirms it. Rollback is a restore from the backup in step 1.

## 11. Risks and Owner decisions

Rows 1 to 9 were decided by the Owner on 2026-12-14 (section 1.1). The remaining rows stay open recommendations.

| # | Risk or decision | Status and outcome | Needed before |
|---|---|---|---|
| 1 | **Post URL**: derived from `RemotePostId` and platform, or stored | **Decided (D1):** nullable `PublishJobs.RemotePostUrl`, stored as returned, never assumed reconstructible, independent of image retention; none on evidence or attempts | B2 |
| 2 | **Design errata E1 to E10** (section 3.2) | **Decided (D2):** approved. `design.md` data model and traceability are aligned with the merged Domain types | B2 |
| 3 | **Approval lifecycle invariant** (28.11/28.12) | **Decided (D3):** database guard plus tests. One transaction: insert `Pending` approval, insert job (and evidence), move to `Approved`. No later deletion or reassignment of the required job. B1 port: `ApproveAsync` | B2, B1 port shape |
| 4 | **Enum storage and entity placement** | **Decided (D4):** string enums with named check constraints, Infrastructure `Stored*` entities, bounded lengths, explicit conversions and constraints. Renaming an enum member is a data migration | B2 |
| 5 | **Entity placement and naming**: Infrastructure `Stored*` classes versus Domain entities | **Decided (D4):** Infrastructure `Stored*`; Domain records stay pure | B2 |
| 6 | **Hardening beyond the design**: `DENY` lines in `02-create-runtime-principal.sql` | **Decided (D5):** an optional least-privilege permission script, reviewed separately, never applied automatically. No extra triggers on jobs and attempts | B2 |
| 7 | **Package**: `Microsoft.AspNetCore.DataProtection` is not referenced by Infrastructure | **Decided (D6):** one pinned first-party reference in B4 only, after checking transitive dependencies; no package in B1 to B3 | B4 |
| 8 | **Empty key ring silently creates new keys** | **Decided (D7):** explicit first-time initialisation; an existing installation with missing or unreadable keys fails closed; a marker alone never permits replacing a missing key ring. Tested with fake credentials: missing keys, wrong certificate, incomplete restore, rotation, host migration | B4 |
| 9 | **Key ring inside the media root would travel in the routine backup** | **Decided (D8):** configurable dedicated directory outside the FileStore root, source control, deployment directories and media backups; suggested `C:\ProgramData\PenguinPlank\DataProtection\SocialPublishing`; validated at startup | B4 |
| 10 | **`Down` after real use deletes append-only history** | Open recommendation: data guard in `Down`; rollback after real use is a restore | B2 |
| 11 | **Take-over race** (stale `ReRunSafe` decision versus a late call-start commit) | Open recommendation, modelled in B1: the takeover request carries the observed fencing token, attempt id and row version and the store re-derives the decision from the stored attempt; the call-start write requires an unexpired lease. B3 proves both against SQL Server with interleaving tests | B3 (confirm in G2-D) |
| 12 | **Trigger behavior in transactions** (AFTER-trigger `THROW` versus rollback) | Open: settle with the first integration test; do not assume | B2 |
| 13 | **Legacy `PublishingApprovals`/`PublishingDrafts`/`PublishingResults`** next to `PublishApprovals` | Open recommendation: leave untouched in G2; note in `docs/social-publishing.md`; a later cleanup is a separate decision | none |
| 14 | **Applying the migration to the dev database** | Open: Owner-run after merge, with the backup and script review in section 10; no PR applies it | Owner |
| 15 | **Task 7.2 and 7.3 gates** | Not touched by B. The automated recovery test (2.9) is necessary but does not replace the Owner's clean-environment rehearsal | before any real token |
| 16 | **B4 certificate loader is Windows-only** | Open recommendation: test it on Windows, skip on `ubuntu-latest`; all vault logic is tested through generated certificates | B4 |

## 12. B1 Application ports as implemented

B1 (task 2.1) adds the ports below under `src/PenguinPlank.Application/Marketing/Publishing`, in-memory fakes and contract tests under `tests/UnitTests/Marketing/Publishing`, and no infrastructure code. No port exposes `IQueryable`, EF Core, SQL, `HttpContext` or a Data Protection type, and every I/O method takes a `CancellationToken`. The contract tests are abstract base classes that take a store harness, so the B3 EF stores and the B4 vault run the same tests.

| Port | Operations (all atomic where stated) |
|---|---|
| `IPublishingApprovalStore` | `ApproveAsync` (insert Pending approval, job and evidence row, then move to Approved, in one operation: all or nothing), `WithdrawAsync` (approval and job cancel together), `InvalidateAsync` (approval and a Scheduled job's hold together), reads by id, by draft and the live approval of a draft and platform. No operation deletes or reassigns a job. |
| `IPublishJobStore` | `TryClaimAsync` (applies the claim event through the status machine, new fencing token, new attempt, lease), `TryClaimForReconciliationAsync` (new fencing token on a job in `PublishingOutcomeUnknown`, no new attempt), `TryTakeOverExpiredLeaseAsync` (expected token, attempt id and version; settles the abandoned attempt; stale read refused), `RecordPublishCallStartedAsync` (call start and `PublishStarted` together; refused on an expired lease), `RecordRemoteIdsAsync` (write-once container id, post id, post URL), `RecordOutcomeAsync` (attempt outcome, status event, lease release and optional remote ids together; the outcome and event must satisfy `OutcomeEventPairing`: `OutcomeWrite` refuses a pair no attempt could accept, and the store re-checks the pair against the stored attempt's publish-call-started flag and remote post id and returns `Invalid` without changing state, so an uncertain outcome is only ever written with `Uncertain`), `RecordReconciledNoMatchAsync` (attempt `ReconciledNoMatch` and `ReconcileNoMatch` together; `RepeatBudgetSpent` when spent), `ApplyOwnerEventAsync` (increments the fencing token so an older claim gets `LeaseLost`; Resume, Hold of a Scheduled job, Cancel, OwnerRetry and the two manual resolutions; version-checked and refused while a lease is held), and reads including the attempt history of exactly one job and destination. Every claimed write returns `LeaseLost` for a stale or uninitialised token or attempt id. |
| `IPreparedImageStore` | `SaveAsync` (computes and verifies the SHA-256), `GetAsync`, `OpenReadAsync` (stream handle, no path), `ComputeSha256Async`, `DeleteContentAsync` (bytes only). |
| `IPreparedImagePurgeStore` | `ListCandidatesAsync`, `LoadPurgeInputAsync`, `TryPurgeAsync` (re-reads the references, re-runs `PreparedImagePurgePolicy`, runs the byte delete, then sets `PurgedAtUtc` once, in one transaction that keeps the lock serialising new references until it ends, so a reference that starts during the delete waits and then finds the image purged; an exception from the delete callback rolls back and propagates, while a failed `Result` gives `DeleteFailed`), `MarkPurgedAsync(request, mode, ct)` (recovery when the bytes are already gone; `PolicyChecked` re-checks the policy, `BytesConfirmedMissing` marks the image purged regardless of later references and writes an audit entry; see section 14.5). |
| `IPublishEvidenceStore` | `GetAsync` only. **B3 removed `RecordPublicationAsync`** (a separate commit could leave evidence without the job or the job Published without evidence): the publication facts are written by `IPublishJobStore.CompletePublicationAsync` (section 14). The evidence row is created by `ApproveAsync`, which copies the image facts from the stored prepared image row and refuses a seed whose width, height, size or MIME type differs (`EvidenceMismatch`). The row has no prepared-image reference, and carries the MIME type and the approved content hash. |
| `IDeliveryLinkStore` | Create (token hash only), find by hash, `TryRecordServeAsync` (counts only a servable link), revoke, revoke by approval. |
| `IPublishAuditLog` | `AppendAsync` and reads. No update or delete. `PublishAuditEntry` passes the detail through `PublishingRedactor` when it is created. |
| `IMetaConnectionStore` | Current connection as a ciphertext-free view, save (previous one stops being current and loses its ciphertext), per-platform state, token-invalid record, Owner confirmations, ciphertext read, clear. Connect-state storage (single-use state hash) is not in B1. |
| `ITokenVault` | `CheckHealthAsync`, `InitialiseAsync` (explicit first-time setup; refused when an installation exists), `ProtectAsync`, `UnprotectAsync`. `VaultStatus`: `NotInitialised`, `Healthy`, `KeysMissing`, `KeysUnreadable`, `CertificateMissing`, `PrivateKeyMissing`, `CertificateMismatch`, `CiphertextUnreadable`, `AlreadyInitialised`, `KeyRingLocationInvalid`. `SecretToken.ToString()` is `[redacted]`, its debugger display is `[redacted]` and JSON serialization throws. |
| `ISecretSource` | `GetAppIdAsync`, `GetAppSecretAsync` (a missing value is a failure). |

Differences from the earlier design text: the design named `RecordOutcomeAsync`, `RecordRemoteIdAsync` and `ApplyStatusAsync`. B1 has no separate status write for a claimed worker, because a status change without the matching attempt write would leave a Pending attempt behind; every claimed status change is part of `RecordPublishCallStartedAsync`, `RecordOutcomeAsync` or `RecordReconciledNoMatchAsync`. The design's evidence "append" is `RecordPublicationAsync` because the evidence row is created by the approval transaction.

The abstract contract test classes (including the outcome and event pairing theory and `PublishOutcomePairingPropertyTests`) are reusable by the EF harness. The in-memory fault-injection tests (`InMemoryPublishingFaultTests`) and the raw trigger-guard tests (`Database_Raw*`) use hooks only the in-memory harness has, so B3 writes SQL Server versions of both (a failing step inside each composite transaction; raw statements the triggers must refuse). Connect-state storage (`ConnectStateHash` and its expiry) has no B1 port and is owned by task 5.2 [G2-E2].

Nothing in B1 creates a table, a migration, an EF configuration, a package reference, a DI registration or a call to Meta. The B1 tests use fabricated tokens only.

## 13. B2 as implemented (migration `AddSocialPublishing`)

The schema package for review is `docs/social-publishing-schema-review.md` (decisions, per-trigger documentation and evidence). The reviewable SQL is `docs/social-publishing-migration.sql` (Up) and `docs/social-publishing-migration-down.sql` (Down). Nothing in this section is applied to any installation by the pull request.

**Collation.** Every column the Domain compares ordinally uses `Latin1_General_100_BIN2` (case-sensitive, binary): `PublishAttempts.Destination`, every remote id, `PublishJobs.RemotePostUrl`, `PreparedImages.StorageKey`, the hash columns, `SchedulingZoneId`, `PageId`, `InstagramAccountId` and every enum-name column. The database default collation is case-insensitive and is never relied on, so `dest-A` and `DEST-A` are different destinations and a history query keyed on a destination never merges them. A case-variant enum name such as `pending` is rejected by its check constraint. The repository had no earlier collation convention; this is the first.

**Trigger error numbers.** `50001` append-only or never deleted (same number as the ledger triggers), `50010` immutable column changed, `50011` illegal state or outcome change, `50012` write-once column changed, `50013` approval lifecycle (D3), `50014` job lease without a valid attempt of the same job, `50020` the `Down` guard, `50030` (script 04 only) the runtime user does not exist.

**Claim order.** Trigger `TR_PublishJobs_LeaseAttempt` requires the attempt named by `CurrentAttemptId` to exist, for the same job, whenever the job row holds a lease. A claim in the B3 store must therefore insert its attempt row before it updates the job row (the review document, section 5, listed the opposite order). A reconciliation claim keeps the existing `CurrentAttemptId` and creates no attempt, and an Owner event raises the token with `CurrentAttemptId` and the lease NULL; both are accepted.

**Down.** The first statement of `Down` throws `50020` if any row exists in any of the eight tables, before anything is dropped. Otherwise it drops the 13 triggers (`DROP TRIGGER IF EXISTS`) and the eight tables in reverse dependency order, and nothing else. After real use the only rollback is a restore from the pre-migration backup. The guard starts with `SET XACT_ABORT ON`, so running the generated `docs/social-publishing-migration-down.sql` by hand rolls the transaction back when the guard fires and leaves no open transaction. The guard takes no lock: `Down` runs only with the API stopped, as the approved deployment procedure requires.

**Exact text comparison in the guards.** The immutable and write-once guards compare text columns as `CAST(column AS varbinary(max))`, because SQL Server's `<>` and `INTERSECT` ignore trailing spaces and, on columns without a binary collation (`Caption`, `ImageRemediationParameters`, `InvalidationFingerprint`, `DetailRedacted`), ignore case.

**Trigger errors and transactions.** A trigger error rolls back a client (ADO.NET or EF) transaction: afterwards `@@TRANCOUNT` is 0 on that connection. Inside T-SQL `TRY/CATCH` the transaction is only doomed, as observed on a scratch database: `XACT_STATE() = -1` and `@@TRANCOUNT = 1`, so the CATCH block has to roll it back.

**Hand-off items for B3 (task 2.3 stores).**
- *Claim ordering.* `CurrentAttemptId` has no foreign key, so EF Core sees no dependency edge between the attempt `INSERT` and the job `UPDATE` and does not order them inside one `SaveChanges`. A claim must insert the attempt in its own `SaveChanges` (same transaction) before it updates the job, or use explicit SQL. B3 needs an EF-level claim ordering test; `PublishingJobAttemptTriggerTests` proves the order only with raw SQL.
- *`MetaConnections` states.* `CK_MetaConnections_NotConnectedHasNoCiphertext` refuses a row whose two platform states are both `NotConnected` while a ciphertext column is set. The B3 `SetStateAsync` must clear the ciphertext columns in the same `UPDATE` that sets both states to `NotConnected`. The B1 `InMemoryMetaConnectionStore.SetStateAsync` changes the state without clearing tokens, so it accepts a write the database refuses; B3 aligns the fake and adds a contract test (not changed in B2).

**Principals and permissions.**

| Principal | Created by | Permissions that matter here |
|---|---|---|
| Migration principal | `deploy/sql/01-create-migration-principal.sql` | `db_ddladmin`, `db_datareader`, `db_datawriter`. Applying `AddSocialPublishing` needs `CREATE TABLE`, `ALTER` on the new tables and on `SocialDrafts` for the foreign key reference, `CREATE TRIGGER`, `CREATE INDEX` and `DROP TRIGGER` and `DROP TABLE` for `Down`. Used only while a migration is applied, never by the running API. Verification item V2 is done on isolated databases: the shipped script 01 principal applied `docs/social-publishing-migration.sql` (tables, triggers and the foreign key reference to `SocialDrafts`), so `db_ddladmin` is sufficient and script 01 needs no change (`PublishingPrincipalTests`; evidence in the schema review, section 13) |
| Runtime principal | `deploy/sql/02-create-runtime-principal.sql` | `db_datareader`, `db_datawriter`, `DENY CREATE TABLE`, `DENY ALTER ANY USER`, `DENY ALTER ANY ROLE`, `DENY BACKUP DATABASE`. It can read, insert, update and delete rows, but cannot create or alter tables or triggers. The triggers apply to it like to any login |
| Runtime principal, hardened (optional) | `deploy/sql/04-harden-social-publishing.sql` | Adds `DENY UPDATE, DELETE` on `PublishAuditEntries` and `DENY DELETE` on the other seven tables. Never applied automatically, not called by `Apply-Migrations.ps1`, not part of script 02, and not to be run against an existing installation without the Owner's approval |

Script 04 supersedes the earlier suggestion in section 5 to add the `DENY` lines to `02-create-runtime-principal.sql`: that script is re-run after every restore, so lines added there would be applied implicitly.

## 14. B3 as implemented (EF stores, task 2.3)

Nothing in B3 creates a migration, edits `AddSocialPublishing`, registers a service in the API composition root or applies anything to a real database. The tests create and drop their own databases.

### 14.1 Stores and shape

Infrastructure classes in `Infrastructure/Marketing/Publishing/`, all public sealed, all without any EF type in their signatures: `EfPublishingApprovalStore`, `EfPublishJobStore`, `EfPreparedImageRecordStore`, `EfPreparedImagePurgeStore`, `EfPublishEvidenceStore`, `EfDeliveryLinkStore`, `EfPublishAuditLog`, `EfMetaConnectionStore`. Each takes `IDbContextFactory<PenguinPlankDbContext>` and creates ONE context per operation (the job store also takes a `TimeProvider`, used only for `RecordRemoteIdsAsync`, whose port method carries no time). This differs from the scoped-context stores elsewhere in the repo because the B1 contract tests call one store instance from many threads, and a claim race needs one connection and one transaction per caller. Three statements bind the registration and the later work:

- **Audit interceptor.** `ExecuteUpdateAsync` bypasses `SaveChanges` interceptors, so the generic `AuditSaveChangesInterceptor`, if it is registered on the factory's options later, would not see any of the `ExecuteUpdateAsync` writes of these stores (claims, outcomes, completions, the purged mark) and would add a generic audit row only for the `SaveChanges` inserts (attempts, approvals, jobs, evidence, links, audit entries, connections). B3 therefore does not rely on that interceptor: the publishing audit trail is `PublishAuditEntries`, written explicitly by the stores. Whoever registers the factory must decide deliberately whether the interceptor is attached to it.
- **Registration owed by task 6.3 [G2-F1] (composition root).** B3 registers nothing. Task 6.3 adds `AddDbContextFactory<PenguinPlankDbContext>` next to the existing scoped `AddDbContext<PenguinPlankDbContext>` at `Api/Composition/ServiceCollectionExtensions.cs:295`. Both register the options of the same context type, so their lifetimes must be aligned (for example `AddDbContextFactory(..., ServiceLifetime.Scoped)` with the same configuration delegate, or a factory registered as singleton with its own options delegate that does not capture scoped services). A singleton store must never capture a scoped `DbContext`; these stores hold only the factory.
- **No `EnableRetryOnFailure` for these stores.** `RunAsync` runs inside `CreateExecutionStrategy().ExecuteAsync`, which is a pass-through today. With `EnableRetryOnFailure` it would re-run the whole unit, including the purge byte-delete callback (a delete would run again against a transaction that may already have committed), and could retry a commit whose outcome is ambiguous. The factory used by the publishing stores must use the default non-retrying strategy. If a retrying strategy is ever needed for other contexts, give the publishing stores their own options.

No `IQueryable` leaves a store. No delete is issued by any store (the triggers refuse it too). Every method takes a `CancellationToken`.

### 14.2 Port and contract changes

| Change | Detail |
|---|---|
| `IPublishJobStore.CompletePublicationAsync` | `Task<StoreWriteResult> CompletePublicationAsync(PublicationCompletion completion, CancellationToken cancellationToken)` |
| New `PublicationCompletion` and `PublicationCompletionPath` (Application) | Factories `ForWorkerSuccess(claim, completedAtUtc, remoteIds, remotePublicationId, publishedAtUtc, auditEntryId)`, `ForReconciliationMatch(...)` (same shape) and `ForOwnerConfirmed(jobId, expectedVersion, confirmedAtUtc, actorId, auditEntryId, postUrl, postId, remotePublishedAtUtc = null, ownerAuthorizationReference = null)`. `ToAuditEntry(approvalId)` builds the audit entry (event types `PublicationCompleted`, `PublicationReconciled`, `PublicationOwnerConfirmed`) |
| `IPublishEvidenceStore.RecordPublicationAsync` removed | Only `GetAsync` remains. The fake, the contract tests and this document were updated |
| `RecordOutcomeAsync` refuses `RemoteIdConfirmed` and `ReconcileMatched` | `StoreWriteStatus.Invalid` after the fence check. `OutcomeWrite` still constructs these pairs (the Domain pairing is unchanged) |
| `ApplyOwnerEventAsync` refuses `OwnerResolvedPublished` | `StoreWriteStatus.Invalid`. `OwnerStatusChange.remotePostUrl` and `RemotePostUrl` were removed |
| New `IPreparedImageRecordStore` | `Task<Result<PreparedImageRecord>> AddAsync(NewPreparedImageRecord image, CancellationToken cancellationToken)`; `NewPreparedImageRecord(imageId, storageKey, sha256, mimeType, sizeBytes, width, height, sourcePhotoId, createdAtUtc)` |
| `IPublishingStoreHarness.ImageRecords` | New property; the in-memory fake `InMemoryPreparedImageRecordStore` and `PreparedImageRecordStoreContractTests` were added |
| `InMemoryMetaConnectionStore.SetStateAsync` | Clears both ciphertexts when both platform states become `NotConnected`, like the database check |
| Property test sample count | `Iterations` is now `protected virtual` in the two abstract property test classes; the SQL subclasses use 40 |
| `IPreparedImagePurgeStore.MarkPurgedAsync` (follow-up) | Now `Task<PurgeResult> MarkPurgedAsync(PurgeRequest request, PurgeMarkMode mode, CancellationToken cancellationToken)`. New enum `PurgeMarkMode { PolicyChecked = 0, BytesConfirmedMissing = 1 }` (Application). `PurgeRequest` gained a trailing `Guid AuditEntryId = default` (required, not empty, for `BytesConfirmedMissing`; ignored otherwise), the constant `PurgeRequest.BytesMissingAuditEventType`, `BytesMissingAuditEventTypeFor(imageId)` and `ToBytesMissingAuditEntry(reasons)`. See section 14.5 |
| `IPublishingStoreHarness.ListAllAuditEntriesAsync` (follow-up) | Test-only: reads every audit entry, including entries that name no approval or job |
| `PublishEvidenceRecord.IsComplete` renamed `HasPublicationFacts` (follow-up) | Documentation and name only; see section 14.4 |

Because no path other than `CompletePublicationAsync` can make a job Published, a Published job always has the attempt outcome, evidence pair (when known), audit entry and lease release written with it, and evidence never exists without the job.

### 14.3 Transaction boundaries (isolation: READ COMMITTED, the SQL Server default; no snapshot isolation)

Every operation is one transaction on one context, started by `PublishingStoreSupport.RunAsync` inside the context's execution strategy. A refusal or a lost race rolls back; an exception rolls back and propagates. The first statement of a write is a read of the job row `WITH (UPDLOCK, ROWLOCK)`, so the decision is made on a frozen row; every update repeats the fence in its `WHERE` clause and checks the affected row count.

| Operation | Statements, in order | Lost race or refusal |
|---|---|---|
| `TryClaimAsync` | lock job row; read `MAX(AttemptNumber)`; SaveChanges #1 inserts the attempt; SaveChanges #2 is `UPDATE PublishJobs ... WHERE Id AND FencingToken = observed AND RowVersion = observed`, token + 1, `CurrentAttemptId`, lease. Commits only when one row was updated | The attempt insert is rolled back with the transaction: no orphan attempt. A unique violation on `(JobId, AttemptNumber)` or `(JobId, FencingToken)` is `ClaimOutcome.LeaseHeld`, never an exception. A violation of the attempt primary key is an `InvalidOperationException` (a reused attempt id is a caller defect) |
| `TryClaimForReconciliationAsync` | lock; `UPDATE PublishJobs` token + 1 and lease, where status is Unknown and the version is the observed one | `LeaseHeld` or `IllegalTransition`. No attempt is created |
| `TryTakeOverExpiredLeaseAsync` | lock; read attempt; re-decide from the stored attempt; `UPDATE PublishJobs` (token, attempt id, version and `LeaseExpiresAtUtc <= now` in the `WHERE`); `UPDATE PublishAttempts` to a definite outcome where no outcome is recorded | `StaleRead` with everything rolled back |
| `RecordPublishCallStartedAsync` | lock and fence; `UPDATE PublishAttempts` call start where none; `UPDATE PublishJobs` to Publishing where Preparing and the lease is unexpired | `LeaseLost` or `Conflict`, both updates rolled back |
| `RecordRemoteIdsAsync` | lock and fence; merge in C#; `UPDATE PublishAttempts`; `UPDATE PublishJobs` (whenever anything changes, so the row version moves and a takeover decided from an older read is refused) | `Conflict` for a different stored value |
| `RecordOutcomeAsync` | lock and fence; pair re-check against the STORED attempt; `UPDATE PublishAttempts` (outcome, remote ids) where no outcome; `UPDATE PublishJobs` (status through the machine, lease release, `TerminalAtUtc`/`FailedAtUtc`) | `Invalid`, `Conflict`, `IllegalTransition`, `LeaseLost`; nothing persists |
| `RecordReconciledNoMatchAsync` | lock and fence; read the job and destination history; `RepeatAttemptPolicy`; `UPDATE PublishAttempts` to `ReconciledNoMatch` where uncertain; `UPDATE PublishJobs` to Scheduled. Budget, event and record are decided and written in one transaction | `RepeatBudgetSpent` with nothing written |
| `CompletePublicationAsync` | lock (and fence, or version and free lease for the Owner path); checks; `UPDATE PublishAttempts`; `UPDATE PublishJobs` (Published, `TerminalAtUtc`, remote ids, lease release, and token + 1 for the Owner path); `UPDATE PublishEvidence` (write-once pair); `INSERT PublishAuditEntries` | `LeaseLost`, `Conflict` (a different stored value, a used audit id, a stale version, a held lease), `Invalid`, `IllegalTransition`; nothing persists. The worker paths are accepted even when the lease has expired, as long as the fence holds, because the data was already obtained |
| `ApplyOwnerEventAsync` | lock; `UPDATE PublishJobs` where the version is the one read and no lease is held; token + 1 | `Conflict`, `Invalid`, `IllegalTransition` |
| `ApproveAsync` | `UPDLOCK` read of the image row; checks; SaveChanges inserts the Pending approval, job and evidence; `UPDATE PublishApprovals` to Approved (trigger checks job and evidence) | `LiveApprovalExists` (index `UX_PublishApprovals_Live`), `DuplicateId`, `PreparedImageUnavailable`, `EvidenceMismatch`. A missing draft is an `InvalidOperationException` |
| `WithdrawAsync`, `InvalidateAsync` | `UPDLOCK` reads of the approval row and then the job row; `UPDATE PublishJobs`; `UPDATE PublishApprovals` | `NotFound`, `NotLive`, `JobNotCancellable` |
| `TryPurgeAsync`, `MarkPurgedAsync(PolicyChecked)` | `XLOCK` read of the image row; every reference re-read (approvals and their jobs, unrevoked links); `PreparedImagePurgePolicy`; the byte-delete callback while the lock is held (purge only); `UPDATE PreparedImages SET PurgedAtUtc` where null; commit | `Retained`, `DeleteFailed`, `NotFound`; a callback exception rolls back and propagates |
| `MarkPurgedAsync(BytesConfirmedMissing)` | `XLOCK` read of the image row; references re-read (only to record what is overridden); `UPDATE PreparedImages SET PurgedAtUtc` where null; `INSERT PublishAuditEntries` (system, no approval or job); commit | `NotFound`; `Retained` with `AlreadyPurged` and no audit entry; any failed step rolls back both writes |
| `IDeliveryLinkStore.CreateAsync` | `UPDLOCK` read of the image row; insert | validation failure for a purged image or a used token hash |
| `IMetaConnectionStore.SaveCurrentAsync` | `UPDLOCK, HOLDLOCK` key-range read of the current row; `UPDATE` retiring it and clearing its ciphertext; insert the new row | the previous connection stays current if the insert fails |

Error mapping. SQL errors 2601 and 2627 become typed results where the table above names them (claim races, live approval, duplicate id, audit id, image or link keys). Error 547 on `PublishApprovals.DraftId` is an `InvalidOperationException` (invariant). On the audit table it is mapped to `NotFound` only when it names a constraint `FK_PublishAuditEntries_*` (an unknown approval or job); any other 547, such as a `CK_PublishAuditEntries_*` check, propagates unchanged. Trigger errors 50001 to 50014 and 50020 are defects, never expected outcomes: the transaction is rolled back by the database and the original exception propagates.

### 14.4 Manual URL-only resolution (Owner decision 2, existing schema, no migration)

`OwnerResolvedPublished` is applied only by `CompletePublicationAsync` with `ForOwnerConfirmed`. It requires the job to be `PublishingOutcomeUnknown`, the version the Owner read and no held lease, and it raises the fencing token. Mapping to the columns:

| Owner provides | `PublishJobs.RemotePostUrl` | `PublishJobs.RemotePostId` | `PublishJobs.TerminalAtUtc` | `PublishEvidence.RemotePublicationId` and `PublishedAtUtc` | Audit entry (`PublicationOwnerConfirmed`, actor Owner) |
|---|---|---|---|---|---|
| https URL only | the full URL | NULL (allowed by `CK_PublishJobs_PublishedHasRemoteReference`) | the confirmation time | NULL and NULL (the pair needs both) | "URL only, no remote id", the confirmation time, the URL reduced to scheme and host |
| URL and remote id, publication time unknown | the full URL | the id | the confirmation time | NULL and NULL: the pair needs the actual remote time, which is never replaced by the confirmation time | "remote id provided", "remote publication time not known" |
| URL, remote id and the actual remote time (from a read) | the full URL | the id | the confirmation time | the id and that remote time | "remote publication time known" |
| remote id only | unchanged | the id | the confirmation time | as above | as above |
| time without a remote id | refused at construction (`ArgumentException`) | | | | |
| neither a URL nor an id, and none stored | refused by the store with `Invalid` | | | | |

No id and no publication time is ever fabricated. A post URL is not a secret and stays complete in the job column. The audit detail passes `PublishingRedactor`, which reduces any URL to scheme and host, so the audit text records the host and not the path. The attempt that was uncertain resolves once to `Succeeded` with the confirmation time as its outcome time.

**Reading the evidence pair.** `PublishEvidence.RemotePublicationId` and `PublishedAtUtc` are NOT a published flag. They are NULL for every job that is not yet published, and they stay NULL for a job that IS Published through a URL-only Owner resolution (or one where the Owner knew the id but not the remote time). A reader must decide whether a post is published from the job status (`PublishJobs.Status = Published`, `PublishJobRecord.Status`), never from NULL pair columns. The evidence record's own members say so: `PublishEvidenceRecord.HasPublicationFacts` (formerly `IsComplete`) only reports that the pair is recorded, and `ToDomainEvidence()` returns `null` when it is not, which says nothing about the job.

### 14.5 Prepared images

`EfPreparedImageRecordStore.AddAsync` writes the record AFTER the file store has written the bytes. An orphan file with no record (a crash between the two) is never read, because nothing names it; its sweep is proposed for task 4.9 [G2-D4] (`PreparedImagePurgeService`) and is not implemented. Reference creators (`ApproveAsync`, link issue) take `UPDLOCK` on the image row, so they wait for a purge and then see a purged image.

**Recovery semantics (purge whose commit failed).** `TryPurgeAsync` deletes the bytes inside the transaction, then commits. If the delete succeeded and the commit then fails, the record stays unpurged and the bytes are gone. The failed commit rolls back and releases the `XLOCK`, so until the recovery runs `ApproveAsync` and `IDeliveryLinkStore.CreateAsync` check only `PurgedAtUtc`, so a new approval, job or link can attach to an image that cannot be read. Reproduced by `MarkPurgedAsync_ByteDeleteSucceededCommitFailedThenAnApprovalWasCreated_...`. The old recovery (`MarkPurgedAsync` re-running the policy) then returned `Retained` for that image, and a Failed job kept it retained until the Owner acted. The rule, with no schema change:

- `MarkPurgedAsync(request, PurgeMarkMode.PolicyChecked, ct)` keeps the old behaviour: it re-evaluates the policy and marks the image only when it is still purgeable. Use it when the bytes may still exist.
- `MarkPurgedAsync(request, PurgeMarkMode.BytesConfirmedMissing, ct)` is the authoritative recovery. In one transaction it takes the `XLOCK`, returns `NotFound` or (already purged) `Retained` with `AlreadyPurged`, and otherwise sets `PurgedAtUtc` once regardless of references created after the failed commit, and appends one system audit entry (`PurgeRequest.ToBytesMissingAuditEntry`; event type `ImagePurgedBytesMissing:<image id, 32 hex digits>`, no approval or job, the detail lists the retention reasons it overrode, for example `ActiveJob`). The image id is in the event type because `PublishingRedactor` removes identifiers from the detail text. A request without an audit entry id is refused before any I/O. An already purged image writes no second entry. If the audit insert fails, the purge mark rolls back with it (`MarkPurgedBytesMissing` in the rollback sweep).
- Only the purge-recovery caller (task 4.9 [G2-D4], `PreparedImagePurgeService`) may use `BytesConfirmedMissing`, and only after the file store reported the content absent. The store cannot see the file store, so it cannot verify the claim; the mode name and this rule carry it. The service runs the recovery for unpurged records with missing bytes before it lists new candidates.
- After the mark, `ApproveAsync` returns `PreparedImageUnavailable` and `CreateAsync` for a link refuses (fail closed); the existing refusals for a purged image do the work, and the tests prove them against the recovered image.

Why this option. A record whose bytes are gone protects nothing, and keeping it unpurged is the only thing that lets a new reference attach; the failed-commit record is the one state where the policy's answer ("an active job protects the image") is no longer true. The alternatives were worse: checking bytes inside `ApproveAsync` and the link store needs the file store, which the B1 ports and the Infrastructure persistence layer do not know (a layering break with B4 and a file read inside a lock); a schema flag such as `BytesDeletedAtUtc` needs a migration, which B3 must not add. The recovery caller is the only component that knows the bytes are gone, so the mode lives on the purge port it already uses. The store also does not touch jobs created in the window: changing a job is a publishing decision (G2-D), not a purge-store one.

**What stops a job created in the window.** The job is Scheduled, its approval is Approved and the image record is purged (or unpurged with missing bytes, before the recovery runs). The publisher cannot read the image: `IPreparedImageStore.OpenReadAsync` and `ComputeSha256Async` fail for a purged record and for missing bytes. The G2 design requires this to hold the job and never publish: error table "Stored prepared-image bytes do not hash to the snapshot checksum: Job Held with `HoldReason = ImageChecksumMismatch`, no Meta call, Owner re-approves with a new preview" (`design.md`, Requirement 15.1: "hold the job with the hold reason ImageChecksumMismatch and make no Live_Call", checked before any content-creating call), and task 4.6 [G2-D3] lists "a check that the stored prepared-image bytes hash to the snapshot checksum (mismatch: Held with `ImageChecksumMismatch`, no call)". Note for G2-D: an unreadable prepared image (not found, purged, read failure, or checksum mismatch) MUST take that same path, never a publish and never a transient retry; tasks.md task 4.6 now says so. The B3 tests cover the store side only (the job is untouched and the image is unreadable); the hold itself is G2-D3's test.

**Purge-lock liveness.** The byte-delete callback runs while the `XLOCK` on the image row is held and the transaction is open. At READ COMMITTED every statement that reads that row waits behind it: `ApproveAsync` and `IDeliveryLinkStore.CreateAsync` (intended), `TryRecordServeAsync` and `FindByTokenHashAsync` (their subqueries read the image row), and `ListCandidatesAsync` when its scan reaches the row. There is no lock timeout in the stores, so a waiter fails after the SqlClient command timeout (30 seconds by default) with an unexpected `SqlException` (timeout, error -2), not a typed result. The blast radius is that one image row, which by construction has no live references, plus a second purge service instance. B4's callback (`LocalPreparedImageStore.DeleteContentAsync`, task 2.5) must therefore be bounded and cancellable: it receives and passes the `CancellationToken`, enforces its own deadline shorter than the command timeout, and does no network I/O. The requirement is recorded in the text of task 2.5 in tasks.md. The store does not impose the deadline itself, because a timeout cannot be told apart from a slow disk inside the store, and cancelling the callback is the callback's responsibility.

### 14.6 Credentials

`EfMetaConnectionStore` stores and returns only the opaque ciphertext bytes (`ProtectedToken`); the tests use fake bytes. The `UPDATE` that sets both platform states to `NotConnected` clears both ciphertext columns in the same statement (`CK_MetaConnections_NotConnectedHasNoCiphertext`); a test proves it is a single `UPDATE` command.

### 14.7 Tests

`tests/IntegrationTests/Marketing/Publishing/Stores/` runs every B1 abstract contract class (job store, completion, approvals, prepared images and purge, image records, delivery links, audit, connections, and the two property classes) against the real stores on an isolated, migrated database (`PublishingStoreDatabase`, created and dropped by the fixture; the harness creates the draft an approval names and the parents an audit entry names, because SQL Server enforces those foreign keys). It adds the SQL versions of the fault-injection tests (a command interceptor fails a statement inside each composite transaction and the test proves nothing persisted), claim and takeover concurrency with independent connections (the 16-claim, claim-versus-Owner-event and link-while-purge tests hold a row lock from a raw connection or the purge callback and proceed only after `sys.dm_exec_requests` shows the waiting requests blocked on a lock, via `SqlBlocking`), the purge-recovery gap and rule of section 14.5 (`SqlPublishingPurgeRaceTests`), the audit error mapping (`SqlPublishingAuditLogTests`: unknown approval and unknown job give `NotFound`, an out-of-range actor type violates `CK_PublishAuditEntries_ActorType` and propagates; the other two audit CHECK constraints are unreachable through the domain entry and are asserted to exist through the catalog), the claim statement order, restart over rebuilt stores, the purge and link serialisation, and the fingerprint JSON round trip. `UnitTests` gained `InternalsVisibleTo("IntegrationTests")` and `IntegrationTests` references `UnitTests` so the contract classes are shared, not copied.

### 14.8 Follow-up fixes (PR #71 review)

- **Released claims are over.** Every claimed write (`AuthoriseAsync`) now also requires that the job still holds a lease. An outcome, completion or takeover clears the lease but leaves the token and attempt id, so before this fix the worker that recorded an uncertain outcome could still reconcile (`RecordReconciledNoMatchAsync`, a reconciliation `CompletePublicationAsync`) with its old claim, and a losing contender with a released claim got `RepeatBudgetSpent`. Both now return `LeaseLost`. An expired but unreleased claim is still accepted until a newer claim or an Owner event raises the token (unchanged). A reconciliation claim that expires without an outcome leaves the job `PublishingOutcomeUnknown`, the attempt uncertain and the repeat budget untouched, and can be re-claimed for reconciliation only.
- **No-match against a stored post id.** `RecordReconciledNoMatchAsync` returns `Conflict` when the attempt or job already holds a remote post id (a returned post id means the post may exist). Remote identifiers stay write-once: a different post id, container id or post URL from the Owner, a reconciliation or a worker is a `Conflict` with no state change; an identical value is accepted.
- **Purge candidates page.** `IPreparedImagePurgeStore.ListCandidatesAsync(limit, afterImageId, ct)` orders by (`CreatedAtUtc`, `Id`) and returns the page after the cursor, so retained images that stay unpurged no longer hide purgeable images behind them. The caller passes the last id of the previous page; a short page ends the scan.
