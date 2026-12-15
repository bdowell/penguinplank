BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261215170323_AddSocialPublishing'
)
BEGIN
    CREATE TABLE [MetaConnections] (
        [Id] uniqueidentifier NOT NULL,
        [Route] nvarchar(24) COLLATE Latin1_General_100_BIN2 NOT NULL,
        [IsCurrent] bit NOT NULL DEFAULT CAST(0 AS bit),
        [FacebookState] nvarchar(16) COLLATE Latin1_General_100_BIN2 NOT NULL,
        [InstagramState] nvarchar(16) COLLATE Latin1_General_100_BIN2 NOT NULL,
        [GrantedScopes] nvarchar(2000) COLLATE Latin1_General_100_BIN2 NOT NULL,
        [TokenType] nvarchar(32) NULL,
        [IssuedAtUtc] datetimeoffset NOT NULL,
        [ExpiresAtUtc] datetimeoffset NULL,
        [DataAccessExpiresAtUtc] datetimeoffset NULL,
        [TokenInvalidatedAtUtc] datetimeoffset NULL,
        [TokenLastFour] nchar(4) NULL,
        [UserTokenCiphertext] varbinary(max) NULL,
        [PageTokenCiphertext] varbinary(max) NULL,
        [PageId] nvarchar(64) COLLATE Latin1_General_100_BIN2 NULL,
        [InstagramAccountId] nvarchar(64) COLLATE Latin1_General_100_BIN2 NULL,
        [InstagramAccountType] nvarchar(16) COLLATE Latin1_General_100_BIN2 NOT NULL DEFAULT N'Unknown',
        [VisibilityStatus] nvarchar(16) COLLATE Latin1_General_100_BIN2 NOT NULL DEFAULT N'Unknown',
        [InstagramAccountTypeConfirmedAtUtc] datetimeoffset NULL,
        [PagePublishingAuthorizationConfirmedAtUtc] datetimeoffset NULL,
        [PageTwoFactorConfirmedAtUtc] datetimeoffset NULL,
        [ConnectStateHash] binary(32) NULL,
        [ConnectStateExpiresAtUtc] datetimeoffset NULL,
        [CreatedAtUtc] datetimeoffset NOT NULL,
        [UpdatedAtUtc] datetimeoffset NOT NULL,
        [RowVersion] rowversion NOT NULL,
        CONSTRAINT [PK_MetaConnections] PRIMARY KEY ([Id]),
        CONSTRAINT [CK_MetaConnections_CiphertextNotEmpty] CHECK (([UserTokenCiphertext] IS NULL OR DATALENGTH([UserTokenCiphertext]) > 0) AND ([PageTokenCiphertext] IS NULL OR DATALENGTH([PageTokenCiphertext]) > 0)),
        CONSTRAINT [CK_MetaConnections_CiphertextOnlyWhenCurrent] CHECK ([IsCurrent] = 1 OR ([UserTokenCiphertext] IS NULL AND [PageTokenCiphertext] IS NULL)),
        CONSTRAINT [CK_MetaConnections_FacebookState] CHECK ([FacebookState] IN ('NotConnected', 'Active', 'NeedsRenewal', 'NeedsAttention')),
        CONSTRAINT [CK_MetaConnections_GrantedScopes] CHECK ([GrantedScopes] COLLATE Latin1_General_100_BIN2 NOT LIKE '%[^A-Za-z0-9_,]%'),
        CONSTRAINT [CK_MetaConnections_InstagramAccountType] CHECK ([InstagramAccountType] IN ('Unknown', 'Business', 'Creator')),
        CONSTRAINT [CK_MetaConnections_InstagramState] CHECK ([InstagramState] IN ('NotConnected', 'Active', 'NeedsRenewal', 'NeedsAttention')),
        CONSTRAINT [CK_MetaConnections_NotConnectedHasNoCiphertext] CHECK ([FacebookState] <> 'NotConnected' OR [InstagramState] <> 'NotConnected' OR ([UserTokenCiphertext] IS NULL AND [PageTokenCiphertext] IS NULL)),
        CONSTRAINT [CK_MetaConnections_Route] CHECK ([Route] IN ('FacebookLogin', 'InstagramLogin')),
        CONSTRAINT [CK_MetaConnections_TokenLastFour] CHECK ([TokenLastFour] IS NULL OR LEN([TokenLastFour]) = 4),
        CONSTRAINT [CK_MetaConnections_VisibilityStatus] CHECK ([VisibilityStatus] IN ('Unknown', 'RoleUsersOnly', 'Public'))
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261215170323_AddSocialPublishing'
)
BEGIN
    CREATE TABLE [PreparedImages] (
        [Id] uniqueidentifier NOT NULL,
        [StorageKey] nvarchar(200) COLLATE Latin1_General_100_BIN2 NOT NULL,
        [MimeType] nvarchar(100) COLLATE Latin1_General_100_BIN2 NOT NULL,
        [SizeBytes] bigint NOT NULL,
        [Width] int NOT NULL,
        [Height] int NOT NULL,
        [Sha256] char(64) COLLATE Latin1_General_100_BIN2 NOT NULL,
        [SourcePhotoId] uniqueidentifier NOT NULL,
        [PurgedAtUtc] datetimeoffset NULL,
        [CreatedAtUtc] datetimeoffset NOT NULL,
        [UpdatedAtUtc] datetimeoffset NOT NULL,
        CONSTRAINT [PK_PreparedImages] PRIMARY KEY ([Id]),
        CONSTRAINT [CK_PreparedImages_Height] CHECK ([Height] > 0),
        CONSTRAINT [CK_PreparedImages_MimeType] CHECK ([MimeType] = 'image/jpeg'),
        CONSTRAINT [CK_PreparedImages_Sha256] CHECK (LEN([Sha256]) = 64 AND [Sha256] COLLATE Latin1_General_100_BIN2 NOT LIKE '%[^0-9a-f]%'),
        CONSTRAINT [CK_PreparedImages_SizeBytes] CHECK ([SizeBytes] > 0),
        CONSTRAINT [CK_PreparedImages_Width] CHECK ([Width] > 0)
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261215170323_AddSocialPublishing'
)
BEGIN
    CREATE TABLE [PublishApprovals] (
        [Id] uniqueidentifier NOT NULL,
        [DraftId] uniqueidentifier NOT NULL,
        [Platform] nvarchar(16) COLLATE Latin1_General_100_BIN2 NOT NULL,
        [State] nvarchar(16) COLLATE Latin1_General_100_BIN2 NOT NULL,
        [Caption] nvarchar(max) NOT NULL,
        [PreparedImageId] uniqueidentifier NOT NULL,
        [PreparedImageSha256] char(64) COLLATE Latin1_General_100_BIN2 NOT NULL,
        [PlannedAtUtc] datetimeoffset NOT NULL,
        [PlannedLocalDateTime] datetime2(7) NOT NULL,
        [SchedulingZoneId] nvarchar(64) COLLATE Latin1_General_100_BIN2 NOT NULL,
        [FallbackOccurrence] nvarchar(8) COLLATE Latin1_General_100_BIN2 NULL,
        [PostIntent] nvarchar(16) COLLATE Latin1_General_100_BIN2 NULL,
        [ImageRemediationKind] nvarchar(16) COLLATE Latin1_General_100_BIN2 NULL,
        [ImageRemediationParameters] nvarchar(200) NOT NULL,
        [ImageConfirmedAtUtc] datetimeoffset NOT NULL,
        [SourceType] nvarchar(16) COLLATE Latin1_General_100_BIN2 NOT NULL,
        [SourceId] uniqueidentifier NOT NULL,
        [AcknowledgedWarningCodes] nvarchar(1000) COLLATE Latin1_General_100_BIN2 NOT NULL,
        [ContentHash] char(64) COLLATE Latin1_General_100_BIN2 NOT NULL,
        [InvalidationFingerprint] nvarchar(max) NOT NULL,
        [InvalidatedTrigger] nvarchar(32) COLLATE Latin1_General_100_BIN2 NULL,
        [CreatedBy] uniqueidentifier NOT NULL,
        [ApprovedAtUtc] datetimeoffset NULL,
        [StateChangedAtUtc] datetimeoffset NOT NULL,
        [CreatedAtUtc] datetimeoffset NOT NULL,
        [UpdatedAtUtc] datetimeoffset NOT NULL,
        [RowVersion] rowversion NOT NULL,
        CONSTRAINT [PK_PublishApprovals] PRIMARY KEY ([Id]),
        CONSTRAINT [CK_PublishApprovals_AcknowledgedWarningCodes] CHECK ([AcknowledgedWarningCodes] COLLATE Latin1_General_100_BIN2 NOT LIKE '%[^A-Za-z,]%'),
        CONSTRAINT [CK_PublishApprovals_ApprovedAtMatchesState] CHECK (([State] = 'Pending' AND [ApprovedAtUtc] IS NULL) OR ([State] = 'Approved' AND [ApprovedAtUtc] IS NOT NULL) OR [State] IN ('Invalidated', 'Withdrawn')),
        CONSTRAINT [CK_PublishApprovals_ContentHash] CHECK (LEN([ContentHash]) = 64 AND [ContentHash] COLLATE Latin1_General_100_BIN2 NOT LIKE '%[^0-9a-f]%'),
        CONSTRAINT [CK_PublishApprovals_FallbackOccurrence] CHECK ([FallbackOccurrence] IN ('First', 'Second')),
        CONSTRAINT [CK_PublishApprovals_ImageRemediationKind] CHECK ([ImageRemediationKind] IN ('Crop', 'Pad', 'Replace')),
        CONSTRAINT [CK_PublishApprovals_InvalidatedTrigger] CHECK ([InvalidatedTrigger] IN ('CaptionEdited', 'PhotosChanged', 'PlannedDateChanged', 'ChannelChanged', 'AvailabilityChanged', 'EventDetailsChanged', 'ProductDetailsChanged', 'StageChanged', 'SourceMissing')),
        CONSTRAINT [CK_PublishApprovals_InvalidatedTriggerMatchesState] CHECK (([State] = 'Invalidated' AND [InvalidatedTrigger] IS NOT NULL) OR ([State] <> 'Invalidated' AND [InvalidatedTrigger] IS NULL)),
        CONSTRAINT [CK_PublishApprovals_Platform] CHECK ([Platform] IN ('Facebook', 'Instagram')),
        CONSTRAINT [CK_PublishApprovals_PostIntent] CHECK ([PostIntent] IN ('Announcement', 'HappeningNow', 'Recap')),
        CONSTRAINT [CK_PublishApprovals_PreparedImageSha256] CHECK (LEN([PreparedImageSha256]) = 64 AND [PreparedImageSha256] COLLATE Latin1_General_100_BIN2 NOT LIKE '%[^0-9a-f]%'),
        CONSTRAINT [CK_PublishApprovals_SourceType] CHECK ([SourceType] IN ('Event', 'Product', 'Variant', 'Batch')),
        CONSTRAINT [CK_PublishApprovals_State] CHECK ([State] IN ('Pending', 'Approved', 'Invalidated', 'Withdrawn')),
        CONSTRAINT [FK_PublishApprovals_PreparedImages_PreparedImageId] FOREIGN KEY ([PreparedImageId]) REFERENCES [PreparedImages] ([Id]) ON DELETE NO ACTION,
        CONSTRAINT [FK_PublishApprovals_SocialDrafts_DraftId] FOREIGN KEY ([DraftId]) REFERENCES [SocialDrafts] ([Id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261215170323_AddSocialPublishing'
)
BEGIN
    CREATE TABLE [DeliveryLinks] (
        [Id] uniqueidentifier NOT NULL,
        [PreparedImageId] uniqueidentifier NOT NULL,
        [ApprovalId] uniqueidentifier NOT NULL,
        [TokenHash] binary(32) NOT NULL,
        [IssuedAtUtc] datetimeoffset NOT NULL,
        [ExpiresAtUtc] datetimeoffset NOT NULL,
        [RevokedAtUtc] datetimeoffset NULL,
        [ServeCount] int NOT NULL DEFAULT 0,
        [CreatedAtUtc] datetimeoffset NOT NULL,
        [UpdatedAtUtc] datetimeoffset NOT NULL,
        CONSTRAINT [PK_DeliveryLinks] PRIMARY KEY ([Id]),
        CONSTRAINT [CK_DeliveryLinks_ExpiresAfterIssued] CHECK ([ExpiresAtUtc] > [IssuedAtUtc]),
        CONSTRAINT [CK_DeliveryLinks_RevokedNotBeforeIssued] CHECK ([RevokedAtUtc] IS NULL OR [RevokedAtUtc] >= [IssuedAtUtc]),
        CONSTRAINT [CK_DeliveryLinks_ServeCount] CHECK ([ServeCount] >= 0),
        CONSTRAINT [FK_DeliveryLinks_PreparedImages_PreparedImageId] FOREIGN KEY ([PreparedImageId]) REFERENCES [PreparedImages] ([Id]) ON DELETE NO ACTION,
        CONSTRAINT [FK_DeliveryLinks_PublishApprovals_ApprovalId] FOREIGN KEY ([ApprovalId]) REFERENCES [PublishApprovals] ([Id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261215170323_AddSocialPublishing'
)
BEGIN
    CREATE TABLE [PublishEvidence] (
        [Id] uniqueidentifier NOT NULL,
        [ApprovalId] uniqueidentifier NOT NULL,
        [ImageSha256] char(64) COLLATE Latin1_General_100_BIN2 NOT NULL,
        [ImageWidth] int NOT NULL,
        [ImageHeight] int NOT NULL,
        [ImageSizeBytes] bigint NOT NULL,
        [ImageMimeType] nvarchar(100) COLLATE Latin1_General_100_BIN2 NOT NULL,
        [ApprovedContentHash] char(64) COLLATE Latin1_General_100_BIN2 NOT NULL,
        [RemotePublicationId] nvarchar(128) COLLATE Latin1_General_100_BIN2 NULL,
        [PublishedAtUtc] datetimeoffset NULL,
        [CreatedAtUtc] datetimeoffset NOT NULL,
        [UpdatedAtUtc] datetimeoffset NOT NULL,
        CONSTRAINT [PK_PublishEvidence] PRIMARY KEY ([Id]),
        CONSTRAINT [CK_PublishEvidence_ApprovedContentHash] CHECK (LEN([ApprovedContentHash]) = 64 AND [ApprovedContentHash] COLLATE Latin1_General_100_BIN2 NOT LIKE '%[^0-9a-f]%'),
        CONSTRAINT [CK_PublishEvidence_ImageHeight] CHECK ([ImageHeight] > 0),
        CONSTRAINT [CK_PublishEvidence_ImageMimeType] CHECK ([ImageMimeType] = 'image/jpeg'),
        CONSTRAINT [CK_PublishEvidence_ImageSha256] CHECK (LEN([ImageSha256]) = 64 AND [ImageSha256] COLLATE Latin1_General_100_BIN2 NOT LIKE '%[^0-9a-f]%'),
        CONSTRAINT [CK_PublishEvidence_ImageSizeBytes] CHECK ([ImageSizeBytes] > 0),
        CONSTRAINT [CK_PublishEvidence_ImageWidth] CHECK ([ImageWidth] > 0),
        CONSTRAINT [CK_PublishEvidence_PublicationPair] CHECK (([RemotePublicationId] IS NULL AND [PublishedAtUtc] IS NULL) OR ([RemotePublicationId] IS NOT NULL AND [PublishedAtUtc] IS NOT NULL)),
        CONSTRAINT [FK_PublishEvidence_PublishApprovals_ApprovalId] FOREIGN KEY ([ApprovalId]) REFERENCES [PublishApprovals] ([Id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261215170323_AddSocialPublishing'
)
BEGIN
    CREATE TABLE [PublishJobs] (
        [Id] uniqueidentifier NOT NULL,
        [ApprovalId] uniqueidentifier NOT NULL,
        [Status] nvarchar(32) COLLATE Latin1_General_100_BIN2 NOT NULL,
        [HoldReason] nvarchar(32) COLLATE Latin1_General_100_BIN2 NULL,
        [RemoteContainerId] nvarchar(128) COLLATE Latin1_General_100_BIN2 NULL,
        [RemotePostId] nvarchar(128) COLLATE Latin1_General_100_BIN2 NULL,
        [RemotePostUrl] nvarchar(2048) COLLATE Latin1_General_100_BIN2 NULL,
        [ContainerReadyAtUtc] datetimeoffset NULL,
        [FencingToken] bigint NOT NULL DEFAULT CAST(0 AS bigint),
        [CurrentAttemptId] uniqueidentifier NULL,
        [ClaimedAtUtc] datetimeoffset NULL,
        [LeaseExpiresAtUtc] datetimeoffset NULL,
        [NextAttemptAtUtc] datetimeoffset NULL,
        [FailedAtUtc] datetimeoffset NULL,
        [TerminalAtUtc] datetimeoffset NULL,
        [LastErrorRedacted] nvarchar(2000) NULL,
        [CreatedAtUtc] datetimeoffset NOT NULL,
        [UpdatedAtUtc] datetimeoffset NOT NULL,
        [RowVersion] rowversion NOT NULL,
        CONSTRAINT [PK_PublishJobs] PRIMARY KEY ([Id]),
        CONSTRAINT [CK_PublishJobs_AttemptRequiresToken] CHECK ([CurrentAttemptId] IS NULL OR ([FencingToken] > 0 AND [CurrentAttemptId] <> '00000000-0000-0000-0000-000000000000')),
        CONSTRAINT [CK_PublishJobs_FailedAtMatchesStatus] CHECK (([Status] = 'Failed' AND [FailedAtUtc] IS NOT NULL) OR ([Status] <> 'Failed' AND [FailedAtUtc] IS NULL)),
        CONSTRAINT [CK_PublishJobs_FencingToken] CHECK ([FencingToken] >= 0),
        CONSTRAINT [CK_PublishJobs_HoldReason] CHECK ([HoldReason] IN ('PublishingDisabled', 'ConnectionNeedsRenewal', 'QuotaExhausted', 'QuotaReadFailed', 'MissedPost', 'StaleContent', 'ImageChecksumMismatch', 'ApprovalInvalidated', 'OwnerDisconnected', 'RetriesExhausted')),
        CONSTRAINT [CK_PublishJobs_HoldReasonMatchesStatus] CHECK (([Status] = 'Held' AND [HoldReason] IS NOT NULL) OR ([Status] <> 'Held' AND [HoldReason] IS NULL)),
        CONSTRAINT [CK_PublishJobs_LeasePair] CHECK (([ClaimedAtUtc] IS NULL AND [LeaseExpiresAtUtc] IS NULL) OR ([ClaimedAtUtc] IS NOT NULL AND [LeaseExpiresAtUtc] IS NOT NULL)),
        CONSTRAINT [CK_PublishJobs_PublishedHasRemoteReference] CHECK ([Status] <> 'Published' OR [RemotePostId] IS NOT NULL OR [RemotePostUrl] IS NOT NULL),
        CONSTRAINT [CK_PublishJobs_Status] CHECK ([Status] IN ('Scheduled', 'Preparing', 'Publishing', 'Published', 'Failed', 'PublishingOutcomeUnknown', 'Held', 'Cancelled')),
        CONSTRAINT [CK_PublishJobs_TerminalAtMatchesStatus] CHECK (([Status] IN ('Published', 'Cancelled') AND [TerminalAtUtc] IS NOT NULL) OR ([Status] NOT IN ('Published', 'Cancelled') AND [TerminalAtUtc] IS NULL)),
        CONSTRAINT [FK_PublishJobs_PublishApprovals_ApprovalId] FOREIGN KEY ([ApprovalId]) REFERENCES [PublishApprovals] ([Id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261215170323_AddSocialPublishing'
)
BEGIN
    CREATE TABLE [PublishAttempts] (
        [Id] uniqueidentifier NOT NULL,
        [JobId] uniqueidentifier NOT NULL,
        [Destination] nvarchar(64) COLLATE Latin1_General_100_BIN2 NOT NULL,
        [AttemptNumber] int NOT NULL,
        [FencingToken] bigint NOT NULL,
        [StartedAtUtc] datetimeoffset NOT NULL,
        [PublishCallStartedAtUtc] datetimeoffset NULL,
        [OutcomeRecordedAtUtc] datetimeoffset NULL,
        [CompletedAtUtc] datetimeoffset NULL,
        [Outcome] nvarchar(32) COLLATE Latin1_General_100_BIN2 NOT NULL DEFAULT N'Pending',
        [RemoteContainerId] nvarchar(128) COLLATE Latin1_General_100_BIN2 NULL,
        [RemotePostId] nvarchar(128) COLLATE Latin1_General_100_BIN2 NULL,
        [DetailRedacted] nvarchar(2000) NULL,
        [CreatedAtUtc] datetimeoffset NOT NULL,
        [UpdatedAtUtc] datetimeoffset NOT NULL,
        [RowVersion] rowversion NOT NULL,
        CONSTRAINT [PK_PublishAttempts] PRIMARY KEY ([Id]),
        CONSTRAINT [CK_PublishAttempts_AttemptNumber] CHECK ([AttemptNumber] >= 1),
        CONSTRAINT [CK_PublishAttempts_CompletedMatchesRecorded] CHECK (([CompletedAtUtc] IS NULL AND [OutcomeRecordedAtUtc] IS NULL) OR ([CompletedAtUtc] IS NOT NULL AND [OutcomeRecordedAtUtc] IS NOT NULL)),
        CONSTRAINT [CK_PublishAttempts_DestinationNotBlank] CHECK (LEN(LTRIM(RTRIM([Destination]))) > 0),
        CONSTRAINT [CK_PublishAttempts_FencingToken] CHECK ([FencingToken] > 0),
        CONSTRAINT [CK_PublishAttempts_Outcome] CHECK ([Outcome] IN ('Pending', 'Succeeded', 'TransientFailure', 'RateLimited', 'PlatformRejected', 'TimeoutAfterSend', 'ConnectionLostAfterSend', 'OutcomeUnknown', 'InvalidToken', 'ReconciledNoMatch')),
        CONSTRAINT [CK_PublishAttempts_OutcomeRecordedMatchesOutcome] CHECK (([Outcome] = 'Pending' AND [OutcomeRecordedAtUtc] IS NULL) OR ([Outcome] <> 'Pending' AND [OutcomeRecordedAtUtc] IS NOT NULL)),
        CONSTRAINT [CK_PublishAttempts_UncertainAfterSendHasCallStart] CHECK ([Outcome] NOT IN ('TimeoutAfterSend', 'ConnectionLostAfterSend') OR [PublishCallStartedAtUtc] IS NOT NULL),
        CONSTRAINT [FK_PublishAttempts_PublishJobs_JobId] FOREIGN KEY ([JobId]) REFERENCES [PublishJobs] ([Id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261215170323_AddSocialPublishing'
)
BEGIN
    CREATE TABLE [PublishAuditEntries] (
        [Id] uniqueidentifier NOT NULL,
        [OccurredAtUtc] datetimeoffset NOT NULL,
        [ActorType] nvarchar(16) COLLATE Latin1_General_100_BIN2 NOT NULL,
        [ActorId] uniqueidentifier NULL,
        [EventType] nvarchar(64) NOT NULL,
        [ApprovalId] uniqueidentifier NULL,
        [JobId] uniqueidentifier NULL,
        [DetailRedacted] nvarchar(2000) NOT NULL,
        [OwnerAuthorizationRef] nvarchar(200) NULL,
        [CreatedAtUtc] datetimeoffset NOT NULL,
        [UpdatedAtUtc] datetimeoffset NOT NULL,
        CONSTRAINT [PK_PublishAuditEntries] PRIMARY KEY ([Id]),
        CONSTRAINT [CK_PublishAuditEntries_ActorType] CHECK ([ActorType] IN ('Owner', 'System')),
        CONSTRAINT [CK_PublishAuditEntries_EventTypeNotBlank] CHECK (LEN(LTRIM(RTRIM([EventType]))) > 0),
        CONSTRAINT [CK_PublishAuditEntries_OwnerHasActor] CHECK ([ActorType] <> 'Owner' OR [ActorId] IS NOT NULL),
        CONSTRAINT [FK_PublishAuditEntries_PublishApprovals_ApprovalId] FOREIGN KEY ([ApprovalId]) REFERENCES [PublishApprovals] ([Id]) ON DELETE NO ACTION,
        CONSTRAINT [FK_PublishAuditEntries_PublishJobs_JobId] FOREIGN KEY ([JobId]) REFERENCES [PublishJobs] ([Id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261215170323_AddSocialPublishing'
)
BEGIN
    CREATE INDEX [IX_DeliveryLinks_ApprovalId] ON [DeliveryLinks] ([ApprovalId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261215170323_AddSocialPublishing'
)
BEGIN
    CREATE INDEX [IX_DeliveryLinks_ExpiresAtUtc] ON [DeliveryLinks] ([ExpiresAtUtc]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261215170323_AddSocialPublishing'
)
BEGIN
    CREATE INDEX [IX_DeliveryLinks_PreparedImageId] ON [DeliveryLinks] ([PreparedImageId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261215170323_AddSocialPublishing'
)
BEGIN
    CREATE UNIQUE INDEX [UX_DeliveryLinks_TokenHash] ON [DeliveryLinks] ([TokenHash]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261215170323_AddSocialPublishing'
)
BEGIN
    EXEC(N'CREATE UNIQUE INDEX [UX_MetaConnections_Current] ON [MetaConnections] ([IsCurrent]) WHERE [IsCurrent] = 1');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261215170323_AddSocialPublishing'
)
BEGIN
    EXEC(N'CREATE INDEX [IX_PreparedImages_Unpurged] ON [PreparedImages] ([CreatedAtUtc]) WHERE [PurgedAtUtc] IS NULL');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261215170323_AddSocialPublishing'
)
BEGIN
    CREATE UNIQUE INDEX [UX_PreparedImages_StorageKey] ON [PreparedImages] ([StorageKey]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261215170323_AddSocialPublishing'
)
BEGIN
    CREATE INDEX [IX_PublishApprovals_DraftId_Platform] ON [PublishApprovals] ([DraftId], [Platform], [CreatedAtUtc]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261215170323_AddSocialPublishing'
)
BEGIN
    CREATE INDEX [IX_PublishApprovals_PreparedImageId] ON [PublishApprovals] ([PreparedImageId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261215170323_AddSocialPublishing'
)
BEGIN
    EXEC(N'CREATE UNIQUE INDEX [UX_PublishApprovals_Live] ON [PublishApprovals] ([DraftId], [Platform]) WHERE [State] IN (''Pending'', ''Approved'')');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261215170323_AddSocialPublishing'
)
BEGIN
    EXEC(N'CREATE INDEX [IX_PublishAttempts_Outstanding] ON [PublishAttempts] ([JobId]) WHERE [PublishCallStartedAtUtc] IS NOT NULL AND [OutcomeRecordedAtUtc] IS NULL');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261215170323_AddSocialPublishing'
)
BEGIN
    CREATE UNIQUE INDEX [UX_PublishAttempts_JobId_AttemptNumber] ON [PublishAttempts] ([JobId], [AttemptNumber]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261215170323_AddSocialPublishing'
)
BEGIN
    CREATE UNIQUE INDEX [UX_PublishAttempts_JobId_FencingToken] ON [PublishAttempts] ([JobId], [FencingToken]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261215170323_AddSocialPublishing'
)
BEGIN
    CREATE INDEX [IX_PublishAuditEntries_ApprovalId_OccurredAtUtc] ON [PublishAuditEntries] ([ApprovalId], [OccurredAtUtc]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261215170323_AddSocialPublishing'
)
BEGIN
    CREATE INDEX [IX_PublishAuditEntries_JobId_OccurredAtUtc] ON [PublishAuditEntries] ([JobId], [OccurredAtUtc]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261215170323_AddSocialPublishing'
)
BEGIN
    CREATE UNIQUE INDEX [UX_PublishEvidence_ApprovalId] ON [PublishEvidence] ([ApprovalId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261215170323_AddSocialPublishing'
)
BEGIN
    EXEC(N'CREATE INDEX [IX_PublishJobs_LeaseExpiresAtUtc] ON [PublishJobs] ([LeaseExpiresAtUtc]) WHERE [LeaseExpiresAtUtc] IS NOT NULL');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261215170323_AddSocialPublishing'
)
BEGIN
    CREATE INDEX [IX_PublishJobs_Status_NextAttemptAtUtc] ON [PublishJobs] ([Status], [NextAttemptAtUtc]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261215170323_AddSocialPublishing'
)
BEGIN
    CREATE UNIQUE INDEX [UX_PublishJobs_ApprovalId] ON [PublishJobs] ([ApprovalId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261215170323_AddSocialPublishing'
)
BEGIN
    EXEC(N'CREATE TRIGGER [dbo].[TR_PublishApprovals_NoInsertApproved] ON [dbo].[PublishApprovals] AFTER INSERT AS
    BEGIN
        SET NOCOUNT ON;
        IF EXISTS (SELECT 1 FROM inserted WHERE State <> N''Pending'' OR ApprovedAtUtc IS NOT NULL OR InvalidatedTrigger IS NOT NULL)
            THROW 50013, N''PublishApprovals: an approval must be inserted as Pending.'', 1;
    END');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261215170323_AddSocialPublishing'
)
BEGIN
    EXEC(N'CREATE TRIGGER [dbo].[TR_PublishApprovals_Guard] ON [dbo].[PublishApprovals] AFTER UPDATE AS
    BEGIN
        SET NOCOUNT ON;
        IF (SELECT COUNT(*) FROM inserted) <> (SELECT COUNT(*) FROM inserted AS i INNER JOIN deleted AS d ON d.Id = i.Id)
            THROW 50010, N''PublishApprovals: the key cannot change.'', 1;
        IF EXISTS (SELECT 1 FROM inserted AS i INNER JOIN deleted AS d ON d.Id = i.Id
                   WHERE NOT EXISTS (
                       SELECT i.DraftId, CAST(i.Platform AS varbinary(max)), CAST(i.Caption AS varbinary(max)), i.PreparedImageId,
                              CAST(i.PreparedImageSha256 AS varbinary(max)), i.PlannedAtUtc, i.PlannedLocalDateTime,
                              CAST(i.SchedulingZoneId AS varbinary(max)), CAST(i.FallbackOccurrence AS varbinary(max)),
                              CAST(i.PostIntent AS varbinary(max)), CAST(i.ImageRemediationKind AS varbinary(max)),
                              CAST(i.ImageRemediationParameters AS varbinary(max)), i.ImageConfirmedAtUtc,
                              CAST(i.SourceType AS varbinary(max)), i.SourceId, CAST(i.AcknowledgedWarningCodes AS varbinary(max)),
                              CAST(i.ContentHash AS varbinary(max)), CAST(i.InvalidationFingerprint AS varbinary(max)),
                              i.CreatedBy, i.CreatedAtUtc
                       INTERSECT
                       SELECT d.DraftId, CAST(d.Platform AS varbinary(max)), CAST(d.Caption AS varbinary(max)), d.PreparedImageId,
                              CAST(d.PreparedImageSha256 AS varbinary(max)), d.PlannedAtUtc, d.PlannedLocalDateTime,
                              CAST(d.SchedulingZoneId AS varbinary(max)), CAST(d.FallbackOccurrence AS varbinary(max)),
                              CAST(d.PostIntent AS varbinary(max)), CAST(d.ImageRemediationKind AS varbinary(max)),
                              CAST(d.ImageRemediationParameters AS varbinary(max)), d.ImageConfirmedAtUtc,
                              CAST(d.SourceType AS varbinary(max)), d.SourceId, CAST(d.AcknowledgedWarningCodes AS varbinary(max)),
                              CAST(d.ContentHash AS varbinary(max)), CAST(d.InvalidationFingerprint AS varbinary(max)),
                              d.CreatedBy, d.CreatedAtUtc))
            THROW 50010, N''PublishApprovals: immutable columns cannot change.'', 1;
        IF EXISTS (SELECT 1 FROM inserted AS i INNER JOIN deleted AS d ON d.Id = i.Id
                   WHERE i.State <> d.State
                     AND NOT ((d.State = N''Pending'' AND i.State IN (N''Approved'', N''Invalidated'', N''Withdrawn''))
                           OR (d.State = N''Approved'' AND i.State IN (N''Invalidated'', N''Withdrawn''))))
            THROW 50011, N''PublishApprovals: this state change is not allowed.'', 1;
        IF EXISTS (SELECT 1 FROM inserted AS i INNER JOIN deleted AS d ON d.Id = i.Id
                   WHERE (d.ApprovedAtUtc IS NOT NULL AND (i.ApprovedAtUtc IS NULL OR i.ApprovedAtUtc <> d.ApprovedAtUtc))
                      OR (d.InvalidatedTrigger IS NOT NULL AND (i.InvalidatedTrigger IS NULL
                          OR CAST(i.InvalidatedTrigger AS varbinary(max)) <> CAST(d.InvalidatedTrigger AS varbinary(max))))
                      OR (d.ApprovedAtUtc IS NULL AND i.ApprovedAtUtc IS NOT NULL AND NOT (d.State = N''Pending'' AND i.State = N''Approved'')))
            THROW 50012, N''PublishApprovals: a write-once column changed.'', 1;
        IF EXISTS (SELECT 1 FROM inserted AS i INNER JOIN deleted AS d ON d.Id = i.Id
                   WHERE i.State = N''Approved'' AND d.State <> N''Approved''
                     AND (NOT EXISTS (SELECT 1 FROM dbo.PublishJobs AS j WHERE j.ApprovalId = i.Id)
                       OR NOT EXISTS (SELECT 1 FROM dbo.PublishEvidence AS e WHERE e.ApprovalId = i.Id)))
            THROW 50013, N''PublishApprovals: an approval needs its job and evidence before it is Approved.'', 1;
    END');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261215170323_AddSocialPublishing'
)
BEGIN
    EXEC(N'CREATE TRIGGER [dbo].[TR_PublishApprovals_NoDelete] ON [dbo].[PublishApprovals] INSTEAD OF DELETE AS
    BEGIN
        SET NOCOUNT ON;
        THROW 50001, N''PublishApprovals rows cannot be deleted.'', 1;
    END');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261215170323_AddSocialPublishing'
)
BEGIN
    EXEC(N'CREATE TRIGGER [dbo].[TR_PublishJobs_Guard] ON [dbo].[PublishJobs] AFTER UPDATE AS
    BEGIN
        SET NOCOUNT ON;
        IF (SELECT COUNT(*) FROM inserted) <> (SELECT COUNT(*) FROM inserted AS i INNER JOIN deleted AS d ON d.Id = i.Id)
            THROW 50010, N''PublishJobs: the key cannot change.'', 1;
        IF EXISTS (SELECT 1 FROM inserted AS i INNER JOIN deleted AS d ON d.Id = i.Id
                   WHERE i.ApprovalId <> d.ApprovalId OR i.CreatedAtUtc <> d.CreatedAtUtc)
            THROW 50010, N''PublishJobs: ApprovalId and CreatedAtUtc cannot change.'', 1;
    END');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261215170323_AddSocialPublishing'
)
BEGIN
    EXEC(N'CREATE TRIGGER [dbo].[TR_PublishJobs_NoDelete] ON [dbo].[PublishJobs] INSTEAD OF DELETE AS
    BEGIN
        SET NOCOUNT ON;
        THROW 50001, N''PublishJobs rows cannot be deleted.'', 1;
    END');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261215170323_AddSocialPublishing'
)
BEGIN
    EXEC(N'CREATE TRIGGER [dbo].[TR_PublishJobs_LeaseAttempt] ON [dbo].[PublishJobs] AFTER INSERT, UPDATE AS
    BEGIN
        SET NOCOUNT ON;
        IF EXISTS (SELECT 1 FROM inserted AS i
                   WHERE i.LeaseExpiresAtUtc IS NOT NULL
                     AND (i.CurrentAttemptId IS NULL
                       OR NOT EXISTS (SELECT 1 FROM dbo.PublishAttempts AS a WHERE a.Id = i.CurrentAttemptId AND a.JobId = i.Id)))
            THROW 50014, N''PublishJobs: a held lease must reference an attempt of the same job.'', 1;
    END');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261215170323_AddSocialPublishing'
)
BEGIN
    EXEC(N'CREATE TRIGGER [dbo].[TR_PublishAttempts_Guard] ON [dbo].[PublishAttempts] AFTER UPDATE AS
    BEGIN
        SET NOCOUNT ON;
        IF (SELECT COUNT(*) FROM inserted) <> (SELECT COUNT(*) FROM inserted AS i INNER JOIN deleted AS d ON d.Id = i.Id)
            THROW 50010, N''PublishAttempts: the key cannot change.'', 1;
        IF EXISTS (SELECT 1 FROM inserted AS i INNER JOIN deleted AS d ON d.Id = i.Id
                   WHERE i.JobId <> d.JobId OR CAST(i.Destination AS varbinary(max)) <> CAST(d.Destination AS varbinary(max))
                      OR i.AttemptNumber <> d.AttemptNumber
                      OR i.FencingToken <> d.FencingToken OR i.StartedAtUtc <> d.StartedAtUtc OR i.CreatedAtUtc <> d.CreatedAtUtc)
            THROW 50010, N''PublishAttempts: immutable columns cannot change.'', 1;
        IF EXISTS (SELECT 1 FROM inserted AS i INNER JOIN deleted AS d ON d.Id = i.Id
                   WHERE (d.PublishCallStartedAtUtc IS NOT NULL AND (i.PublishCallStartedAtUtc IS NULL OR i.PublishCallStartedAtUtc <> d.PublishCallStartedAtUtc))
                      OR (d.RemoteContainerId IS NOT NULL AND (i.RemoteContainerId IS NULL
                          OR CAST(i.RemoteContainerId AS varbinary(max)) <> CAST(d.RemoteContainerId AS varbinary(max))))
                      OR (d.RemotePostId IS NOT NULL AND (i.RemotePostId IS NULL
                          OR CAST(i.RemotePostId AS varbinary(max)) <> CAST(d.RemotePostId AS varbinary(max)))))
            THROW 50012, N''PublishAttempts: a write-once column changed.'', 1;
        IF EXISTS (SELECT 1 FROM inserted AS i INNER JOIN deleted AS d ON d.Id = i.Id
                   WHERE i.Outcome <> d.Outcome
                     AND NOT (d.Outcome = N''Pending''
                           OR (d.Outcome IN (N''TimeoutAfterSend'', N''ConnectionLostAfterSend'', N''OutcomeUnknown'')
                               AND i.Outcome IN (N''Succeeded'', N''ReconciledNoMatch''))))
            THROW 50011, N''PublishAttempts: this outcome change is not allowed.'', 1;
        IF EXISTS (SELECT 1 FROM inserted AS i INNER JOIN deleted AS d ON d.Id = i.Id
                   WHERE d.Outcome <> N''Pending'' AND i.Outcome = d.Outcome
                     AND NOT EXISTS (
                         SELECT i.OutcomeRecordedAtUtc, i.CompletedAtUtc, CAST(i.DetailRedacted AS varbinary(max)), i.PublishCallStartedAtUtc,
                                CAST(i.RemoteContainerId AS varbinary(max)), CAST(i.RemotePostId AS varbinary(max))
                         INTERSECT
                         SELECT d.OutcomeRecordedAtUtc, d.CompletedAtUtc, CAST(d.DetailRedacted AS varbinary(max)), d.PublishCallStartedAtUtc,
                                CAST(d.RemoteContainerId AS varbinary(max)), CAST(d.RemotePostId AS varbinary(max))))
            THROW 50011, N''PublishAttempts: a recorded outcome cannot be rewritten.'', 1;
    END');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261215170323_AddSocialPublishing'
)
BEGIN
    EXEC(N'CREATE TRIGGER [dbo].[TR_PublishAttempts_NoDelete] ON [dbo].[PublishAttempts] INSTEAD OF DELETE AS
    BEGIN
        SET NOCOUNT ON;
        THROW 50001, N''PublishAttempts rows cannot be deleted.'', 1;
    END');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261215170323_AddSocialPublishing'
)
BEGIN
    EXEC(N'CREATE TRIGGER [dbo].[TR_PreparedImages_Guard] ON [dbo].[PreparedImages] AFTER UPDATE AS
    BEGIN
        SET NOCOUNT ON;
        IF (SELECT COUNT(*) FROM inserted) <> (SELECT COUNT(*) FROM inserted AS i INNER JOIN deleted AS d ON d.Id = i.Id)
            THROW 50010, N''PreparedImages: the key cannot change.'', 1;
        IF EXISTS (SELECT 1 FROM inserted AS i INNER JOIN deleted AS d ON d.Id = i.Id
                   WHERE CAST(i.StorageKey AS varbinary(max)) <> CAST(d.StorageKey AS varbinary(max))
                      OR CAST(i.MimeType AS varbinary(max)) <> CAST(d.MimeType AS varbinary(max))
                      OR i.SizeBytes <> d.SizeBytes OR i.Width <> d.Width OR i.Height <> d.Height
                      OR CAST(i.Sha256 AS varbinary(max)) <> CAST(d.Sha256 AS varbinary(max))
                      OR i.SourcePhotoId <> d.SourcePhotoId OR i.CreatedAtUtc <> d.CreatedAtUtc)
            THROW 50010, N''PreparedImages: immutable columns cannot change.'', 1;
        IF EXISTS (SELECT 1 FROM inserted AS i INNER JOIN deleted AS d ON d.Id = i.Id
                   WHERE d.PurgedAtUtc IS NOT NULL AND (i.PurgedAtUtc IS NULL OR i.PurgedAtUtc <> d.PurgedAtUtc))
            THROW 50012, N''PreparedImages: PurgedAtUtc is write-once.'', 1;
    END');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261215170323_AddSocialPublishing'
)
BEGIN
    EXEC(N'CREATE TRIGGER [dbo].[TR_PreparedImages_NoDelete] ON [dbo].[PreparedImages] INSTEAD OF DELETE AS
    BEGIN
        SET NOCOUNT ON;
        THROW 50001, N''PreparedImages rows cannot be deleted.'', 1;
    END');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261215170323_AddSocialPublishing'
)
BEGIN
    EXEC(N'CREATE TRIGGER [dbo].[TR_PublishEvidence_Guard] ON [dbo].[PublishEvidence] AFTER UPDATE AS
    BEGIN
        SET NOCOUNT ON;
        IF (SELECT COUNT(*) FROM inserted) <> (SELECT COUNT(*) FROM inserted AS i INNER JOIN deleted AS d ON d.Id = i.Id)
            THROW 50010, N''PublishEvidence: the key cannot change.'', 1;
        IF EXISTS (SELECT 1 FROM inserted AS i INNER JOIN deleted AS d ON d.Id = i.Id
                   WHERE i.ApprovalId <> d.ApprovalId OR CAST(i.ImageSha256 AS varbinary(max)) <> CAST(d.ImageSha256 AS varbinary(max))
                      OR i.ImageWidth <> d.ImageWidth OR i.ImageHeight <> d.ImageHeight OR i.ImageSizeBytes <> d.ImageSizeBytes
                      OR CAST(i.ImageMimeType AS varbinary(max)) <> CAST(d.ImageMimeType AS varbinary(max))
                      OR CAST(i.ApprovedContentHash AS varbinary(max)) <> CAST(d.ApprovedContentHash AS varbinary(max))
                      OR i.CreatedAtUtc <> d.CreatedAtUtc)
            THROW 50010, N''PublishEvidence: immutable columns cannot change.'', 1;
        IF EXISTS (SELECT 1 FROM inserted AS i INNER JOIN deleted AS d ON d.Id = i.Id
                   WHERE (d.RemotePublicationId IS NOT NULL AND (i.RemotePublicationId IS NULL
                          OR CAST(i.RemotePublicationId AS varbinary(max)) <> CAST(d.RemotePublicationId AS varbinary(max))))
                      OR (d.PublishedAtUtc IS NOT NULL AND (i.PublishedAtUtc IS NULL OR i.PublishedAtUtc <> d.PublishedAtUtc)))
            THROW 50012, N''PublishEvidence: the publication fields are write-once.'', 1;
    END');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261215170323_AddSocialPublishing'
)
BEGIN
    EXEC(N'CREATE TRIGGER [dbo].[TR_PublishEvidence_NoDelete] ON [dbo].[PublishEvidence] INSTEAD OF DELETE AS
    BEGIN
        SET NOCOUNT ON;
        THROW 50001, N''PublishEvidence rows cannot be deleted.'', 1;
    END');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261215170323_AddSocialPublishing'
)
BEGIN
    EXEC(N'CREATE TRIGGER [dbo].[TR_PublishAuditEntries_AppendOnly] ON [dbo].[PublishAuditEntries] INSTEAD OF UPDATE, DELETE AS
    BEGIN
        SET NOCOUNT ON;
        THROW 50001, N''PublishAuditEntries is append-only: rows cannot be updated or deleted.'', 1;
    END');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261215170323_AddSocialPublishing'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261215170323_AddSocialPublishing', N'10.0.16');
END;

COMMIT;
GO

