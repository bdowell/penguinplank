using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PenguinPlank.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddSocialPublishing : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "MetaConnections",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Route = table.Column<string>(type: "nvarchar(24)", maxLength: 24, nullable: false, collation: "Latin1_General_100_BIN2"),
                    IsCurrent = table.Column<bool>(type: "bit", nullable: false, defaultValue: false),
                    FacebookState = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false, collation: "Latin1_General_100_BIN2"),
                    InstagramState = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false, collation: "Latin1_General_100_BIN2"),
                    GrantedScopes = table.Column<string>(type: "nvarchar(2000)", nullable: false, collation: "Latin1_General_100_BIN2"),
                    TokenType = table.Column<string>(type: "nvarchar(32)", nullable: true),
                    IssuedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    ExpiresAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    DataAccessExpiresAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    TokenInvalidatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    TokenLastFour = table.Column<string>(type: "nchar(4)", nullable: true),
                    UserTokenCiphertext = table.Column<byte[]>(type: "varbinary(max)", nullable: true),
                    PageTokenCiphertext = table.Column<byte[]>(type: "varbinary(max)", nullable: true),
                    PageId = table.Column<string>(type: "nvarchar(64)", nullable: true, collation: "Latin1_General_100_BIN2"),
                    InstagramAccountId = table.Column<string>(type: "nvarchar(64)", nullable: true, collation: "Latin1_General_100_BIN2"),
                    InstagramAccountType = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false, defaultValue: "Unknown", collation: "Latin1_General_100_BIN2"),
                    VisibilityStatus = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false, defaultValue: "Unknown", collation: "Latin1_General_100_BIN2"),
                    InstagramAccountTypeConfirmedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    PagePublishingAuthorizationConfirmedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    PageTwoFactorConfirmedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    ConnectStateHash = table.Column<byte[]>(type: "binary(32)", nullable: true),
                    ConnectStateExpiresAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MetaConnections", x => x.Id);
                    table.CheckConstraint("CK_MetaConnections_CiphertextNotEmpty", "([UserTokenCiphertext] IS NULL OR DATALENGTH([UserTokenCiphertext]) > 0) AND ([PageTokenCiphertext] IS NULL OR DATALENGTH([PageTokenCiphertext]) > 0)");
                    table.CheckConstraint("CK_MetaConnections_CiphertextOnlyWhenCurrent", "[IsCurrent] = 1 OR ([UserTokenCiphertext] IS NULL AND [PageTokenCiphertext] IS NULL)");
                    table.CheckConstraint("CK_MetaConnections_FacebookState", "[FacebookState] IN ('NotConnected', 'Active', 'NeedsRenewal', 'NeedsAttention')");
                    table.CheckConstraint("CK_MetaConnections_GrantedScopes", "[GrantedScopes] COLLATE Latin1_General_100_BIN2 NOT LIKE '%[^A-Za-z0-9_,]%'");
                    table.CheckConstraint("CK_MetaConnections_InstagramAccountType", "[InstagramAccountType] IN ('Unknown', 'Business', 'Creator')");
                    table.CheckConstraint("CK_MetaConnections_InstagramState", "[InstagramState] IN ('NotConnected', 'Active', 'NeedsRenewal', 'NeedsAttention')");
                    table.CheckConstraint("CK_MetaConnections_NotConnectedHasNoCiphertext", "[FacebookState] <> 'NotConnected' OR [InstagramState] <> 'NotConnected' OR ([UserTokenCiphertext] IS NULL AND [PageTokenCiphertext] IS NULL)");
                    table.CheckConstraint("CK_MetaConnections_Route", "[Route] IN ('FacebookLogin', 'InstagramLogin')");
                    table.CheckConstraint("CK_MetaConnections_TokenLastFour", "[TokenLastFour] IS NULL OR LEN([TokenLastFour]) = 4");
                    table.CheckConstraint("CK_MetaConnections_VisibilityStatus", "[VisibilityStatus] IN ('Unknown', 'RoleUsersOnly', 'Public')");
                });

            migrationBuilder.CreateTable(
                name: "PreparedImages",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    StorageKey = table.Column<string>(type: "nvarchar(200)", nullable: false, collation: "Latin1_General_100_BIN2"),
                    MimeType = table.Column<string>(type: "nvarchar(100)", nullable: false, collation: "Latin1_General_100_BIN2"),
                    SizeBytes = table.Column<long>(type: "bigint", nullable: false),
                    Width = table.Column<int>(type: "int", nullable: false),
                    Height = table.Column<int>(type: "int", nullable: false),
                    Sha256 = table.Column<string>(type: "char(64)", nullable: false, collation: "Latin1_General_100_BIN2"),
                    SourcePhotoId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PurgedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PreparedImages", x => x.Id);
                    table.CheckConstraint("CK_PreparedImages_Height", "[Height] > 0");
                    table.CheckConstraint("CK_PreparedImages_MimeType", "[MimeType] = 'image/jpeg'");
                    table.CheckConstraint("CK_PreparedImages_Sha256", "LEN([Sha256]) = 64 AND [Sha256] COLLATE Latin1_General_100_BIN2 NOT LIKE '%[^0-9a-f]%'");
                    table.CheckConstraint("CK_PreparedImages_SizeBytes", "[SizeBytes] > 0");
                    table.CheckConstraint("CK_PreparedImages_Width", "[Width] > 0");
                });

            migrationBuilder.CreateTable(
                name: "PublishApprovals",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DraftId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Platform = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false, collation: "Latin1_General_100_BIN2"),
                    State = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false, collation: "Latin1_General_100_BIN2"),
                    Caption = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    PreparedImageId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PreparedImageSha256 = table.Column<string>(type: "char(64)", nullable: false, collation: "Latin1_General_100_BIN2"),
                    PlannedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    PlannedLocalDateTime = table.Column<DateTime>(type: "datetime2(7)", nullable: false),
                    SchedulingZoneId = table.Column<string>(type: "nvarchar(64)", nullable: false, collation: "Latin1_General_100_BIN2"),
                    FallbackOccurrence = table.Column<string>(type: "nvarchar(8)", maxLength: 8, nullable: true, collation: "Latin1_General_100_BIN2"),
                    PostIntent = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: true, collation: "Latin1_General_100_BIN2"),
                    ImageRemediationKind = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: true, collation: "Latin1_General_100_BIN2"),
                    ImageRemediationParameters = table.Column<string>(type: "nvarchar(200)", nullable: false),
                    ImageConfirmedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    SourceType = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false, collation: "Latin1_General_100_BIN2"),
                    SourceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AcknowledgedWarningCodes = table.Column<string>(type: "nvarchar(1000)", nullable: false, collation: "Latin1_General_100_BIN2"),
                    ContentHash = table.Column<string>(type: "char(64)", nullable: false, collation: "Latin1_General_100_BIN2"),
                    InvalidationFingerprint = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    InvalidatedTrigger = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: true, collation: "Latin1_General_100_BIN2"),
                    CreatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ApprovedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    StateChangedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PublishApprovals", x => x.Id);
                    table.CheckConstraint("CK_PublishApprovals_AcknowledgedWarningCodes", "[AcknowledgedWarningCodes] COLLATE Latin1_General_100_BIN2 NOT LIKE '%[^A-Za-z,]%'");
                    table.CheckConstraint("CK_PublishApprovals_ApprovedAtMatchesState", "([State] = 'Pending' AND [ApprovedAtUtc] IS NULL) OR ([State] = 'Approved' AND [ApprovedAtUtc] IS NOT NULL) OR [State] IN ('Invalidated', 'Withdrawn')");
                    table.CheckConstraint("CK_PublishApprovals_ContentHash", "LEN([ContentHash]) = 64 AND [ContentHash] COLLATE Latin1_General_100_BIN2 NOT LIKE '%[^0-9a-f]%'");
                    table.CheckConstraint("CK_PublishApprovals_FallbackOccurrence", "[FallbackOccurrence] IN ('First', 'Second')");
                    table.CheckConstraint("CK_PublishApprovals_ImageRemediationKind", "[ImageRemediationKind] IN ('Crop', 'Pad', 'Replace')");
                    table.CheckConstraint("CK_PublishApprovals_InvalidatedTrigger", "[InvalidatedTrigger] IN ('CaptionEdited', 'PhotosChanged', 'PlannedDateChanged', 'ChannelChanged', 'AvailabilityChanged', 'EventDetailsChanged', 'ProductDetailsChanged', 'StageChanged', 'SourceMissing')");
                    table.CheckConstraint("CK_PublishApprovals_InvalidatedTriggerMatchesState", "([State] = 'Invalidated' AND [InvalidatedTrigger] IS NOT NULL) OR ([State] <> 'Invalidated' AND [InvalidatedTrigger] IS NULL)");
                    table.CheckConstraint("CK_PublishApprovals_Platform", "[Platform] IN ('Facebook', 'Instagram')");
                    table.CheckConstraint("CK_PublishApprovals_PostIntent", "[PostIntent] IN ('Announcement', 'HappeningNow', 'Recap')");
                    table.CheckConstraint("CK_PublishApprovals_PreparedImageSha256", "LEN([PreparedImageSha256]) = 64 AND [PreparedImageSha256] COLLATE Latin1_General_100_BIN2 NOT LIKE '%[^0-9a-f]%'");
                    table.CheckConstraint("CK_PublishApprovals_SourceType", "[SourceType] IN ('Event', 'Product', 'Variant', 'Batch')");
                    table.CheckConstraint("CK_PublishApprovals_State", "[State] IN ('Pending', 'Approved', 'Invalidated', 'Withdrawn')");
                    table.ForeignKey(
                        name: "FK_PublishApprovals_PreparedImages_PreparedImageId",
                        column: x => x.PreparedImageId,
                        principalTable: "PreparedImages",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PublishApprovals_SocialDrafts_DraftId",
                        column: x => x.DraftId,
                        principalTable: "SocialDrafts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "DeliveryLinks",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PreparedImageId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ApprovalId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TokenHash = table.Column<byte[]>(type: "binary(32)", nullable: false),
                    IssuedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    ExpiresAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    RevokedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    ServeCount = table.Column<int>(type: "int", nullable: false, defaultValue: 0),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DeliveryLinks", x => x.Id);
                    table.CheckConstraint("CK_DeliveryLinks_ExpiresAfterIssued", "[ExpiresAtUtc] > [IssuedAtUtc]");
                    table.CheckConstraint("CK_DeliveryLinks_RevokedNotBeforeIssued", "[RevokedAtUtc] IS NULL OR [RevokedAtUtc] >= [IssuedAtUtc]");
                    table.CheckConstraint("CK_DeliveryLinks_ServeCount", "[ServeCount] >= 0");
                    table.ForeignKey(
                        name: "FK_DeliveryLinks_PreparedImages_PreparedImageId",
                        column: x => x.PreparedImageId,
                        principalTable: "PreparedImages",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_DeliveryLinks_PublishApprovals_ApprovalId",
                        column: x => x.ApprovalId,
                        principalTable: "PublishApprovals",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "PublishEvidence",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ApprovalId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ImageSha256 = table.Column<string>(type: "char(64)", nullable: false, collation: "Latin1_General_100_BIN2"),
                    ImageWidth = table.Column<int>(type: "int", nullable: false),
                    ImageHeight = table.Column<int>(type: "int", nullable: false),
                    ImageSizeBytes = table.Column<long>(type: "bigint", nullable: false),
                    ImageMimeType = table.Column<string>(type: "nvarchar(100)", nullable: false, collation: "Latin1_General_100_BIN2"),
                    ApprovedContentHash = table.Column<string>(type: "char(64)", nullable: false, collation: "Latin1_General_100_BIN2"),
                    RemotePublicationId = table.Column<string>(type: "nvarchar(128)", nullable: true, collation: "Latin1_General_100_BIN2"),
                    PublishedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PublishEvidence", x => x.Id);
                    table.CheckConstraint("CK_PublishEvidence_ApprovedContentHash", "LEN([ApprovedContentHash]) = 64 AND [ApprovedContentHash] COLLATE Latin1_General_100_BIN2 NOT LIKE '%[^0-9a-f]%'");
                    table.CheckConstraint("CK_PublishEvidence_ImageHeight", "[ImageHeight] > 0");
                    table.CheckConstraint("CK_PublishEvidence_ImageMimeType", "[ImageMimeType] = 'image/jpeg'");
                    table.CheckConstraint("CK_PublishEvidence_ImageSha256", "LEN([ImageSha256]) = 64 AND [ImageSha256] COLLATE Latin1_General_100_BIN2 NOT LIKE '%[^0-9a-f]%'");
                    table.CheckConstraint("CK_PublishEvidence_ImageSizeBytes", "[ImageSizeBytes] > 0");
                    table.CheckConstraint("CK_PublishEvidence_ImageWidth", "[ImageWidth] > 0");
                    table.CheckConstraint("CK_PublishEvidence_PublicationPair", "([RemotePublicationId] IS NULL AND [PublishedAtUtc] IS NULL) OR ([RemotePublicationId] IS NOT NULL AND [PublishedAtUtc] IS NOT NULL)");
                    table.ForeignKey(
                        name: "FK_PublishEvidence_PublishApprovals_ApprovalId",
                        column: x => x.ApprovalId,
                        principalTable: "PublishApprovals",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "PublishJobs",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ApprovalId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Status = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false, collation: "Latin1_General_100_BIN2"),
                    HoldReason = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: true, collation: "Latin1_General_100_BIN2"),
                    RemoteContainerId = table.Column<string>(type: "nvarchar(128)", nullable: true, collation: "Latin1_General_100_BIN2"),
                    RemotePostId = table.Column<string>(type: "nvarchar(128)", nullable: true, collation: "Latin1_General_100_BIN2"),
                    RemotePostUrl = table.Column<string>(type: "nvarchar(2048)", nullable: true, collation: "Latin1_General_100_BIN2"),
                    ContainerReadyAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    FencingToken = table.Column<long>(type: "bigint", nullable: false, defaultValue: 0L),
                    CurrentAttemptId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ClaimedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    LeaseExpiresAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    NextAttemptAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    FailedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    TerminalAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    LastErrorRedacted = table.Column<string>(type: "nvarchar(2000)", nullable: true),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PublishJobs", x => x.Id);
                    table.CheckConstraint("CK_PublishJobs_AttemptRequiresToken", "[CurrentAttemptId] IS NULL OR ([FencingToken] > 0 AND [CurrentAttemptId] <> '00000000-0000-0000-0000-000000000000')");
                    table.CheckConstraint("CK_PublishJobs_FailedAtMatchesStatus", "([Status] = 'Failed' AND [FailedAtUtc] IS NOT NULL) OR ([Status] <> 'Failed' AND [FailedAtUtc] IS NULL)");
                    table.CheckConstraint("CK_PublishJobs_FencingToken", "[FencingToken] >= 0");
                    table.CheckConstraint("CK_PublishJobs_HoldReason", "[HoldReason] IN ('PublishingDisabled', 'ConnectionNeedsRenewal', 'QuotaExhausted', 'QuotaReadFailed', 'MissedPost', 'StaleContent', 'ImageChecksumMismatch', 'ApprovalInvalidated', 'OwnerDisconnected', 'RetriesExhausted')");
                    table.CheckConstraint("CK_PublishJobs_HoldReasonMatchesStatus", "([Status] = 'Held' AND [HoldReason] IS NOT NULL) OR ([Status] <> 'Held' AND [HoldReason] IS NULL)");
                    table.CheckConstraint("CK_PublishJobs_LeasePair", "([ClaimedAtUtc] IS NULL AND [LeaseExpiresAtUtc] IS NULL) OR ([ClaimedAtUtc] IS NOT NULL AND [LeaseExpiresAtUtc] IS NOT NULL)");
                    table.CheckConstraint("CK_PublishJobs_PublishedHasRemoteReference", "[Status] <> 'Published' OR [RemotePostId] IS NOT NULL OR [RemotePostUrl] IS NOT NULL");
                    table.CheckConstraint("CK_PublishJobs_Status", "[Status] IN ('Scheduled', 'Preparing', 'Publishing', 'Published', 'Failed', 'PublishingOutcomeUnknown', 'Held', 'Cancelled')");
                    table.CheckConstraint("CK_PublishJobs_TerminalAtMatchesStatus", "([Status] IN ('Published', 'Cancelled') AND [TerminalAtUtc] IS NOT NULL) OR ([Status] NOT IN ('Published', 'Cancelled') AND [TerminalAtUtc] IS NULL)");
                    table.ForeignKey(
                        name: "FK_PublishJobs_PublishApprovals_ApprovalId",
                        column: x => x.ApprovalId,
                        principalTable: "PublishApprovals",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "PublishAttempts",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    JobId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Destination = table.Column<string>(type: "nvarchar(64)", nullable: false, collation: "Latin1_General_100_BIN2"),
                    AttemptNumber = table.Column<int>(type: "int", nullable: false),
                    FencingToken = table.Column<long>(type: "bigint", nullable: false),
                    StartedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    PublishCallStartedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    OutcomeRecordedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    CompletedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    Outcome = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false, defaultValue: "Pending", collation: "Latin1_General_100_BIN2"),
                    RemoteContainerId = table.Column<string>(type: "nvarchar(128)", nullable: true, collation: "Latin1_General_100_BIN2"),
                    RemotePostId = table.Column<string>(type: "nvarchar(128)", nullable: true, collation: "Latin1_General_100_BIN2"),
                    DetailRedacted = table.Column<string>(type: "nvarchar(2000)", nullable: true),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PublishAttempts", x => x.Id);
                    table.CheckConstraint("CK_PublishAttempts_AttemptNumber", "[AttemptNumber] >= 1");
                    table.CheckConstraint("CK_PublishAttempts_CompletedMatchesRecorded", "([CompletedAtUtc] IS NULL AND [OutcomeRecordedAtUtc] IS NULL) OR ([CompletedAtUtc] IS NOT NULL AND [OutcomeRecordedAtUtc] IS NOT NULL)");
                    table.CheckConstraint("CK_PublishAttempts_DestinationNotBlank", "LEN(LTRIM(RTRIM([Destination]))) > 0");
                    table.CheckConstraint("CK_PublishAttempts_FencingToken", "[FencingToken] > 0");
                    table.CheckConstraint("CK_PublishAttempts_Outcome", "[Outcome] IN ('Pending', 'Succeeded', 'TransientFailure', 'RateLimited', 'PlatformRejected', 'TimeoutAfterSend', 'ConnectionLostAfterSend', 'OutcomeUnknown', 'InvalidToken', 'ReconciledNoMatch')");
                    table.CheckConstraint("CK_PublishAttempts_OutcomeRecordedMatchesOutcome", "([Outcome] = 'Pending' AND [OutcomeRecordedAtUtc] IS NULL) OR ([Outcome] <> 'Pending' AND [OutcomeRecordedAtUtc] IS NOT NULL)");
                    table.CheckConstraint("CK_PublishAttempts_UncertainAfterSendHasCallStart", "[Outcome] NOT IN ('TimeoutAfterSend', 'ConnectionLostAfterSend') OR [PublishCallStartedAtUtc] IS NOT NULL");
                    table.ForeignKey(
                        name: "FK_PublishAttempts_PublishJobs_JobId",
                        column: x => x.JobId,
                        principalTable: "PublishJobs",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "PublishAuditEntries",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OccurredAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    ActorType = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false, collation: "Latin1_General_100_BIN2"),
                    ActorId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    EventType = table.Column<string>(type: "nvarchar(64)", nullable: false),
                    ApprovalId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    JobId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    DetailRedacted = table.Column<string>(type: "nvarchar(2000)", nullable: false),
                    OwnerAuthorizationRef = table.Column<string>(type: "nvarchar(200)", nullable: true),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PublishAuditEntries", x => x.Id);
                    table.CheckConstraint("CK_PublishAuditEntries_ActorType", "[ActorType] IN ('Owner', 'System')");
                    table.CheckConstraint("CK_PublishAuditEntries_EventTypeNotBlank", "LEN(LTRIM(RTRIM([EventType]))) > 0");
                    table.CheckConstraint("CK_PublishAuditEntries_OwnerHasActor", "[ActorType] <> 'Owner' OR [ActorId] IS NOT NULL");
                    table.ForeignKey(
                        name: "FK_PublishAuditEntries_PublishApprovals_ApprovalId",
                        column: x => x.ApprovalId,
                        principalTable: "PublishApprovals",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PublishAuditEntries_PublishJobs_JobId",
                        column: x => x.JobId,
                        principalTable: "PublishJobs",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_DeliveryLinks_ApprovalId",
                table: "DeliveryLinks",
                column: "ApprovalId");

            migrationBuilder.CreateIndex(
                name: "IX_DeliveryLinks_ExpiresAtUtc",
                table: "DeliveryLinks",
                column: "ExpiresAtUtc");

            migrationBuilder.CreateIndex(
                name: "IX_DeliveryLinks_PreparedImageId",
                table: "DeliveryLinks",
                column: "PreparedImageId");

            migrationBuilder.CreateIndex(
                name: "UX_DeliveryLinks_TokenHash",
                table: "DeliveryLinks",
                column: "TokenHash",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "UX_MetaConnections_Current",
                table: "MetaConnections",
                column: "IsCurrent",
                unique: true,
                filter: "[IsCurrent] = 1");

            migrationBuilder.CreateIndex(
                name: "IX_PreparedImages_Unpurged",
                table: "PreparedImages",
                column: "CreatedAtUtc",
                filter: "[PurgedAtUtc] IS NULL");

            migrationBuilder.CreateIndex(
                name: "UX_PreparedImages_StorageKey",
                table: "PreparedImages",
                column: "StorageKey",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PublishApprovals_DraftId_Platform",
                table: "PublishApprovals",
                columns: new[] { "DraftId", "Platform", "CreatedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_PublishApprovals_PreparedImageId",
                table: "PublishApprovals",
                column: "PreparedImageId");

            migrationBuilder.CreateIndex(
                name: "UX_PublishApprovals_Live",
                table: "PublishApprovals",
                columns: new[] { "DraftId", "Platform" },
                unique: true,
                filter: "[State] IN ('Pending', 'Approved')");

            migrationBuilder.CreateIndex(
                name: "IX_PublishAttempts_Outstanding",
                table: "PublishAttempts",
                column: "JobId",
                filter: "[PublishCallStartedAtUtc] IS NOT NULL AND [OutcomeRecordedAtUtc] IS NULL");

            migrationBuilder.CreateIndex(
                name: "UX_PublishAttempts_JobId_AttemptNumber",
                table: "PublishAttempts",
                columns: new[] { "JobId", "AttemptNumber" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "UX_PublishAttempts_JobId_FencingToken",
                table: "PublishAttempts",
                columns: new[] { "JobId", "FencingToken" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PublishAuditEntries_ApprovalId_OccurredAtUtc",
                table: "PublishAuditEntries",
                columns: new[] { "ApprovalId", "OccurredAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_PublishAuditEntries_JobId_OccurredAtUtc",
                table: "PublishAuditEntries",
                columns: new[] { "JobId", "OccurredAtUtc" });

            migrationBuilder.CreateIndex(
                name: "UX_PublishEvidence_ApprovalId",
                table: "PublishEvidence",
                column: "ApprovalId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PublishJobs_LeaseExpiresAtUtc",
                table: "PublishJobs",
                column: "LeaseExpiresAtUtc",
                filter: "[LeaseExpiresAtUtc] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_PublishJobs_Status_NextAttemptAtUtc",
                table: "PublishJobs",
                columns: new[] { "Status", "NextAttemptAtUtc" });

            migrationBuilder.CreateIndex(
                name: "UX_PublishJobs_ApprovalId",
                table: "PublishJobs",
                column: "ApprovalId",
                unique: true);

            // Triggers. Each is created through EXEC so CREATE TRIGGER is first in its own batch (the same technique as
            // AddLedgerAppendOnlyTriggers). Every trigger is set-based over inserted and deleted and raises its error with THROW.
            // Error numbers: 50001 append-only or never deleted, 50010 immutable column changed, 50011 illegal state or outcome
            // change, 50012 write-once column changed, 50013 approval lifecycle (D3), 50014 job lease without a valid attempt.
            migrationBuilder.Sql(CreateTrigger(ApprovalNoInsertApprovedTrigger));
            migrationBuilder.Sql(CreateTrigger(ApprovalGuardTrigger));
            migrationBuilder.Sql(CreateTrigger(ApprovalNoDeleteTrigger));
            migrationBuilder.Sql(CreateTrigger(JobGuardTrigger));
            migrationBuilder.Sql(CreateTrigger(JobNoDeleteTrigger));
            migrationBuilder.Sql(CreateTrigger(JobLeaseAttemptTrigger));
            migrationBuilder.Sql(CreateTrigger(AttemptGuardTrigger));
            migrationBuilder.Sql(CreateTrigger(AttemptNoDeleteTrigger));
            migrationBuilder.Sql(CreateTrigger(PreparedImageGuardTrigger));
            migrationBuilder.Sql(CreateTrigger(PreparedImageNoDeleteTrigger));
            migrationBuilder.Sql(CreateTrigger(EvidenceGuardTrigger));
            migrationBuilder.Sql(CreateTrigger(EvidenceNoDeleteTrigger));
            migrationBuilder.Sql(CreateTrigger(AuditAppendOnlyTrigger));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Single guard first, before anything is dropped, so a refused Down leaves the schema untouched.
            // Any row in any of the eight tables is publishing history, an image record or a connection (error 50020).
            // SET XACT_ABORT ON makes the THROW roll back the surrounding transaction, so a manual run of the generated down
            // script (SSMS, sqlcmd) does not leave a transaction open. The guard takes no lock: Down runs with the API stopped.
            migrationBuilder.Sql(DownGuardSql);

            migrationBuilder.Sql("DROP TRIGGER IF EXISTS [dbo].[TR_PublishAuditEntries_AppendOnly];");
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS [dbo].[TR_PublishEvidence_NoDelete];");
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS [dbo].[TR_PublishEvidence_Guard];");
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS [dbo].[TR_PreparedImages_NoDelete];");
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS [dbo].[TR_PreparedImages_Guard];");
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS [dbo].[TR_PublishAttempts_NoDelete];");
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS [dbo].[TR_PublishAttempts_Guard];");
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS [dbo].[TR_PublishJobs_LeaseAttempt];");
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS [dbo].[TR_PublishJobs_NoDelete];");
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS [dbo].[TR_PublishJobs_Guard];");
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS [dbo].[TR_PublishApprovals_NoDelete];");
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS [dbo].[TR_PublishApprovals_Guard];");
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS [dbo].[TR_PublishApprovals_NoInsertApproved];");

            // Reverse dependency order. Dropping a table drops its indexes, check constraints and foreign keys.
            migrationBuilder.DropTable(
                name: "PublishAuditEntries");

            migrationBuilder.DropTable(
                name: "DeliveryLinks");

            migrationBuilder.DropTable(
                name: "PublishEvidence");

            migrationBuilder.DropTable(
                name: "PublishAttempts");

            migrationBuilder.DropTable(
                name: "PublishJobs");

            migrationBuilder.DropTable(
                name: "PublishApprovals");

            migrationBuilder.DropTable(
                name: "MetaConnections");

            migrationBuilder.DropTable(
                name: "PreparedImages");
        }

        private const string DownGuardSql =
            "SET XACT_ABORT ON; " +
            "IF EXISTS (SELECT 1 FROM [dbo].[PublishApprovals]) OR EXISTS (SELECT 1 FROM [dbo].[PublishJobs]) " +
            "OR EXISTS (SELECT 1 FROM [dbo].[PublishAttempts]) OR EXISTS (SELECT 1 FROM [dbo].[PublishEvidence]) " +
            "OR EXISTS (SELECT 1 FROM [dbo].[PublishAuditEntries]) OR EXISTS (SELECT 1 FROM [dbo].[DeliveryLinks]) " +
            "OR EXISTS (SELECT 1 FROM [dbo].[PreparedImages]) OR EXISTS (SELECT 1 FROM [dbo].[MetaConnections]) " +
            "THROW 50020, N'AddSocialPublishing cannot be reversed while publishing data exists. Restore from backup instead.', 1;";

        private static string CreateTrigger(string triggerSql) =>
            "EXEC(N'" + triggerSql.Replace("'", "''", StringComparison.Ordinal) + "');";

        private const string ApprovalNoInsertApprovedTrigger = """
            CREATE TRIGGER [dbo].[TR_PublishApprovals_NoInsertApproved] ON [dbo].[PublishApprovals] AFTER INSERT AS
            BEGIN
                SET NOCOUNT ON;
                IF EXISTS (SELECT 1 FROM inserted WHERE State <> N'Pending' OR ApprovedAtUtc IS NOT NULL OR InvalidatedTrigger IS NOT NULL)
                    THROW 50013, N'PublishApprovals: an approval must be inserted as Pending.', 1;
            END
            """;

        private const string ApprovalGuardTrigger = """
            CREATE TRIGGER [dbo].[TR_PublishApprovals_Guard] ON [dbo].[PublishApprovals] AFTER UPDATE AS
            BEGIN
                SET NOCOUNT ON;
                IF (SELECT COUNT(*) FROM inserted) <> (SELECT COUNT(*) FROM inserted AS i INNER JOIN deleted AS d ON d.Id = i.Id)
                    THROW 50010, N'PublishApprovals: the key cannot change.', 1;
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
                    THROW 50010, N'PublishApprovals: immutable columns cannot change.', 1;
                IF EXISTS (SELECT 1 FROM inserted AS i INNER JOIN deleted AS d ON d.Id = i.Id
                           WHERE i.State <> d.State
                             AND NOT ((d.State = N'Pending' AND i.State IN (N'Approved', N'Invalidated', N'Withdrawn'))
                                   OR (d.State = N'Approved' AND i.State IN (N'Invalidated', N'Withdrawn'))))
                    THROW 50011, N'PublishApprovals: this state change is not allowed.', 1;
                IF EXISTS (SELECT 1 FROM inserted AS i INNER JOIN deleted AS d ON d.Id = i.Id
                           WHERE (d.ApprovedAtUtc IS NOT NULL AND (i.ApprovedAtUtc IS NULL OR i.ApprovedAtUtc <> d.ApprovedAtUtc))
                              OR (d.InvalidatedTrigger IS NOT NULL AND (i.InvalidatedTrigger IS NULL
                                  OR CAST(i.InvalidatedTrigger AS varbinary(max)) <> CAST(d.InvalidatedTrigger AS varbinary(max))))
                              OR (d.ApprovedAtUtc IS NULL AND i.ApprovedAtUtc IS NOT NULL AND NOT (d.State = N'Pending' AND i.State = N'Approved')))
                    THROW 50012, N'PublishApprovals: a write-once column changed.', 1;
                IF EXISTS (SELECT 1 FROM inserted AS i INNER JOIN deleted AS d ON d.Id = i.Id
                           WHERE i.State = N'Approved' AND d.State <> N'Approved'
                             AND (NOT EXISTS (SELECT 1 FROM dbo.PublishJobs AS j WHERE j.ApprovalId = i.Id)
                               OR NOT EXISTS (SELECT 1 FROM dbo.PublishEvidence AS e WHERE e.ApprovalId = i.Id)))
                    THROW 50013, N'PublishApprovals: an approval needs its job and evidence before it is Approved.', 1;
            END
            """;

        private const string ApprovalNoDeleteTrigger = """
            CREATE TRIGGER [dbo].[TR_PublishApprovals_NoDelete] ON [dbo].[PublishApprovals] INSTEAD OF DELETE AS
            BEGIN
                SET NOCOUNT ON;
                THROW 50001, N'PublishApprovals rows cannot be deleted.', 1;
            END
            """;

        private const string JobGuardTrigger = """
            CREATE TRIGGER [dbo].[TR_PublishJobs_Guard] ON [dbo].[PublishJobs] AFTER UPDATE AS
            BEGIN
                SET NOCOUNT ON;
                IF (SELECT COUNT(*) FROM inserted) <> (SELECT COUNT(*) FROM inserted AS i INNER JOIN deleted AS d ON d.Id = i.Id)
                    THROW 50010, N'PublishJobs: the key cannot change.', 1;
                IF EXISTS (SELECT 1 FROM inserted AS i INNER JOIN deleted AS d ON d.Id = i.Id
                           WHERE i.ApprovalId <> d.ApprovalId OR i.CreatedAtUtc <> d.CreatedAtUtc)
                    THROW 50010, N'PublishJobs: ApprovalId and CreatedAtUtc cannot change.', 1;
            END
            """;

        private const string JobNoDeleteTrigger = """
            CREATE TRIGGER [dbo].[TR_PublishJobs_NoDelete] ON [dbo].[PublishJobs] INSTEAD OF DELETE AS
            BEGIN
                SET NOCOUNT ON;
                THROW 50001, N'PublishJobs rows cannot be deleted.', 1;
            END
            """;

        // A held lease must reference an attempt of the same job. A job whose token was raised by an Owner event keeps a NULL
        // CurrentAttemptId and a NULL lease and is not affected. A reconciliation claim keeps the existing attempt id, which
        // already exists, so it passes. A claim must therefore insert its attempt before it updates the job row.
        private const string JobLeaseAttemptTrigger = """
            CREATE TRIGGER [dbo].[TR_PublishJobs_LeaseAttempt] ON [dbo].[PublishJobs] AFTER INSERT, UPDATE AS
            BEGIN
                SET NOCOUNT ON;
                IF EXISTS (SELECT 1 FROM inserted AS i
                           WHERE i.LeaseExpiresAtUtc IS NOT NULL
                             AND (i.CurrentAttemptId IS NULL
                               OR NOT EXISTS (SELECT 1 FROM dbo.PublishAttempts AS a WHERE a.Id = i.CurrentAttemptId AND a.JobId = i.Id)))
                    THROW 50014, N'PublishJobs: a held lease must reference an attempt of the same job.', 1;
            END
            """;

        private const string AttemptGuardTrigger = """
            CREATE TRIGGER [dbo].[TR_PublishAttempts_Guard] ON [dbo].[PublishAttempts] AFTER UPDATE AS
            BEGIN
                SET NOCOUNT ON;
                IF (SELECT COUNT(*) FROM inserted) <> (SELECT COUNT(*) FROM inserted AS i INNER JOIN deleted AS d ON d.Id = i.Id)
                    THROW 50010, N'PublishAttempts: the key cannot change.', 1;
                IF EXISTS (SELECT 1 FROM inserted AS i INNER JOIN deleted AS d ON d.Id = i.Id
                           WHERE i.JobId <> d.JobId OR CAST(i.Destination AS varbinary(max)) <> CAST(d.Destination AS varbinary(max))
                              OR i.AttemptNumber <> d.AttemptNumber
                              OR i.FencingToken <> d.FencingToken OR i.StartedAtUtc <> d.StartedAtUtc OR i.CreatedAtUtc <> d.CreatedAtUtc)
                    THROW 50010, N'PublishAttempts: immutable columns cannot change.', 1;
                IF EXISTS (SELECT 1 FROM inserted AS i INNER JOIN deleted AS d ON d.Id = i.Id
                           WHERE (d.PublishCallStartedAtUtc IS NOT NULL AND (i.PublishCallStartedAtUtc IS NULL OR i.PublishCallStartedAtUtc <> d.PublishCallStartedAtUtc))
                              OR (d.RemoteContainerId IS NOT NULL AND (i.RemoteContainerId IS NULL
                                  OR CAST(i.RemoteContainerId AS varbinary(max)) <> CAST(d.RemoteContainerId AS varbinary(max))))
                              OR (d.RemotePostId IS NOT NULL AND (i.RemotePostId IS NULL
                                  OR CAST(i.RemotePostId AS varbinary(max)) <> CAST(d.RemotePostId AS varbinary(max)))))
                    THROW 50012, N'PublishAttempts: a write-once column changed.', 1;
                IF EXISTS (SELECT 1 FROM inserted AS i INNER JOIN deleted AS d ON d.Id = i.Id
                           WHERE i.Outcome <> d.Outcome
                             AND NOT (d.Outcome = N'Pending'
                                   OR (d.Outcome IN (N'TimeoutAfterSend', N'ConnectionLostAfterSend', N'OutcomeUnknown')
                                       AND i.Outcome IN (N'Succeeded', N'ReconciledNoMatch'))))
                    THROW 50011, N'PublishAttempts: this outcome change is not allowed.', 1;
                IF EXISTS (SELECT 1 FROM inserted AS i INNER JOIN deleted AS d ON d.Id = i.Id
                           WHERE d.Outcome <> N'Pending' AND i.Outcome = d.Outcome
                             AND NOT EXISTS (
                                 SELECT i.OutcomeRecordedAtUtc, i.CompletedAtUtc, CAST(i.DetailRedacted AS varbinary(max)), i.PublishCallStartedAtUtc,
                                        CAST(i.RemoteContainerId AS varbinary(max)), CAST(i.RemotePostId AS varbinary(max))
                                 INTERSECT
                                 SELECT d.OutcomeRecordedAtUtc, d.CompletedAtUtc, CAST(d.DetailRedacted AS varbinary(max)), d.PublishCallStartedAtUtc,
                                        CAST(d.RemoteContainerId AS varbinary(max)), CAST(d.RemotePostId AS varbinary(max))))
                    THROW 50011, N'PublishAttempts: a recorded outcome cannot be rewritten.', 1;
            END
            """;

        private const string AttemptNoDeleteTrigger = """
            CREATE TRIGGER [dbo].[TR_PublishAttempts_NoDelete] ON [dbo].[PublishAttempts] INSTEAD OF DELETE AS
            BEGIN
                SET NOCOUNT ON;
                THROW 50001, N'PublishAttempts rows cannot be deleted.', 1;
            END
            """;

        private const string PreparedImageGuardTrigger = """
            CREATE TRIGGER [dbo].[TR_PreparedImages_Guard] ON [dbo].[PreparedImages] AFTER UPDATE AS
            BEGIN
                SET NOCOUNT ON;
                IF (SELECT COUNT(*) FROM inserted) <> (SELECT COUNT(*) FROM inserted AS i INNER JOIN deleted AS d ON d.Id = i.Id)
                    THROW 50010, N'PreparedImages: the key cannot change.', 1;
                IF EXISTS (SELECT 1 FROM inserted AS i INNER JOIN deleted AS d ON d.Id = i.Id
                           WHERE CAST(i.StorageKey AS varbinary(max)) <> CAST(d.StorageKey AS varbinary(max))
                              OR CAST(i.MimeType AS varbinary(max)) <> CAST(d.MimeType AS varbinary(max))
                              OR i.SizeBytes <> d.SizeBytes OR i.Width <> d.Width OR i.Height <> d.Height
                              OR CAST(i.Sha256 AS varbinary(max)) <> CAST(d.Sha256 AS varbinary(max))
                              OR i.SourcePhotoId <> d.SourcePhotoId OR i.CreatedAtUtc <> d.CreatedAtUtc)
                    THROW 50010, N'PreparedImages: immutable columns cannot change.', 1;
                IF EXISTS (SELECT 1 FROM inserted AS i INNER JOIN deleted AS d ON d.Id = i.Id
                           WHERE d.PurgedAtUtc IS NOT NULL AND (i.PurgedAtUtc IS NULL OR i.PurgedAtUtc <> d.PurgedAtUtc))
                    THROW 50012, N'PreparedImages: PurgedAtUtc is write-once.', 1;
            END
            """;

        private const string PreparedImageNoDeleteTrigger = """
            CREATE TRIGGER [dbo].[TR_PreparedImages_NoDelete] ON [dbo].[PreparedImages] INSTEAD OF DELETE AS
            BEGIN
                SET NOCOUNT ON;
                THROW 50001, N'PreparedImages rows cannot be deleted.', 1;
            END
            """;

        private const string EvidenceGuardTrigger = """
            CREATE TRIGGER [dbo].[TR_PublishEvidence_Guard] ON [dbo].[PublishEvidence] AFTER UPDATE AS
            BEGIN
                SET NOCOUNT ON;
                IF (SELECT COUNT(*) FROM inserted) <> (SELECT COUNT(*) FROM inserted AS i INNER JOIN deleted AS d ON d.Id = i.Id)
                    THROW 50010, N'PublishEvidence: the key cannot change.', 1;
                IF EXISTS (SELECT 1 FROM inserted AS i INNER JOIN deleted AS d ON d.Id = i.Id
                           WHERE i.ApprovalId <> d.ApprovalId OR CAST(i.ImageSha256 AS varbinary(max)) <> CAST(d.ImageSha256 AS varbinary(max))
                              OR i.ImageWidth <> d.ImageWidth OR i.ImageHeight <> d.ImageHeight OR i.ImageSizeBytes <> d.ImageSizeBytes
                              OR CAST(i.ImageMimeType AS varbinary(max)) <> CAST(d.ImageMimeType AS varbinary(max))
                              OR CAST(i.ApprovedContentHash AS varbinary(max)) <> CAST(d.ApprovedContentHash AS varbinary(max))
                              OR i.CreatedAtUtc <> d.CreatedAtUtc)
                    THROW 50010, N'PublishEvidence: immutable columns cannot change.', 1;
                IF EXISTS (SELECT 1 FROM inserted AS i INNER JOIN deleted AS d ON d.Id = i.Id
                           WHERE (d.RemotePublicationId IS NOT NULL AND (i.RemotePublicationId IS NULL
                                  OR CAST(i.RemotePublicationId AS varbinary(max)) <> CAST(d.RemotePublicationId AS varbinary(max))))
                              OR (d.PublishedAtUtc IS NOT NULL AND (i.PublishedAtUtc IS NULL OR i.PublishedAtUtc <> d.PublishedAtUtc)))
                    THROW 50012, N'PublishEvidence: the publication fields are write-once.', 1;
            END
            """;

        private const string EvidenceNoDeleteTrigger = """
            CREATE TRIGGER [dbo].[TR_PublishEvidence_NoDelete] ON [dbo].[PublishEvidence] INSTEAD OF DELETE AS
            BEGIN
                SET NOCOUNT ON;
                THROW 50001, N'PublishEvidence rows cannot be deleted.', 1;
            END
            """;

        private const string AuditAppendOnlyTrigger = """
            CREATE TRIGGER [dbo].[TR_PublishAuditEntries_AppendOnly] ON [dbo].[PublishAuditEntries] INSTEAD OF UPDATE, DELETE AS
            BEGIN
                SET NOCOUNT ON;
                THROW 50001, N'PublishAuditEntries is append-only: rows cannot be updated or deleted.', 1;
            END
            """;
    }
}
