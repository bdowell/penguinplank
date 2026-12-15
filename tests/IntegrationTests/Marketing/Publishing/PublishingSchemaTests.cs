using System.Text.RegularExpressions;
using IntegrationTests.Persistence;
using Microsoft.Data.SqlClient;
using PenguinPlank.Application.Marketing.Publishing;
using PenguinPlank.Domain.Marketing;
using PenguinPlank.Domain.Marketing.Publishing;
namespace IntegrationTests.Marketing.Publishing;
/// <summary>
/// Schema tests for migration <c>AddSocialPublishing</c> against a real isolated SQL Server database built from the
/// actual migrations: tables, columns, types, nullability, collations, constraints, indexes, foreign keys and triggers.
/// </summary>
[Collection(SqlServerDatabaseTestGroup.Name)]
public sealed partial class PublishingSchemaTests
{
    internal static readonly string[] NewTables =
    [
        "PreparedImages",
        "MetaConnections",
        "PublishApprovals",
        "PublishJobs",
        "PublishAttempts",
        "PublishEvidence",
        "DeliveryLinks",
        "PublishAuditEntries",
    ];
    internal static readonly string[] NewTriggers =
    [
        "TR_PublishApprovals_NoInsertApproved",
        "TR_PublishApprovals_Guard",
        "TR_PublishApprovals_NoDelete",
        "TR_PublishJobs_Guard",
        "TR_PublishJobs_NoDelete",
        "TR_PublishJobs_LeaseAttempt",
        "TR_PublishAttempts_Guard",
        "TR_PublishAttempts_NoDelete",
        "TR_PreparedImages_Guard",
        "TR_PreparedImages_NoDelete",
        "TR_PublishEvidence_Guard",
        "TR_PublishEvidence_NoDelete",
        "TR_PublishAuditEntries_AppendOnly",
    ];
    private const string ColumnSql =
        "SELECT c.name + '|' + CASE " +
        "WHEN t.name IN ('nvarchar','nchar') THEN t.name + '(' + CASE WHEN c.max_length = -1 THEN 'max' ELSE CAST(c.max_length / 2 AS varchar(10)) END + ')' " +
        "WHEN t.name IN ('char','varchar','binary','varbinary') THEN t.name + '(' + CASE WHEN c.max_length = -1 THEN 'max' ELSE CAST(c.max_length AS varchar(10)) END + ')' " +
        "WHEN t.name = 'datetime2' THEN 'datetime2(' + CAST(c.scale AS varchar(3)) + ')' ELSE t.name END " +
        "+ '|' + CASE WHEN c.is_nullable = 1 THEN 'null' ELSE 'not null' END + '|' + ISNULL(c.collation_name, '-') " +
        "FROM sys.columns c JOIN sys.types t ON t.user_type_id = c.user_type_id " +
        "WHERE c.object_id = OBJECT_ID(@table) ORDER BY c.column_id";
    private readonly PublishingDb _db;
    public PublishingSchemaTests(SqlServerDatabaseFixture fixture)
    {
        _db = new PublishingDb(fixture.ConnectionString);
    }
    [Theory]
    [MemberData(nameof(TableNames))]
    public async Task Migrate_CreatesTableAsync(string table)
    {
        Assert.Equal(1, await _db.ScalarAsync<int>("SELECT COUNT(*) FROM sys.tables WHERE name = @name AND SCHEMA_NAME(schema_id) = 'dbo'", new SqlParameter("@name", table)));
    }
    public static TheoryData<string> TableNames() => [.. NewTables];
    [Theory]
    [InlineData("PreparedImages", "Id|uniqueidentifier|not null|-;StorageKey|nvarchar(200)|not null|Latin1_General_100_BIN2;MimeType|nvarchar(100)|not null|Latin1_General_100_BIN2;SizeBytes|bigint|not null|-;Width|int|not null|-;Height|int|not null|-;Sha256|char(64)|not null|Latin1_General_100_BIN2;SourcePhotoId|uniqueidentifier|not null|-;PurgedAtUtc|datetimeoffset|null|-;CreatedAtUtc|datetimeoffset|not null|-;UpdatedAtUtc|datetimeoffset|not null|-")]
    [InlineData("PublishApprovals", "Id|uniqueidentifier|not null|-;DraftId|uniqueidentifier|not null|-;Platform|nvarchar(16)|not null|Latin1_General_100_BIN2;State|nvarchar(16)|not null|Latin1_General_100_BIN2;Caption|nvarchar(max)|not null|{DEFAULT};PreparedImageId|uniqueidentifier|not null|-;PreparedImageSha256|char(64)|not null|Latin1_General_100_BIN2;PlannedAtUtc|datetimeoffset|not null|-;PlannedLocalDateTime|datetime2(7)|not null|-;SchedulingZoneId|nvarchar(64)|not null|Latin1_General_100_BIN2;FallbackOccurrence|nvarchar(8)|null|Latin1_General_100_BIN2;PostIntent|nvarchar(16)|null|Latin1_General_100_BIN2;ImageRemediationKind|nvarchar(16)|null|Latin1_General_100_BIN2;ImageRemediationParameters|nvarchar(200)|not null|{DEFAULT};ImageConfirmedAtUtc|datetimeoffset|not null|-;SourceType|nvarchar(16)|not null|Latin1_General_100_BIN2;SourceId|uniqueidentifier|not null|-;AcknowledgedWarningCodes|nvarchar(1000)|not null|Latin1_General_100_BIN2;ContentHash|char(64)|not null|Latin1_General_100_BIN2;InvalidationFingerprint|nvarchar(max)|not null|{DEFAULT};InvalidatedTrigger|nvarchar(32)|null|Latin1_General_100_BIN2;CreatedBy|uniqueidentifier|not null|-;ApprovedAtUtc|datetimeoffset|null|-;StateChangedAtUtc|datetimeoffset|not null|-;CreatedAtUtc|datetimeoffset|not null|-;UpdatedAtUtc|datetimeoffset|not null|-;RowVersion|timestamp|not null|-")]
    [InlineData("PublishJobs", "Id|uniqueidentifier|not null|-;ApprovalId|uniqueidentifier|not null|-;Status|nvarchar(32)|not null|Latin1_General_100_BIN2;HoldReason|nvarchar(32)|null|Latin1_General_100_BIN2;RemoteContainerId|nvarchar(128)|null|Latin1_General_100_BIN2;RemotePostId|nvarchar(128)|null|Latin1_General_100_BIN2;RemotePostUrl|nvarchar(2048)|null|Latin1_General_100_BIN2;ContainerReadyAtUtc|datetimeoffset|null|-;FencingToken|bigint|not null|-;CurrentAttemptId|uniqueidentifier|null|-;ClaimedAtUtc|datetimeoffset|null|-;LeaseExpiresAtUtc|datetimeoffset|null|-;NextAttemptAtUtc|datetimeoffset|null|-;FailedAtUtc|datetimeoffset|null|-;TerminalAtUtc|datetimeoffset|null|-;LastErrorRedacted|nvarchar(2000)|null|{DEFAULT};CreatedAtUtc|datetimeoffset|not null|-;UpdatedAtUtc|datetimeoffset|not null|-;RowVersion|timestamp|not null|-")]
    [InlineData("PublishAttempts", "Id|uniqueidentifier|not null|-;JobId|uniqueidentifier|not null|-;Destination|nvarchar(64)|not null|Latin1_General_100_BIN2;AttemptNumber|int|not null|-;FencingToken|bigint|not null|-;StartedAtUtc|datetimeoffset|not null|-;PublishCallStartedAtUtc|datetimeoffset|null|-;OutcomeRecordedAtUtc|datetimeoffset|null|-;CompletedAtUtc|datetimeoffset|null|-;Outcome|nvarchar(32)|not null|Latin1_General_100_BIN2;RemoteContainerId|nvarchar(128)|null|Latin1_General_100_BIN2;RemotePostId|nvarchar(128)|null|Latin1_General_100_BIN2;DetailRedacted|nvarchar(2000)|null|{DEFAULT};CreatedAtUtc|datetimeoffset|not null|-;UpdatedAtUtc|datetimeoffset|not null|-;RowVersion|timestamp|not null|-")]
    [InlineData("PublishEvidence", "Id|uniqueidentifier|not null|-;ApprovalId|uniqueidentifier|not null|-;ImageSha256|char(64)|not null|Latin1_General_100_BIN2;ImageWidth|int|not null|-;ImageHeight|int|not null|-;ImageSizeBytes|bigint|not null|-;ImageMimeType|nvarchar(100)|not null|Latin1_General_100_BIN2;ApprovedContentHash|char(64)|not null|Latin1_General_100_BIN2;RemotePublicationId|nvarchar(128)|null|Latin1_General_100_BIN2;PublishedAtUtc|datetimeoffset|null|-;CreatedAtUtc|datetimeoffset|not null|-;UpdatedAtUtc|datetimeoffset|not null|-")]
    [InlineData("DeliveryLinks", "Id|uniqueidentifier|not null|-;PreparedImageId|uniqueidentifier|not null|-;ApprovalId|uniqueidentifier|not null|-;TokenHash|binary(32)|not null|-;IssuedAtUtc|datetimeoffset|not null|-;ExpiresAtUtc|datetimeoffset|not null|-;RevokedAtUtc|datetimeoffset|null|-;ServeCount|int|not null|-;CreatedAtUtc|datetimeoffset|not null|-;UpdatedAtUtc|datetimeoffset|not null|-")]
    [InlineData("PublishAuditEntries", "Id|uniqueidentifier|not null|-;OccurredAtUtc|datetimeoffset|not null|-;ActorType|nvarchar(16)|not null|Latin1_General_100_BIN2;ActorId|uniqueidentifier|null|-;EventType|nvarchar(64)|not null|{DEFAULT};ApprovalId|uniqueidentifier|null|-;JobId|uniqueidentifier|null|-;DetailRedacted|nvarchar(2000)|not null|{DEFAULT};OwnerAuthorizationRef|nvarchar(200)|null|{DEFAULT};CreatedAtUtc|datetimeoffset|not null|-;UpdatedAtUtc|datetimeoffset|not null|-")]
    [InlineData("MetaConnections", "Id|uniqueidentifier|not null|-;Route|nvarchar(24)|not null|Latin1_General_100_BIN2;IsCurrent|bit|not null|-;FacebookState|nvarchar(16)|not null|Latin1_General_100_BIN2;InstagramState|nvarchar(16)|not null|Latin1_General_100_BIN2;GrantedScopes|nvarchar(2000)|not null|Latin1_General_100_BIN2;TokenType|nvarchar(32)|null|{DEFAULT};IssuedAtUtc|datetimeoffset|not null|-;ExpiresAtUtc|datetimeoffset|null|-;DataAccessExpiresAtUtc|datetimeoffset|null|-;TokenInvalidatedAtUtc|datetimeoffset|null|-;TokenLastFour|nchar(4)|null|{DEFAULT};UserTokenCiphertext|varbinary(max)|null|-;PageTokenCiphertext|varbinary(max)|null|-;PageId|nvarchar(64)|null|Latin1_General_100_BIN2;InstagramAccountId|nvarchar(64)|null|Latin1_General_100_BIN2;InstagramAccountType|nvarchar(16)|not null|Latin1_General_100_BIN2;VisibilityStatus|nvarchar(16)|not null|Latin1_General_100_BIN2;InstagramAccountTypeConfirmedAtUtc|datetimeoffset|null|-;PagePublishingAuthorizationConfirmedAtUtc|datetimeoffset|null|-;PageTwoFactorConfirmedAtUtc|datetimeoffset|null|-;ConnectStateHash|binary(32)|null|-;ConnectStateExpiresAtUtc|datetimeoffset|null|-;CreatedAtUtc|datetimeoffset|not null|-;UpdatedAtUtc|datetimeoffset|not null|-;RowVersion|timestamp|not null|-")]
    public async Task Migrate_CreatesExpectedColumnsTypesNullabilityAndCollationsAsync(string table, string expected)
    {
        string defaultCollation = await _db.ScalarAsync<string>("SELECT CAST(DATABASEPROPERTYEX(DB_NAME(), 'Collation') AS nvarchar(128))");
        List<string> actual = await _db.StringsAsync(ColumnSql, new SqlParameter("@table", $"dbo.{table}"));
        string[] expectedColumns = expected.Replace("{DEFAULT}", defaultCollation, StringComparison.Ordinal).Split(';');
        Assert.Equal(expectedColumns, actual);
    }
    [Fact]
    public async Task Migrate_DestinationAndRemoteIdsUseCaseSensitiveBinaryCollationNotTheServerDefaultAsync()
    {
        List<string> columns = await _db.StringsAsync(
            "SELECT OBJECT_NAME(c.object_id) + '.' + c.name + '=' + c.collation_name FROM sys.columns c " +
            "WHERE (c.object_id = OBJECT_ID('dbo.PublishAttempts') AND c.name IN ('Destination','RemoteContainerId','RemotePostId')) " +
            "OR (c.object_id = OBJECT_ID('dbo.PublishJobs') AND c.name IN ('RemoteContainerId','RemotePostId','RemotePostUrl')) " +
            "OR (c.object_id = OBJECT_ID('dbo.PublishEvidence') AND c.name = 'RemotePublicationId') ORDER BY 1");
        Assert.Equal(7, columns.Count);
        Assert.All(columns, column => Assert.EndsWith("=Latin1_General_100_BIN2", column, StringComparison.Ordinal));
    }
    [Fact]
    public async Task Migrate_DefaultsExistOnlyWhereDesignedAsync()
    {
        List<string> defaults = await _db.StringsAsync(
            "SELECT OBJECT_NAME(d.parent_object_id) + '.' + c.name + '=' + d.definition FROM sys.default_constraints d " +
            "JOIN sys.columns c ON c.object_id = d.parent_object_id AND c.column_id = d.parent_column_id " +
            "WHERE OBJECT_NAME(d.parent_object_id) IN ('PreparedImages','MetaConnections','PublishApprovals','PublishJobs','PublishAttempts','PublishEvidence','DeliveryLinks','PublishAuditEntries') ORDER BY 1");
        Assert.Equal(
            [
                "DeliveryLinks.ServeCount=((0))",
                "MetaConnections.InstagramAccountType=(N'Unknown')",
                "MetaConnections.IsCurrent=(CONVERT([bit],(0)))",
                "MetaConnections.VisibilityStatus=(N'Unknown')",
                "PublishAttempts.Outcome=(N'Pending')",
                "PublishJobs.FencingToken=(CONVERT([bigint],(0)))",
            ],
            defaults);
    }
    [Fact]
    public async Task Migrate_CreatesExactlyTheDesignedCheckConstraintsAsync()
    {
        List<string> checks = await _db.StringsAsync(
            "SELECT name FROM sys.check_constraints WHERE parent_object_id IN (SELECT object_id FROM sys.tables WHERE name IN ('PreparedImages','MetaConnections','PublishApprovals','PublishJobs','PublishAttempts','PublishEvidence','DeliveryLinks','PublishAuditEntries')) ORDER BY name");
        string[] expected =
        [
            "CK_DeliveryLinks_ExpiresAfterIssued", "CK_DeliveryLinks_RevokedNotBeforeIssued", "CK_DeliveryLinks_ServeCount",
            "CK_MetaConnections_CiphertextNotEmpty", "CK_MetaConnections_CiphertextOnlyWhenCurrent", "CK_MetaConnections_FacebookState",
            "CK_MetaConnections_GrantedScopes", "CK_MetaConnections_InstagramAccountType", "CK_MetaConnections_InstagramState",
            "CK_MetaConnections_NotConnectedHasNoCiphertext", "CK_MetaConnections_Route", "CK_MetaConnections_TokenLastFour",
            "CK_MetaConnections_VisibilityStatus",
            "CK_PreparedImages_Height", "CK_PreparedImages_MimeType", "CK_PreparedImages_Sha256", "CK_PreparedImages_SizeBytes", "CK_PreparedImages_Width",
            "CK_PublishApprovals_AcknowledgedWarningCodes", "CK_PublishApprovals_ApprovedAtMatchesState", "CK_PublishApprovals_ContentHash",
            "CK_PublishApprovals_FallbackOccurrence", "CK_PublishApprovals_ImageRemediationKind", "CK_PublishApprovals_InvalidatedTrigger",
            "CK_PublishApprovals_InvalidatedTriggerMatchesState", "CK_PublishApprovals_Platform", "CK_PublishApprovals_PostIntent",
            "CK_PublishApprovals_PreparedImageSha256", "CK_PublishApprovals_SourceType", "CK_PublishApprovals_State",
            "CK_PublishAttempts_AttemptNumber", "CK_PublishAttempts_CompletedMatchesRecorded", "CK_PublishAttempts_DestinationNotBlank",
            "CK_PublishAttempts_FencingToken", "CK_PublishAttempts_Outcome", "CK_PublishAttempts_OutcomeRecordedMatchesOutcome",
            "CK_PublishAttempts_UncertainAfterSendHasCallStart",
            "CK_PublishAuditEntries_ActorType", "CK_PublishAuditEntries_EventTypeNotBlank", "CK_PublishAuditEntries_OwnerHasActor",
            "CK_PublishEvidence_ApprovedContentHash", "CK_PublishEvidence_ImageHeight", "CK_PublishEvidence_ImageMimeType",
            "CK_PublishEvidence_ImageSha256", "CK_PublishEvidence_ImageSizeBytes", "CK_PublishEvidence_ImageWidth", "CK_PublishEvidence_PublicationPair",
            "CK_PublishJobs_AttemptRequiresToken", "CK_PublishJobs_FailedAtMatchesStatus", "CK_PublishJobs_FencingToken",
            "CK_PublishJobs_HoldReason", "CK_PublishJobs_HoldReasonMatchesStatus", "CK_PublishJobs_LeasePair",
            "CK_PublishJobs_PublishedHasRemoteReference", "CK_PublishJobs_Status", "CK_PublishJobs_TerminalAtMatchesStatus",
        ];
        Assert.Equal(56, expected.Length);
        Assert.Equal([.. expected.Order(StringComparer.Ordinal)], [.. checks.Order(StringComparer.Ordinal)]);
    }
    [Fact]
    public async Task Migrate_FencingChecksHaveTheOwnerDecidedTextAsync()
    {
        string token = await _db.ScalarAsync<string>("SELECT definition FROM sys.check_constraints WHERE name = 'CK_PublishJobs_FencingToken'");
        string attempt = await _db.ScalarAsync<string>("SELECT definition FROM sys.check_constraints WHERE name = 'CK_PublishJobs_AttemptRequiresToken'");
        Assert.Equal("([FencingToken]>=(0))", token);
        Assert.Contains("[CurrentAttemptId] IS NULL", attempt, StringComparison.Ordinal);
        Assert.Contains("[FencingToken]>(0)", attempt, StringComparison.Ordinal);
        Assert.Contains("00000000-0000-0000-0000-000000000000", attempt, StringComparison.Ordinal);
    }
    [Theory]
    [InlineData("CK_PublishApprovals_State", new[] { "Pending", "Approved", "Invalidated", "Withdrawn" })]
    [InlineData("CK_PublishApprovals_Platform", new[] { "Facebook", "Instagram" })]
    [InlineData("CK_PublishApprovals_PostIntent", new[] { "Announcement", "HappeningNow", "Recap" })]
    [InlineData("CK_PublishApprovals_ImageRemediationKind", new[] { "Crop", "Pad", "Replace" })]
    [InlineData("CK_PublishApprovals_SourceType", new[] { "Event", "Product", "Variant", "Batch" })]
    [InlineData("CK_PublishApprovals_FallbackOccurrence", new[] { "First", "Second" })]
    [InlineData("CK_PublishApprovals_InvalidatedTrigger", new[] { "CaptionEdited", "PhotosChanged", "PlannedDateChanged", "ChannelChanged", "AvailabilityChanged", "EventDetailsChanged", "ProductDetailsChanged", "StageChanged", "SourceMissing" })]
    [InlineData("CK_PublishJobs_Status", new[] { "Scheduled", "Preparing", "Publishing", "Published", "Failed", "PublishingOutcomeUnknown", "Held", "Cancelled" })]
    [InlineData("CK_PublishJobs_HoldReason", new[] { "PublishingDisabled", "ConnectionNeedsRenewal", "QuotaExhausted", "QuotaReadFailed", "MissedPost", "StaleContent", "ImageChecksumMismatch", "ApprovalInvalidated", "OwnerDisconnected", "RetriesExhausted" })]
    [InlineData("CK_PublishAttempts_Outcome", new[] { "Pending", "Succeeded", "TransientFailure", "RateLimited", "PlatformRejected", "TimeoutAfterSend", "ConnectionLostAfterSend", "OutcomeUnknown", "InvalidToken", "ReconciledNoMatch" })]
    [InlineData("CK_MetaConnections_Route", new[] { "FacebookLogin", "InstagramLogin" })]
    [InlineData("CK_MetaConnections_FacebookState", new[] { "NotConnected", "Active", "NeedsRenewal", "NeedsAttention" })]
    [InlineData("CK_MetaConnections_InstagramState", new[] { "NotConnected", "Active", "NeedsRenewal", "NeedsAttention" })]
    [InlineData("CK_MetaConnections_InstagramAccountType", new[] { "Unknown", "Business", "Creator" })]
    [InlineData("CK_MetaConnections_VisibilityStatus", new[] { "Unknown", "RoleUsersOnly", "Public" })]
    [InlineData("CK_PublishAuditEntries_ActorType", new[] { "Owner", "System" })]
    public async Task StoredEnums_CheckConstraintListsTheExactDomainMemberNamesAsync(string constraint, string[] expectedNames)
    {
        string definition = await _db.ScalarAsync<string>("SELECT definition FROM sys.check_constraints WHERE name = @name", new SqlParameter("@name", constraint));
        string[] actual = [.. Regex.Matches(definition, "'([^']*)'").Select(match => match.Groups[1].Value).Order(StringComparer.Ordinal)];
        Assert.Equal([.. expectedNames.Order(StringComparer.Ordinal)], actual);
    }
    [Fact]
    public void StoredEnums_ExpectedListsEqualTheCurrentDomainEnumsAndHashedNumbersArePinned()
    {
        Assert.Equal(["Pending", "Approved", "Invalidated", "Withdrawn"], Enum.GetNames<ApprovalState>());
        Assert.Equal(["Facebook", "Instagram"], Enum.GetNames<PublishingPlatform>());
        Assert.Equal(["Announcement", "HappeningNow", "Recap"], Enum.GetNames<PostIntent>());
        Assert.Equal(["Crop", "Pad", "Replace"], Enum.GetNames<ImageRemediationKind>());
        Assert.Equal(["Event", "Product", "Variant", "Batch"], Enum.GetNames<SocialSourceType>());
        Assert.Equal(["First", "Second"], Enum.GetNames<AmbiguousOccurrence>());
        Assert.Equal(["CaptionEdited", "PhotosChanged", "PlannedDateChanged", "ChannelChanged", "AvailabilityChanged", "EventDetailsChanged", "ProductDetailsChanged", "StageChanged", "SourceMissing"], Enum.GetNames<InvalidationTrigger>());
        Assert.Equal(["Scheduled", "Preparing", "Publishing", "Published", "Failed", "PublishingOutcomeUnknown", "Held", "Cancelled"], Enum.GetNames<PublishStatus>());
        Assert.Equal(["PublishingDisabled", "ConnectionNeedsRenewal", "QuotaExhausted", "QuotaReadFailed", "MissedPost", "StaleContent", "ImageChecksumMismatch", "ApprovalInvalidated", "OwnerDisconnected", "RetriesExhausted"], Enum.GetNames<HoldReason>());
        Assert.Equal(["Pending", "Succeeded", "TransientFailure", "RateLimited", "PlatformRejected", "TimeoutAfterSend", "ConnectionLostAfterSend", "OutcomeUnknown", "InvalidToken", "ReconciledNoMatch"], Enum.GetNames<AttemptOutcome>());
        Assert.Equal(["NotConnected", "Active", "NeedsRenewal", "NeedsAttention"], Enum.GetNames<ConnectionState>());
        Assert.Equal(["FacebookLogin", "InstagramLogin"], Enum.GetNames<MetaRoute>());
        Assert.Equal(["Unknown", "Business", "Creator"], Enum.GetNames<MetaInstagramAccountType>());
        Assert.Equal(["Unknown", "RoleUsersOnly", "Public"], Enum.GetNames<MetaVisibilityStatus>());
        Assert.Equal(["Owner", "System"], Enum.GetNames<PublishAuditActorType>());
        // The approval content hash writes these enums as integers, so a reorder would invalidate stored hashes.
        Assert.Equal([0, 1], Enum.GetValues<PublishingPlatform>().Select(value => (int)value));
        Assert.Equal([0, 1, 2, 3], Enum.GetValues<SocialSourceType>().Select(value => (int)value));
        Assert.Equal([0, 1, 2], Enum.GetValues<PostIntent>().Select(value => (int)value));
        Assert.Equal([0, 1, 2], Enum.GetValues<ImageRemediationKind>().Select(value => (int)value));
        Assert.Equal([0, 1, 2, 3, 4, 5, 6, 7, 8], Enum.GetValues<SocialWarningCode>().Select(value => (int)value));
    }
    [Fact]
    public async Task Migrate_CreatesExactlyTheDesignedIndexesAsync()
    {
        List<string> indexes = await _db.StringsAsync(
            "SELECT i.name + '|' + CASE WHEN i.is_unique = 1 THEN 'unique' ELSE 'nonunique' END + '|' + CASE WHEN i.has_filter = 1 THEN 'filtered' ELSE 'all' END " +
            "FROM sys.indexes i JOIN sys.tables t ON t.object_id = i.object_id " +
            "WHERE t.name IN ('PreparedImages','MetaConnections','PublishApprovals','PublishJobs','PublishAttempts','PublishEvidence','DeliveryLinks','PublishAuditEntries') AND i.is_primary_key = 0 AND i.type > 0 ORDER BY i.name");
        string[] expected =
        [
            "IX_DeliveryLinks_ApprovalId|nonunique|all",
            "IX_DeliveryLinks_ExpiresAtUtc|nonunique|all",
            "IX_DeliveryLinks_PreparedImageId|nonunique|all",
            "IX_PreparedImages_Unpurged|nonunique|filtered",
            "IX_PublishApprovals_DraftId_Platform|nonunique|all",
            "IX_PublishApprovals_PreparedImageId|nonunique|all",
            "IX_PublishAttempts_Outstanding|nonunique|filtered",
            "IX_PublishAuditEntries_ApprovalId_OccurredAtUtc|nonunique|all",
            "IX_PublishAuditEntries_JobId_OccurredAtUtc|nonunique|all",
            "IX_PublishJobs_LeaseExpiresAtUtc|nonunique|filtered",
            "IX_PublishJobs_Status_NextAttemptAtUtc|nonunique|all",
            "UX_DeliveryLinks_TokenHash|unique|all",
            "UX_MetaConnections_Current|unique|filtered",
            "UX_PreparedImages_StorageKey|unique|all",
            "UX_PublishApprovals_Live|unique|filtered",
            "UX_PublishAttempts_JobId_AttemptNumber|unique|all",
            "UX_PublishAttempts_JobId_FencingToken|unique|all",
            "UX_PublishEvidence_ApprovalId|unique|all",
            "UX_PublishJobs_ApprovalId|unique|all",
        ];
        Assert.Equal(19, expected.Length);
        Assert.Equal([.. expected.Order(StringComparer.Ordinal)], [.. indexes.Order(StringComparer.Ordinal)]);
    }
    [Fact]
    public async Task Migrate_LiveApprovalIndexCoversOnlyPendingAndApprovedAsync()
    {
        string filter = await _db.ScalarAsync<string>("SELECT filter_definition FROM sys.indexes WHERE name = 'UX_PublishApprovals_Live'");
        string[] names = [.. Regex.Matches(filter, "'([^']*)'").Select(match => match.Groups[1].Value).Order(StringComparer.Ordinal)];
        Assert.Equal(["Approved", "Pending"], names);
    }
    [Fact]
    public async Task Migrate_CreatesNineNoActionForeignKeysAndNoCascadesAsync()
    {
        List<string> foreignKeys = await _db.StringsAsync(
            "SELECT f.name + '|' + OBJECT_NAME(f.referenced_object_id) FROM sys.foreign_keys f " +
            "WHERE OBJECT_NAME(f.parent_object_id) IN ('PreparedImages','MetaConnections','PublishApprovals','PublishJobs','PublishAttempts','PublishEvidence','DeliveryLinks','PublishAuditEntries') " +
            "AND f.delete_referential_action = 0 AND f.update_referential_action = 0 ORDER BY f.name");
        Assert.Equal(
            [
                "FK_DeliveryLinks_PreparedImages_PreparedImageId|PreparedImages",
                "FK_DeliveryLinks_PublishApprovals_ApprovalId|PublishApprovals",
                "FK_PublishApprovals_PreparedImages_PreparedImageId|PreparedImages",
                "FK_PublishApprovals_SocialDrafts_DraftId|SocialDrafts",
                "FK_PublishAttempts_PublishJobs_JobId|PublishJobs",
                "FK_PublishAuditEntries_PublishApprovals_ApprovalId|PublishApprovals",
                "FK_PublishAuditEntries_PublishJobs_JobId|PublishJobs",
                "FK_PublishEvidence_PublishApprovals_ApprovalId|PublishApprovals",
                "FK_PublishJobs_PublishApprovals_ApprovalId|PublishApprovals",
            ],
            foreignKeys);
        Assert.Equal(
            0,
            await _db.ScalarAsync<int>(
                "SELECT COUNT(*) FROM sys.foreign_keys WHERE (delete_referential_action <> 0 OR update_referential_action <> 0) AND OBJECT_NAME(parent_object_id) IN ('PreparedImages','MetaConnections','PublishApprovals','PublishJobs','PublishAttempts','PublishEvidence','DeliveryLinks','PublishAuditEntries')"));
    }
    [Fact]
    public async Task Migrate_EvidenceHasNoForeignKeyToPreparedImagesAndJobHasNoForeignKeyToAttemptsAsync()
    {
        Assert.Equal(0, await _db.ScalarAsync<int>("SELECT COUNT(*) FROM sys.foreign_keys WHERE parent_object_id = OBJECT_ID('dbo.PublishEvidence') AND referenced_object_id = OBJECT_ID('dbo.PreparedImages')"));
        Assert.Equal(0, await _db.ScalarAsync<int>("SELECT COUNT(*) FROM sys.foreign_keys WHERE parent_object_id = OBJECT_ID('dbo.PublishJobs') AND referenced_object_id = OBJECT_ID('dbo.PublishAttempts')"));
    }
    [Fact]
    public async Task Migrate_CreatesAllTriggersEnabledOnTheirTablesAsync()
    {
        List<string> triggers = await _db.StringsAsync(
            "SELECT tr.name + '|' + OBJECT_NAME(tr.parent_id) + '|' + CASE WHEN tr.is_instead_of_trigger = 1 THEN 'instead' ELSE 'after' END + '|' + CASE WHEN tr.is_disabled = 1 THEN 'disabled' ELSE 'enabled' END " +
            "FROM sys.triggers tr WHERE tr.parent_class = 1 AND OBJECT_NAME(tr.parent_id) IN ('PreparedImages','MetaConnections','PublishApprovals','PublishJobs','PublishAttempts','PublishEvidence','DeliveryLinks','PublishAuditEntries') ORDER BY tr.name");
        string[] expected =
        [
            "TR_PreparedImages_Guard|PreparedImages|after|enabled",
            "TR_PreparedImages_NoDelete|PreparedImages|instead|enabled",
            "TR_PublishApprovals_Guard|PublishApprovals|after|enabled",
            "TR_PublishApprovals_NoDelete|PublishApprovals|instead|enabled",
            "TR_PublishApprovals_NoInsertApproved|PublishApprovals|after|enabled",
            "TR_PublishAttempts_Guard|PublishAttempts|after|enabled",
            "TR_PublishAttempts_NoDelete|PublishAttempts|instead|enabled",
            "TR_PublishAuditEntries_AppendOnly|PublishAuditEntries|instead|enabled",
            "TR_PublishEvidence_Guard|PublishEvidence|after|enabled",
            "TR_PublishEvidence_NoDelete|PublishEvidence|instead|enabled",
            "TR_PublishJobs_Guard|PublishJobs|after|enabled",
            "TR_PublishJobs_LeaseAttempt|PublishJobs|after|enabled",
            "TR_PublishJobs_NoDelete|PublishJobs|instead|enabled",
        ];
        Assert.Equal(13, NewTriggers.Length);
        Assert.Equal(expected, triggers);
    }
    [Fact]
    public async Task Migrate_TablesWithoutTriggersAreExactlyMetaConnectionsAndDeliveryLinksAsync()
    {
        List<string> withoutTriggers = await _db.StringsAsync(
            "SELECT t.name FROM sys.tables t WHERE t.name IN ('PreparedImages','MetaConnections','PublishApprovals','PublishJobs','PublishAttempts','PublishEvidence','DeliveryLinks','PublishAuditEntries') " +
            "AND NOT EXISTS (SELECT 1 FROM sys.triggers tr WHERE tr.parent_id = t.object_id) ORDER BY t.name");
        Assert.Equal(["DeliveryLinks", "MetaConnections"], withoutTriggers);
    }
}
