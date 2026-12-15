using Microsoft.Data.SqlClient;
namespace IntegrationTests.Marketing.Publishing;

public sealed partial class PublishingSchemaTests
{
    private const int CheckOrForeignKeyViolation = 547;
    private const int UniqueIndexViolation = 2601;
    public static TheoryData<string, string, object?[]> InvalidRows() => new()
    {
        { "PreparedImages", "CK_PreparedImages_MimeType", new object?[] { "MimeType", "image/png" } },
        { "PreparedImages", "CK_PreparedImages_MimeType", new object?[] { "MimeType", "IMAGE/JPEG" } },
        { "PreparedImages", "CK_PreparedImages_SizeBytes", new object?[] { "SizeBytes", 0L } },
        { "PreparedImages", "CK_PreparedImages_Width", new object?[] { "Width", 0 } },
        { "PreparedImages", "CK_PreparedImages_Height", new object?[] { "Height", -1 } },
        { "PreparedImages", "CK_PreparedImages_Sha256", new object?[] { "Sha256", new string('A', 64) } },
        { "PreparedImages", "CK_PreparedImages_Sha256", new object?[] { "Sha256", new string('a', 63) } },
        { "PreparedImages", "CK_PreparedImages_Sha256", new object?[] { "Sha256", new string('g', 64) } },
        { "PublishApprovals", "CK_PublishApprovals_State|CK_PublishApprovals_ApprovedAtMatchesState", new object?[] { "State", "pending" } },
        { "PublishApprovals", "CK_PublishApprovals_Platform", new object?[] { "Platform", "Twitter" } },
        { "PublishApprovals", "CK_PublishApprovals_ContentHash", new object?[] { "ContentHash", new string('b', 62) } },
        { "PublishApprovals", "CK_PublishApprovals_PreparedImageSha256", new object?[] { "PreparedImageSha256", new string('B', 64) } },
        { "PublishApprovals", "CK_PublishApprovals_AcknowledgedWarningCodes", new object?[] { "AcknowledgedWarningCodes", "StageChanged;Drop" } },
        { "PublishApprovals", "CK_PublishApprovals_ApprovedAtMatchesState", new object?[] { "ApprovedAtUtc", PublishingDb.Now } },
        { "PublishApprovals", "CK_PublishApprovals_InvalidatedTriggerMatchesState", new object?[] { "InvalidatedTrigger", "CaptionEdited" } },
        { "PublishJobs", "CK_PublishJobs_Status", new object?[] { "Status", "Running" } },
        { "PublishJobs", "CK_PublishJobs_FencingToken", new object?[] { "FencingToken", -1L } },
        { "PublishJobs", "CK_PublishJobs_AttemptRequiresToken", new object?[] { "CurrentAttemptId", "{NEW}" } },
        { "PublishJobs", "CK_PublishJobs_AttemptRequiresToken", new object?[] { "CurrentAttemptId", "{EMPTY}", "FencingToken", 1L } },
        { "PublishJobs", "CK_PublishJobs_HoldReasonMatchesStatus", new object?[] { "Status", "Held" } },
        { "PublishJobs", "CK_PublishJobs_HoldReasonMatchesStatus", new object?[] { "HoldReason", "MissedPost" } },
        { "PublishJobs", "CK_PublishJobs_LeasePair", new object?[] { "ClaimedAtUtc", PublishingDb.Now } },
        { "PublishJobs", "CK_PublishJobs_PublishedHasRemoteReference", new object?[] { "Status", "Published", "TerminalAtUtc", PublishingDb.Now } },
        { "PublishJobs", "CK_PublishJobs_TerminalAtMatchesStatus", new object?[] { "TerminalAtUtc", PublishingDb.Now } },
        { "PublishJobs", "CK_PublishJobs_FailedAtMatchesStatus", new object?[] { "FailedAtUtc", PublishingDb.Now } },
        { "PublishAttempts", "CK_PublishAttempts_Outcome", new object?[] { "Outcome", "Done" } },
        { "PublishAttempts", "CK_PublishAttempts_AttemptNumber", new object?[] { "AttemptNumber", 0 } },
        { "PublishAttempts", "CK_PublishAttempts_FencingToken", new object?[] { "FencingToken", 0L } },
        { "PublishAttempts", "CK_PublishAttempts_DestinationNotBlank", new object?[] { "Destination", "   " } },
        { "PublishAttempts", "CK_PublishAttempts_OutcomeRecordedMatchesOutcome", new object?[] { "Outcome", "Succeeded" } },
        { "PublishAttempts", "CK_PublishAttempts_CompletedMatchesRecorded", new object?[] { "CompletedAtUtc", PublishingDb.Now } },
        { "PublishAttempts", "CK_PublishAttempts_UncertainAfterSendHasCallStart", new object?[] { "Outcome", "TimeoutAfterSend", "OutcomeRecordedAtUtc", PublishingDb.Now, "CompletedAtUtc", PublishingDb.Now } },
        { "PublishEvidence", "CK_PublishEvidence_ImageMimeType", new object?[] { "ImageMimeType", "image/webp" } },
        { "PublishEvidence", "CK_PublishEvidence_ImageSha256", new object?[] { "ImageSha256", new string('a', 63) } },
        { "PublishEvidence", "CK_PublishEvidence_ApprovedContentHash", new object?[] { "ApprovedContentHash", new string('Z', 64) } },
        { "PublishEvidence", "CK_PublishEvidence_ImageWidth", new object?[] { "ImageWidth", 0 } },
        { "PublishEvidence", "CK_PublishEvidence_ImageHeight", new object?[] { "ImageHeight", 0 } },
        { "PublishEvidence", "CK_PublishEvidence_ImageSizeBytes", new object?[] { "ImageSizeBytes", 0L } },
        { "PublishEvidence", "CK_PublishEvidence_PublicationPair", new object?[] { "RemotePublicationId", "post-1" } },
        { "DeliveryLinks", "CK_DeliveryLinks_ExpiresAfterIssued", new object?[] { "ExpiresAtUtc", PublishingDb.Now } },
        { "DeliveryLinks", "CK_DeliveryLinks_ServeCount", new object?[] { "ServeCount", -1 } },
        { "DeliveryLinks", "CK_DeliveryLinks_RevokedNotBeforeIssued", new object?[] { "RevokedAtUtc", PublishingDb.Now.AddMinutes(-1) } },
        { "PublishAuditEntries", "CK_PublishAuditEntries_ActorType", new object?[] { "ActorType", "Robot" } },
        { "PublishAuditEntries", "CK_PublishAuditEntries_OwnerHasActor", new object?[] { "ActorType", "Owner" } },
        { "PublishAuditEntries", "CK_PublishAuditEntries_EventTypeNotBlank", new object?[] { "EventType", "  " } },
        { "MetaConnections", "CK_MetaConnections_Route", new object?[] { "Route", "Password" } },
        { "MetaConnections", "CK_MetaConnections_FacebookState", new object?[] { "FacebookState", "Broken" } },
        { "MetaConnections", "CK_MetaConnections_GrantedScopes", new object?[] { "GrantedScopes", "pages_manage_posts EAAB=token" } },
        { "MetaConnections", "CK_MetaConnections_TokenLastFour", new object?[] { "TokenLastFour", "abc" } },
        { "MetaConnections", "CK_MetaConnections_CiphertextOnlyWhenCurrent", new object?[] { "UserTokenCiphertext", new byte[] { 1 } } },
        { "MetaConnections", "CK_MetaConnections_CiphertextNotEmpty", new object?[] { "IsCurrent", true, "UserTokenCiphertext", Array.Empty<byte>() } },
        { "MetaConnections", "CK_MetaConnections_NotConnectedHasNoCiphertext", new object?[] { "IsCurrent", true, "FacebookState", "NotConnected", "InstagramState", "NotConnected", "UserTokenCiphertext", new byte[] { 1 } } },
    };
    [Theory]
    [MemberData(nameof(InvalidRows))]
    public async Task Insert_InvalidValues_ViolateTheNamedCheckConstraintAsync(string table, string constraint, object?[] overrides)
    {
        Dictionary<string, object?> row = await BuildRowAsync(table, overrides);
        SqlException exception = await Assert.ThrowsAsync<SqlException>(() => _db.InsertAsync(table, row));
        Assert.Contains(exception.Errors.Cast<SqlError>(), error => error.Number == CheckOrForeignKeyViolation && constraint.Split('|').Any(name => error.Message.Contains(name, StringComparison.Ordinal)));
    }
    [Fact]
    public async Task Insert_ValidRowsOfEveryTable_AreAcceptedAsync()
    {
        (Guid approvalId, Guid _, Guid imageId) = await _db.InsertPendingApprovalAsync();
        Guid jobId = await _db.InsertJobAsync(approvalId);
        await _db.InsertAttemptAsync(jobId);
        await _db.InsertEvidenceAsync(approvalId);
        await _db.InsertAsync("DeliveryLinks", PublishingDb.DeliveryLinkRow(imageId, approvalId));
        await _db.InsertAsync("PublishAuditEntries", PublishingDb.AuditRow(approvalId, jobId));
        Dictionary<string, object?> connection = PublishingDb.MetaConnectionRow();
        await _db.InsertAsync("MetaConnections", connection);
        Assert.Equal(1, await _db.CountAsync("MetaConnections", (Guid)connection["Id"]!));
    }
    [Fact]
    public async Task Insert_SecondLiveApprovalForSameDraftAndPlatform_ViolatesTheLiveIndexAsync()
    {
        (Guid _, Guid draftId, Guid imageId) = await _db.InsertPendingApprovalAsync("Facebook");
        SqlException exception = await Assert.ThrowsAsync<SqlException>(() => _db.InsertAsync("PublishApprovals", PublishingDb.ApprovalRow(draftId, imageId, platform: "Facebook")));
        Assert.Contains(exception.Errors.Cast<SqlError>(), error => error.Number == UniqueIndexViolation && error.Message.Contains("UX_PublishApprovals_Live", StringComparison.Ordinal));
        await _db.InsertAsync("PublishApprovals", PublishingDb.ApprovalRow(draftId, imageId, platform: "Instagram"));
    }
    [Theory]
    [InlineData("Invalidated", "CaptionEdited")]
    [InlineData("Withdrawn", null)]
    public async Task Insert_NewApprovalAfterTheFirstIsInvalidatedOrWithdrawn_IsAcceptedAsync(string endState, string? trigger)
    {
        (Guid approvalId, Guid draftId, Guid imageId) = await _db.InsertPendingApprovalAsync("Facebook");
        await _db.UpdateAsync("PublishApprovals", approvalId, "State", endState, "InvalidatedTrigger", trigger, "StateChangedAtUtc", PublishingDb.Now.AddMinutes(1));
        Dictionary<string, object?> replacement = PublishingDb.ApprovalRow(draftId, imageId, platform: "Facebook");
        await _db.InsertAsync("PublishApprovals", replacement);
        Assert.Equal(1, await _db.CountAsync("PublishApprovals", (Guid)replacement["Id"]!));
    }
    [Fact]
    public async Task Insert_SecondJobForTheSameApproval_ViolatesTheUniqueIndexAsync()
    {
        (Guid approvalId, Guid _, Guid _) = await _db.InsertPendingApprovalAsync();
        await _db.InsertJobAsync(approvalId);
        SqlException exception = await Assert.ThrowsAsync<SqlException>(() => _db.InsertJobAsync(approvalId));
        Assert.Contains(exception.Errors.Cast<SqlError>(), error => error.Number == UniqueIndexViolation && error.Message.Contains("UX_PublishJobs_ApprovalId", StringComparison.Ordinal));
    }
    [Fact]
    public async Task Insert_SecondEvidenceForTheSameApproval_ViolatesTheUniqueIndexAsync()
    {
        (Guid approvalId, Guid _, Guid _) = await _db.InsertPendingApprovalAsync();
        await _db.InsertEvidenceAsync(approvalId);
        SqlException exception = await Assert.ThrowsAsync<SqlException>(() => _db.InsertEvidenceAsync(approvalId));
        Assert.Contains(exception.Errors.Cast<SqlError>(), error => error.Number == UniqueIndexViolation && error.Message.Contains("UX_PublishEvidence_ApprovalId", StringComparison.Ordinal));
    }
    [Fact]
    public async Task Insert_DuplicateAttemptNumberOrFencingTokenForOneJob_ViolatesTheUniqueIndexesAsync()
    {
        (Guid approvalId, Guid _, Guid _) = await _db.InsertPendingApprovalAsync();
        Guid jobId = await _db.InsertJobAsync(approvalId);
        await _db.InsertAttemptAsync(jobId, "AttemptNumber", 1, "FencingToken", 1L);
        SqlException sameNumber = await Assert.ThrowsAsync<SqlException>(() => _db.InsertAttemptAsync(jobId, "AttemptNumber", 1, "FencingToken", 2L));
        SqlException sameToken = await Assert.ThrowsAsync<SqlException>(() => _db.InsertAttemptAsync(jobId, "AttemptNumber", 2, "FencingToken", 1L));
        Assert.Contains(sameNumber.Errors.Cast<SqlError>(), error => error.Message.Contains("UX_PublishAttempts_JobId_AttemptNumber", StringComparison.Ordinal));
        Assert.Contains(sameToken.Errors.Cast<SqlError>(), error => error.Message.Contains("UX_PublishAttempts_JobId_FencingToken", StringComparison.Ordinal));
        await _db.InsertAttemptAsync(jobId, "AttemptNumber", 2, "FencingToken", 2L);
    }
    [Fact]
    public async Task Insert_DuplicateStorageKeyOrTokenHash_ViolatesTheUniqueIndexesAsync()
    {
        await _db.InsertImageAsync("StorageKey", "dup-key-ordinal");
        await Assert.ThrowsAsync<SqlException>(() => _db.InsertImageAsync("StorageKey", "dup-key-ordinal"));
        await _db.InsertImageAsync("StorageKey", "DUP-KEY-ORDINAL");
        (Guid approvalId, Guid _, Guid imageForLink) = await _db.InsertPendingApprovalAsync();
        Dictionary<string, object?> link = PublishingDb.DeliveryLinkRow(imageForLink, approvalId);
        await _db.InsertAsync("DeliveryLinks", link);
        Dictionary<string, object?> duplicate = PublishingDb.With(PublishingDb.DeliveryLinkRow(imageForLink, approvalId), "TokenHash", link["TokenHash"]);
        await Assert.ThrowsAsync<SqlException>(() => _db.InsertAsync("DeliveryLinks", duplicate));
    }
    [Fact]
    public async Task Insert_SecondCurrentMetaConnection_ViolatesTheFilteredUniqueIndexAsync()
    {
        Dictionary<string, object?> first = PublishingDb.MetaConnectionRow(isCurrent: true);
        Dictionary<string, object?> second = PublishingDb.MetaConnectionRow(isCurrent: true);
        await _db.ExecuteAsync("DELETE FROM MetaConnections WHERE IsCurrent = 1");
        try
        {
            await _db.InsertAsync("MetaConnections", first);
            SqlException exception = await Assert.ThrowsAsync<SqlException>(() => _db.InsertAsync("MetaConnections", second));
            Assert.Contains(exception.Errors.Cast<SqlError>(), error => error.Message.Contains("UX_MetaConnections_Current", StringComparison.Ordinal));
            await _db.InsertAsync("MetaConnections", PublishingDb.MetaConnectionRow(isCurrent: false));
        }
        finally
        {
            await _db.ExecuteAsync("DELETE FROM MetaConnections WHERE IsCurrent = 1");
        }
    }
    [Fact]
    public async Task Insert_DestinationsDifferingOnlyByCase_AreDistinctAndHistoryQueriesDoNotMergeThemAsync()
    {
        (Guid approvalId, Guid _, Guid _) = await _db.InsertPendingApprovalAsync();
        Guid jobId = await _db.InsertJobAsync(approvalId);
        await _db.InsertAttemptAsync(jobId, "AttemptNumber", 1, "FencingToken", 1L, "Destination", "dest-A");
        await _db.InsertAttemptAsync(jobId, "AttemptNumber", 2, "FencingToken", 2L, "Destination", "DEST-A");
        int lower = await _db.ScalarAsync<int>("SELECT COUNT(*) FROM PublishAttempts WHERE JobId = @job AND Destination = @destination", new SqlParameter("@job", jobId), new SqlParameter("@destination", "dest-A"));
        int upper = await _db.ScalarAsync<int>("SELECT COUNT(*) FROM PublishAttempts WHERE JobId = @job AND Destination = @destination", new SqlParameter("@job", jobId), new SqlParameter("@destination", "DEST-A"));
        int distinct = await _db.ScalarAsync<int>("SELECT COUNT(DISTINCT Destination) FROM PublishAttempts WHERE JobId = @job", new SqlParameter("@job", jobId));
        Assert.Equal((1, 1, 2), (lower, upper, distinct));
    }
    private async Task<Dictionary<string, object?>> BuildRowAsync(string table, object?[] overrides)
    {
        object?[] resolved = [.. overrides.Select(value => value switch { "{NEW}" => Guid.NewGuid(), "{EMPTY}" => Guid.Empty, _ => value })];
        switch (table)
        {
            case "PreparedImages":
                return PublishingDb.With(PublishingDb.ImageRow(), resolved);
            case "MetaConnections":
                return PublishingDb.With(PublishingDb.MetaConnectionRow(), resolved);
            default:
                break;
        }
        (Guid approvalId, Guid _, Guid imageId) = await _db.InsertPendingApprovalAsync();
        switch (table)
        {
            case "PublishApprovals":
                return PublishingDb.With(PublishingDb.ApprovalRow(await _db.InsertDraftAsync(), imageId), resolved);
            case "PublishJobs":
                return PublishingDb.With(PublishingDb.JobRow(approvalId), resolved);
            case "PublishAttempts":
                return PublishingDb.With(PublishingDb.AttemptRow(await _db.InsertJobAsync(approvalId)), resolved);
            case "PublishEvidence":
                return PublishingDb.With(PublishingDb.EvidenceRow(approvalId), resolved);
            case "DeliveryLinks":
                return PublishingDb.With(PublishingDb.DeliveryLinkRow(imageId, approvalId), resolved);
            case "PublishAuditEntries":
                return PublishingDb.With(PublishingDb.AuditRow(approvalId), resolved);
            default:
                throw new ArgumentOutOfRangeException(nameof(table), table, "Unknown table.");
        }
    }
}
