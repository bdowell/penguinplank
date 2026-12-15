using IntegrationTests.Persistence;
using Microsoft.Data.SqlClient;
namespace IntegrationTests.Marketing.Publishing;
/// <summary>
/// The immutability and write-once guards compare text byte for byte. SQL Server's own <c>&lt;&gt;</c> ignores trailing spaces
/// and, on columns without a binary collation, ignores case, so the triggers compare <c>CAST(column AS varbinary(max))</c>.
/// Each guarded text column is rewritten with a trailing space (and, where the column has no value-list check that would refuse
/// it first, with a case-only change) for one row and for several rows, and an update that keeps the bytes is accepted.
/// The hash columns are <c>char(64)</c>, so a trailing space cannot be stored in them, and a case change fails their hex check.
/// </summary>
[Collection(SqlServerDatabaseTestGroup.Name)]
public sealed class PublishingExactComparisonTests
{
    private const int ImmutableColumn = 50010;
    private const int IllegalChange = 50011;
    private const int WriteOnce = 50012;
    private static readonly DateTimeOffset s_recorded = PublishingDb.Now.AddMinutes(1);
    private static readonly DateTimeOffset s_updated = PublishingDb.Now.AddMinutes(9);
    private static readonly Dictionary<string, Target> s_targets = BuildTargets();
    private readonly PublishingDb _db;
    public PublishingExactComparisonTests(SqlServerDatabaseFixture fixture)
    {
        _db = new PublishingDb(fixture.ConnectionString);
    }
    public static TheoryData<string> AllColumns()
    {
        TheoryData<string> data = [];
        foreach (string name in s_targets.Keys)
        {
            data.Add(name);
        }
        return data;
    }
    /// <summary>Columns where a trailing space can be stored. A character-class check on AcknowledgedWarningCodes refuses it first.</summary>
    public static TheoryData<string> TrailingSpaceColumns()
    {
        TheoryData<string> data = [];
        foreach (string name in s_targets.Keys.Where(key => key != "PublishApprovals.AcknowledgedWarningCodes"))
        {
            data.Add(name);
        }
        return data;
    }
    /// <summary>Columns without a value-list or hex check: a case-only change reaches the trigger.</summary>
    public static TheoryData<string> CaseSensitiveColumns()
    {
        TheoryData<string> data = [];
        foreach ((string name, Target target) in s_targets)
        {
            if (!target.HasValueCheck)
            {
                data.Add(name);
            }
        }
        return data;
    }
    [Theory]
    [MemberData(nameof(TrailingSpaceColumns))]
    public async Task Update_TrailingSpaceRewrite_IsRefusedAsync(string name)
    {
        Target target = s_targets[name];
        (Guid id, string original) = await CreateAsync(target);
        await AssertRefusedAsync(target, id, original, original + " ");
        await AssertRefusedAsync(target, id, original, original + "  ");
    }
    [Theory]
    [MemberData(nameof(CaseSensitiveColumns))]
    public async Task Update_CaseOnlyRewrite_IsRefusedAsync(string name)
    {
        Target target = s_targets[name];
        (Guid id, string original) = await CreateAsync(target);
        await AssertRefusedAsync(target, id, original, SwapCase(original));
    }
    [Theory]
    [MemberData(nameof(TrailingSpaceColumns))]
    public async Task Update_ManyRowsOneRewrittenWithATrailingSpace_RefusesAllRowsAsync(string name)
    {
        Target target = s_targets[name];
        (Guid first, string firstValue) = await CreateAsync(target);
        (Guid second, string secondValue) = await CreateAsync(target);
        await _db.ExpectErrorAsync(
            target.Error,
            $"UPDATE [{target.Table}] SET [{target.Column}] = CASE WHEN Id = @second THEN @value ELSE [{target.Column}] END, UpdatedAtUtc = @at WHERE Id IN (@first, @second)",
            PublishingDb.Parameter("@value", secondValue + " "),
            new SqlParameter("@first", first),
            new SqlParameter("@second", second),
            new SqlParameter("@at", s_updated));
        Assert.Equal(firstValue, (string)(await _db.ColumnAsync(target.Table, first, target.Column))!);
        Assert.Equal(secondValue, (string)(await _db.ColumnAsync(target.Table, second, target.Column))!);
    }
    [Theory]
    [MemberData(nameof(CaseSensitiveColumns))]
    public async Task Update_ManyRowsOneRewrittenWithADifferentCase_RefusesAllRowsAsync(string name)
    {
        Target target = s_targets[name];
        (Guid first, string firstValue) = await CreateAsync(target);
        (Guid second, string secondValue) = await CreateAsync(target);
        await _db.ExpectErrorAsync(
            target.Error,
            $"UPDATE [{target.Table}] SET [{target.Column}] = CASE WHEN Id = @first THEN @value ELSE [{target.Column}] END, UpdatedAtUtc = @at WHERE Id IN (@first, @second)",
            PublishingDb.Parameter("@value", SwapCase(firstValue)),
            new SqlParameter("@first", first),
            new SqlParameter("@second", second),
            new SqlParameter("@at", s_updated));
        Assert.Equal(firstValue, (string)(await _db.ColumnAsync(target.Table, first, target.Column))!);
        Assert.Equal(secondValue, (string)(await _db.ColumnAsync(target.Table, second, target.Column))!);
    }
    [Theory]
    [MemberData(nameof(AllColumns))]
    public async Task Update_SameBytesForOneOrManyRows_IsAcceptedAsync(string name)
    {
        Target target = s_targets[name];
        (Guid first, string firstValue) = await CreateAsync(target);
        (Guid second, string secondValue) = await CreateAsync(target);
        int one = await _db.ExecuteAsync(
            $"UPDATE [{target.Table}] SET [{target.Column}] = @value, UpdatedAtUtc = @at WHERE Id = @id",
            PublishingDb.Parameter("@value", firstValue),
            new SqlParameter("@id", first),
            new SqlParameter("@at", s_updated));
        int many = await _db.ExecuteAsync(
            $"UPDATE [{target.Table}] SET [{target.Column}] = [{target.Column}], UpdatedAtUtc = @at WHERE Id IN (@first, @second)",
            new SqlParameter("@first", first),
            new SqlParameter("@second", second),
            new SqlParameter("@at", s_updated));
        Assert.Equal(1, one);
        Assert.Equal(2, many);
        Assert.Equal(secondValue, (string)(await _db.ColumnAsync(target.Table, second, target.Column))!);
    }
    private static string SwapCase(string value)
    {
        string upper = value.ToUpperInvariant();
        string swapped = string.Equals(upper, value, StringComparison.Ordinal) ? value.ToLowerInvariant() : upper;
        Assert.NotEqual(value, swapped);
        return swapped;
    }
    private async Task<(Guid Id, string Value)> CreateAsync(Target target)
    {
        string value = target.NextValue();
        return (await target.CreateRowAsync(_db, value), value);
    }
    private static Dictionary<string, Target> BuildTargets()
    {
        Dictionary<string, Target> targets = [];
        void Approval(string column, string baseValue, bool hasValueCheck = false) =>
            targets[$"PublishApprovals.{column}"] = new Target("PublishApprovals", column, ImmutableColumn, hasValueCheck, () => baseValue, async (db, value) =>
                (await db.InsertPendingApprovalAsync("Facebook", column, value)).ApprovalId);
        Approval("Platform", "Facebook", hasValueCheck: true);
        Approval("Caption", "Hello Market");
        Approval("SchedulingZoneId", "America/Los_Angeles");
        Approval("PostIntent", "Announcement", hasValueCheck: true);
        Approval("SourceType", "Batch", hasValueCheck: true);
        Approval("AcknowledgedWarningCodes", "StageChanged");
        Approval("ImageRemediationParameters", "Crop:X=1");
        Approval("InvalidationFingerprint", "FP");
        Approval("FallbackOccurrence", "First", hasValueCheck: true);
        Approval("ImageRemediationKind", "Crop", hasValueCheck: true);
        targets["PublishApprovals.InvalidatedTrigger"] = new Target("PublishApprovals", "InvalidatedTrigger", WriteOnce, true, () => "CaptionEdited", async (db, value) =>
        {
            (Guid approvalId, Guid _, Guid _) = await db.InsertPendingApprovalAsync();
            await db.UpdateAsync("PublishApprovals", approvalId, "State", "Invalidated", "InvalidatedTrigger", value, "StateChangedAtUtc", s_recorded);
            return approvalId;
        });
        targets["PublishAttempts.Destination"] = new Target("PublishAttempts", "Destination", ImmutableColumn, false, () => "page-1", (db, value) =>
            NewAttemptAsync(db, "Destination", value));
        foreach (string column in new[] { "RemoteContainerId", "RemotePostId" })
        {
            targets[$"PublishAttempts.{column}"] = new Target("PublishAttempts", column, WriteOnce, false, () => "Id-Abc-1", (db, value) =>
                NewAttemptAsync(db, "PublishCallStartedAtUtc", PublishingDb.Now, column, value));
        }
        targets["PublishAttempts.DetailRedacted"] = new Target("PublishAttempts", "DetailRedacted", IllegalChange, false, () => "Detail Ok", async (db, value) =>
        {
            Guid attemptId = await NewAttemptAsync(db);
            await db.UpdateAsync("PublishAttempts", attemptId, "PublishCallStartedAtUtc", PublishingDb.Now, "Outcome", "Succeeded", "OutcomeRecordedAtUtc", s_recorded, "CompletedAtUtc", s_recorded, "DetailRedacted", value);
            return attemptId;
        });
        targets["PreparedImages.StorageKey"] = new Target("PreparedImages", "StorageKey", ImmutableColumn, false, () => $"Key-{Guid.NewGuid():N}", (db, value) =>
            db.InsertImageAsync("StorageKey", value));
        targets["PreparedImages.MimeType"] = new Target("PreparedImages", "MimeType", ImmutableColumn, true, () => "image/jpeg", (db, value) =>
            db.InsertImageAsync("MimeType", value));
        targets["PublishEvidence.ImageMimeType"] = new Target("PublishEvidence", "ImageMimeType", ImmutableColumn, true, () => "image/jpeg", (db, value) =>
            NewEvidenceAsync(db, "ImageMimeType", value));
        targets["PublishEvidence.RemotePublicationId"] = new Target("PublishEvidence", "RemotePublicationId", WriteOnce, false, () => "Pub-Abc-1", (db, value) =>
            NewEvidenceAsync(db, "RemotePublicationId", value, "PublishedAtUtc", s_recorded));
        return targets;
    }
    private static async Task<Guid> NewAttemptAsync(PublishingDb db, params object?[] overrides)
    {
        (Guid approvalId, Guid _, Guid _) = await db.InsertPendingApprovalAsync();
        Guid jobId = await db.InsertJobAsync(approvalId);
        return await db.InsertAttemptAsync(jobId, overrides);
    }
    private static async Task<Guid> NewEvidenceAsync(PublishingDb db, params object?[] overrides)
    {
        (Guid approvalId, Guid _, Guid _) = await db.InsertPendingApprovalAsync();
        return await db.InsertEvidenceAsync(approvalId, overrides);
    }
    private sealed record Target(string Table, string Column, int Error, bool HasValueCheck, Func<string> NextValue, Func<PublishingDb, string, Task<Guid>> CreateRowAsync);
    private async Task AssertRefusedAsync(Target target, Guid id, string original, string rewritten)
    {
        await _db.ExpectErrorAsync(
            target.Error,
            $"UPDATE [{target.Table}] SET [{target.Column}] = @value WHERE Id = @id",
            PublishingDb.Parameter("@value", rewritten),
            new SqlParameter("@id", id));
        Assert.Equal(original, (string)(await _db.ColumnAsync(target.Table, id, target.Column))!);
    }
}
