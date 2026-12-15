using PenguinPlank.Application.Marketing.Publishing;
using PenguinPlank.Domain.Common;

namespace UnitTests.Marketing.Publishing.Contracts;

/// <summary>The behavior every <see cref="IPublishAuditLog"/> must have: append-only, redacted, time-ordered reads.</summary>
public abstract class PublishAuditLogContractTests
{
    private static readonly DateTimeOffset s_now = PublishingTestData.Now;

    protected abstract IPublishingStoreHarness CreateHarness();

    [Fact]
    public async Task AppendAsync_EntriesOutOfOrder_AreReadBackInTimeOrderPerApprovalAndJobAsync()
    {
        IPublishingStoreHarness harness = CreateHarness();
        Guid approvalId = Guid.NewGuid();
        Guid jobId = Guid.NewGuid();
        PublishAuditEntry late = Entry(approvalId, jobId, s_now.AddMinutes(5), "Published");
        PublishAuditEntry early = Entry(approvalId, jobId, s_now, "Approved");
        PublishAuditEntry other = Entry(Guid.NewGuid(), Guid.NewGuid(), s_now, "Other");

        foreach (PublishAuditEntry entry in new[] { late, early, other })
        {
            Assert.True((await harness.Audit.AppendAsync(entry, CancellationToken.None)).IsSuccess);
        }

        IReadOnlyList<PublishAuditEntry> byApproval = await harness.Audit.ListForApprovalAsync(approvalId, CancellationToken.None);
        IReadOnlyList<PublishAuditEntry> byJob = await harness.Audit.ListForJobAsync(jobId, CancellationToken.None);
        Assert.Equal(["Approved", "Published"], byApproval.Select(entry => entry.EventType));
        Assert.Equal(["Approved", "Published"], byJob.Select(entry => entry.EventType));
    }

    [Fact]
    public async Task AppendAsync_DuplicateEntryId_IsRefusedAndTheStoredEntryIsUnchangedAsync()
    {
        IPublishingStoreHarness harness = CreateHarness();
        Guid approvalId = Guid.NewGuid();
        PublishAuditEntry original = Entry(approvalId, null, s_now, "Approved");
        Assert.True((await harness.Audit.AppendAsync(original, CancellationToken.None)).IsSuccess);

        Result duplicate = await harness.Audit.AppendAsync(
            new PublishAuditEntry(original.EntryId, s_now, PublishAuditActorType.System, null, "Changed", approvalId, null, "different"),
            CancellationToken.None);

        Assert.True(duplicate.IsFailure);
        PublishAuditEntry stored = Assert.Single(await harness.Audit.ListForApprovalAsync(approvalId, CancellationToken.None));
        Assert.Equal("Approved", stored.EventType);
    }

    [Fact]
    public async Task AppendAsync_DetailContainingASecret_IsStoredRedactedAsync()
    {
        IPublishingStoreHarness harness = CreateHarness();
        Guid approvalId = Guid.NewGuid();
        var entry = new PublishAuditEntry(Guid.NewGuid(), s_now, PublishAuditActorType.System, null, "PublishFailed", approvalId, null, "failed with access_token=FAKE-TOKEN-VALUE-1234567890");

        Assert.True((await harness.Audit.AppendAsync(entry, CancellationToken.None)).IsSuccess);

        PublishAuditEntry stored = Assert.Single(await harness.Audit.ListForApprovalAsync(approvalId, CancellationToken.None));
        Assert.DoesNotContain("FAKE-TOKEN-VALUE", stored.DetailRedacted, StringComparison.Ordinal);
    }

    [Fact]
    public void Constructor_OwnerWithoutActor_OrBlankEventType_Throws()
    {
        Assert.Throws<ArgumentException>(() => new PublishAuditEntry(Guid.NewGuid(), s_now, PublishAuditActorType.Owner, null, "Approved", null, null, "x"));
        Assert.Throws<ArgumentException>(() => new PublishAuditEntry(Guid.NewGuid(), s_now, PublishAuditActorType.System, null, " ", null, null, "x"));
    }

    private static PublishAuditEntry Entry(Guid approvalId, Guid? jobId, DateTimeOffset at, string eventType) =>
        new(Guid.NewGuid(), at, PublishAuditActorType.System, null, eventType, approvalId, jobId, "detail");
}
