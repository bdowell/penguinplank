using IntegrationTests.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using PenguinPlank.Application.Marketing.Publishing;
using PenguinPlank.Domain.Marketing;
using PenguinPlank.Domain.Marketing.Publishing;
using PenguinPlank.Infrastructure.Marketing.Publishing;
using PenguinPlank.Infrastructure.Persistence;
namespace IntegrationTests.Marketing.Publishing;
/// <summary>
/// EF Core round trips on every publishing table. They prove that the trigger declarations and
/// <c>UseSqlOutputClause(false)</c> make EF inserts and updates work on trigger-bearing tables (no SQL Server error 334)
/// and that the row version is still read back.
/// </summary>
[Collection(SqlServerDatabaseTestGroup.Name)]
public sealed class PublishingEfTests
{
    private static readonly DateTimeOffset s_now = PublishingDb.Now;
    private readonly PublishingDb _db;
    public PublishingEfTests(SqlServerDatabaseFixture fixture)
    {
        _db = new PublishingDb(fixture.ConnectionString);
    }
    [Fact]
    public async Task SaveChangesAsync_InsertsAndUpdatesOnEveryTable_SucceedAndReadBackTheRowVersionAsync()
    {
        Guid draftId = await _db.InsertDraftAsync();
        await using PenguinPlankDbContext context = _db.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync();
        StoredPreparedImage image = NewImage();
        context.Set<StoredPreparedImage>().Add(image);
        await context.SaveChangesAsync();
        StoredPublishApproval approval = NewApproval(draftId, image.Id);
        context.Set<StoredPublishApproval>().Add(approval);
        await context.SaveChangesAsync();
        Assert.NotEmpty(approval.RowVersion);
        // D3 through EF: job and evidence first, then the approval becomes Approved.
        StoredPublishJob job = NewJob(approval.Id);
        StoredPublishEvidence evidence = NewEvidence(approval.Id);
        context.Set<StoredPublishJob>().Add(job);
        context.Set<StoredPublishEvidence>().Add(evidence);
        await context.SaveChangesAsync();
        Assert.NotEmpty(job.RowVersion);
        byte[] approvalVersion = approval.RowVersion.ToArray();
        approval.State = ApprovalState.Approved;
        approval.ApprovedAtUtc = s_now;
        approval.UpdatedAtUtc = s_now;
        await context.SaveChangesAsync();
        Assert.NotEqual(approvalVersion, approval.RowVersion);
        // A claim inserts its attempt first and then updates the job row (the lease trigger needs the attempt to exist).
        StoredPublishAttempt attempt = NewAttempt(job.Id, 1, 1, "page-1");
        context.Set<StoredPublishAttempt>().Add(attempt);
        await context.SaveChangesAsync();
        Assert.NotEmpty(attempt.RowVersion);
        byte[] jobVersion = job.RowVersion.ToArray();
        job.Status = PublishStatus.Preparing;
        job.FencingToken = 1;
        job.CurrentAttemptId = attempt.Id;
        job.ClaimedAtUtc = s_now;
        job.LeaseExpiresAtUtc = s_now.AddMinutes(5);
        await context.SaveChangesAsync();
        Assert.NotEqual(jobVersion, job.RowVersion);
        byte[] attemptVersion = attempt.RowVersion.ToArray();
        attempt.PublishCallStartedAtUtc = s_now;
        await context.SaveChangesAsync();
        attempt.Outcome = AttemptOutcome.Succeeded;
        attempt.OutcomeRecordedAtUtc = s_now.AddMinutes(1);
        attempt.CompletedAtUtc = s_now.AddMinutes(1);
        attempt.RemotePostId = "post-1";
        await context.SaveChangesAsync();
        Assert.NotEqual(attemptVersion, attempt.RowVersion);
        job.Status = PublishStatus.Published;
        job.RemotePostId = "post-1";
        job.ClaimedAtUtc = null;
        job.LeaseExpiresAtUtc = null;
        job.TerminalAtUtc = s_now.AddMinutes(1);
        await context.SaveChangesAsync();
        evidence.RemotePublicationId = "pub-1";
        evidence.PublishedAtUtc = s_now.AddMinutes(1);
        await context.SaveChangesAsync();
        image.PurgedAtUtc = s_now.AddDays(30);
        await context.SaveChangesAsync();
        context.Set<StoredPublishAuditEntry>().Add(new StoredPublishAuditEntry
        {
            Id = Guid.NewGuid(),
            OccurredAtUtc = s_now,
            ActorType = PublishAuditActorType.System,
            EventType = "ApprovalCreated",
            ApprovalId = approval.Id,
            JobId = job.Id,
            DetailRedacted = "detail",
            CreatedAtUtc = s_now,
            UpdatedAtUtc = s_now,
        });
        await context.SaveChangesAsync();
        await transaction.CommitAsync();
        await using PenguinPlankDbContext verify = _db.CreateContext();
        StoredPublishJob stored = await verify.Set<StoredPublishJob>().SingleAsync(row => row.Id == job.Id);
        Assert.Equal((PublishStatus.Published, 1L, attempt.Id), (stored.Status, stored.FencingToken, stored.CurrentAttemptId));
        Assert.Equal("Published", (string)(await _db.ColumnAsync("PublishJobs", job.Id, "Status"))!);
        Assert.Equal("Approved", (string)(await _db.ColumnAsync("PublishApprovals", approval.Id, "State"))!);
    }
    [Fact]
    public async Task SaveChangesAsync_TablesWithoutTriggers_InsertAndUpdateSucceedAsync()
    {
        (Guid approvalId, Guid _, Guid imageId) = await _db.InsertPendingApprovalAsync();
        await using PenguinPlankDbContext context = _db.CreateContext();
        StoredDeliveryLink link = new()
        {
            Id = Guid.NewGuid(),
            PreparedImageId = imageId,
            ApprovalId = approvalId,
            TokenHash = [.. Guid.NewGuid().ToByteArray(), .. Guid.NewGuid().ToByteArray()],
            IssuedAtUtc = s_now,
            ExpiresAtUtc = s_now.AddHours(1),
            CreatedAtUtc = s_now,
            UpdatedAtUtc = s_now,
        };
        StoredMetaConnection connection = new()
        {
            Id = Guid.NewGuid(),
            Route = MetaRoute.FacebookLogin,
            FacebookState = ConnectionState.Active,
            InstagramState = ConnectionState.NotConnected,
            GrantedScopes = "pages_manage_posts",
            IssuedAtUtc = s_now,
            CreatedAtUtc = s_now,
            UpdatedAtUtc = s_now,
        };
        context.Set<StoredDeliveryLink>().Add(link);
        context.Set<StoredMetaConnection>().Add(connection);
        await context.SaveChangesAsync();
        Assert.NotEmpty(connection.RowVersion);
        link.ServeCount = 1;
        connection.InstagramAccountType = MetaInstagramAccountType.Business;
        await context.SaveChangesAsync();
        Assert.Equal("Unknown", (string)(await _db.ColumnAsync("MetaConnections", connection.Id, "VisibilityStatus"))!);
        Assert.Equal("Business", (string)(await _db.ColumnAsync("MetaConnections", connection.Id, "InstagramAccountType"))!);
    }
    [Theory]
    [InlineData(typeof(StoredPublishApproval), "PublishApprovals", 3)]
    [InlineData(typeof(StoredPublishJob), "PublishJobs", 3)]
    [InlineData(typeof(StoredPublishAttempt), "PublishAttempts", 2)]
    [InlineData(typeof(StoredPreparedImage), "PreparedImages", 2)]
    [InlineData(typeof(StoredPublishEvidence), "PublishEvidence", 2)]
    [InlineData(typeof(StoredPublishAuditEntry), "PublishAuditEntries", 1)]
    public void Model_TriggerBearingTables_DeclareEveryTriggerAndDoNotUseTheSqlOutputClause(Type entityType, string table, int triggerCount)
    {
        using PenguinPlankDbContext context = _db.CreateContext();
        IEntityType type = context.Model.FindEntityType(entityType)!;
        Assert.Equal(table, type.GetTableName());
        Assert.Equal(triggerCount, type.GetDeclaredTriggers().Count());
        Assert.False(type.IsSqlOutputClauseUsed(StoreObjectIdentifier.Table(table)));
    }
    [Theory]
    [InlineData(typeof(StoredMetaConnection), "MetaConnections")]
    [InlineData(typeof(StoredDeliveryLink), "DeliveryLinks")]
    public void Model_TablesWithoutTriggers_KeepTheDefaultOutputClause(Type entityType, string table)
    {
        using PenguinPlankDbContext context = _db.CreateContext();
        IEntityType type = context.Model.FindEntityType(entityType)!;
        Assert.Empty(type.GetDeclaredTriggers());
        Assert.True(type.IsSqlOutputClauseUsed(StoreObjectIdentifier.Table(table)));
    }
    [Fact]
    public async Task SaveChangesAsync_ApprovalInsertedAsApproved_ThrowsDbUpdateExceptionWithTheTriggerNumberAndTheContextRecoversAsync()
    {
        Guid draftId = await _db.InsertDraftAsync();
        Guid imageId = await _db.InsertImageAsync();
        await using PenguinPlankDbContext context = _db.CreateContext();
        StoredPublishApproval approval = NewApproval(draftId, imageId);
        approval.State = ApprovalState.Approved;
        approval.ApprovedAtUtc = s_now;
        context.Set<StoredPublishApproval>().Add(approval);
        DbUpdateException exception = await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());
        SqlException sqlException = Assert.IsType<SqlException>(exception.InnerException);
        Assert.Contains(sqlException.Errors.Cast<SqlError>(), error => error.Number == 50013);
        Assert.Equal(0, await _db.CountAsync("PublishApprovals", approval.Id));
        await using PenguinPlankDbContext next = _db.CreateContext();
        Assert.Equal(0, await next.Set<StoredPublishApproval>().CountAsync(row => row.Id == approval.Id));
    }
    [Fact]
    public async Task SaveChangesAsync_ConflictingUpdateOfAnApproval_ThrowsConcurrencyExceptionAsync()
    {
        (Guid approvalId, Guid _, Guid _) = await _db.InsertPendingApprovalAsync();
        await using PenguinPlankDbContext first = _db.CreateContext();
        await using PenguinPlankDbContext second = _db.CreateContext();
        StoredPublishApproval firstCopy = await first.Set<StoredPublishApproval>().SingleAsync(row => row.Id == approvalId);
        StoredPublishApproval secondCopy = await second.Set<StoredPublishApproval>().SingleAsync(row => row.Id == approvalId);
        firstCopy.StateChangedAtUtc = s_now.AddMinutes(1);
        secondCopy.StateChangedAtUtc = s_now.AddMinutes(2);
        await first.SaveChangesAsync();
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => second.SaveChangesAsync());
    }
    [Fact]
    public async Task Query_AttemptHistoryByDestination_DoesNotMergeDestinationsThatDifferOnlyByCaseAsync()
    {
        (Guid approvalId, Guid _, Guid _) = await _db.InsertPendingApprovalAsync();
        Guid jobId = await _db.InsertJobAsync(approvalId);
        await using PenguinPlankDbContext context = _db.CreateContext();
        context.Set<StoredPublishAttempt>().Add(NewAttempt(jobId, 1, 1, "dest-A"));
        context.Set<StoredPublishAttempt>().Add(NewAttempt(jobId, 2, 2, "DEST-A"));
        await context.SaveChangesAsync();
        List<StoredPublishAttempt> lower = await context.Set<StoredPublishAttempt>().Where(row => row.JobId == jobId && row.Destination == "dest-A").ToListAsync();
        List<StoredPublishAttempt> upper = await context.Set<StoredPublishAttempt>().Where(row => row.JobId == jobId && row.Destination == "DEST-A").ToListAsync();
        Assert.Equal(("dest-A", "DEST-A"), (Assert.Single(lower).Destination, Assert.Single(upper).Destination));
    }
    private static StoredPreparedImage NewImage() => new()
    {
        Id = Guid.NewGuid(),
        StorageKey = $"key-{Guid.NewGuid():N}",
        MimeType = "image/jpeg",
        SizeBytes = 1000,
        Width = 1080,
        Height = 1080,
        Sha256 = PublishingDb.Hash('a'),
        SourcePhotoId = Guid.NewGuid(),
        CreatedAtUtc = s_now,
        UpdatedAtUtc = s_now,
    };
    private static StoredPublishApproval NewApproval(Guid draftId, Guid imageId) => new()
    {
        Id = Guid.NewGuid(),
        DraftId = draftId,
        Platform = PublishingPlatform.Instagram,
        State = ApprovalState.Pending,
        Caption = "Caption",
        PreparedImageId = imageId,
        PreparedImageSha256 = PublishingDb.Hash('a'),
        PlannedAtUtc = s_now.AddDays(1),
        PlannedLocalDateTime = new DateTime(2026, 12, 16, 4, 0, 0, DateTimeKind.Unspecified),
        SchedulingZoneId = "America/Los_Angeles",
        PostIntent = PostIntent.Announcement,
        ImageRemediationParameters = string.Empty,
        ImageConfirmedAtUtc = s_now,
        SourceType = SocialSourceType.Event,
        SourceId = Guid.NewGuid(),
        AcknowledgedWarningCodes = string.Empty,
        ContentHash = PublishingDb.Hash('b'),
        InvalidationFingerprint = "{}",
        CreatedBy = Guid.NewGuid(),
        StateChangedAtUtc = s_now,
        CreatedAtUtc = s_now,
        UpdatedAtUtc = s_now,
    };
    private static StoredPublishJob NewJob(Guid approvalId) => new()
    {
        Id = Guid.NewGuid(),
        ApprovalId = approvalId,
        Status = PublishStatus.Scheduled,
        NextAttemptAtUtc = s_now,
        CreatedAtUtc = s_now,
        UpdatedAtUtc = s_now,
    };
    private static StoredPublishEvidence NewEvidence(Guid approvalId) => new()
    {
        Id = Guid.NewGuid(),
        ApprovalId = approvalId,
        ImageSha256 = PublishingDb.Hash('a'),
        ImageWidth = 1080,
        ImageHeight = 1080,
        ImageSizeBytes = 1000,
        ImageMimeType = "image/jpeg",
        ApprovedContentHash = PublishingDb.Hash('b'),
        CreatedAtUtc = s_now,
        UpdatedAtUtc = s_now,
    };
    private static StoredPublishAttempt NewAttempt(Guid jobId, int number, long token, string destination) => new()
    {
        Id = Guid.NewGuid(),
        JobId = jobId,
        Destination = destination,
        AttemptNumber = number,
        FencingToken = token,
        StartedAtUtc = s_now,
        Outcome = AttemptOutcome.Pending,
        CreatedAtUtc = s_now,
        UpdatedAtUtc = s_now,
    };
}
