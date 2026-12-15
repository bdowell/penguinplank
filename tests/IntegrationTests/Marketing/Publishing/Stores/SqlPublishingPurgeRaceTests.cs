using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;
using PenguinPlank.Application.Marketing.Publishing;
using PenguinPlank.Domain.Marketing.Publishing;
using UnitTests.Marketing.Publishing.Contracts;
using UnitTests.Marketing.Publishing.Fakes;

namespace IntegrationTests.Marketing.Publishing.Stores;

/// <summary>
/// Prepared image purge against reference creation, byte delete and commit failures, and references that must keep an image,
/// on SQL Server with independent contexts. The reference creator is held just before its insert, while it owns the image row
/// lock, so the purge request provably meets a reference that is about to commit.
/// </summary>
[Collection(PublishingStoreTestGroup.Name)]
public sealed class SqlPublishingPurgeRaceTests(PublishingStoreDatabase database)
{
    private static readonly DateTimeOffset s_now = PublishingTestData.Now;
    private static readonly TimeSpan s_retention = TimeSpan.FromDays(30);

    [Fact]
    public async Task TryPurgeAsync_ApprovalHeldBeforeItsInsertWhileOwningTheImageLock_PurgeWaitsThenRetainsTheImageAsync()
    {
        SqlPublishingStoreHarness setup = database.CreateHarness();
        PreparedImageRecord image = await PublishingTestData.SaveImageAsync(setup);
        Guid draftId = await new PublishingDb(database.ConnectionString).InsertDraftAsync();
        NewApproval request = PublishingTestData.NewApproval(image, draftId: draftId);
        var locked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var creatorProbe = new CommandProbe();
        creatorProbe.RunBefore(CommandProbe.InsertInto("PublishApprovals"), HoldAsync(locked, release));
        var creator = new StoreSet(database.CreateFactory(creatorProbe));
        Task<ApproveResult> approving = Task.Run(() => creator.Approvals.ApproveAsync(request, CancellationToken.None));
        await locked.Task.WaitAsync(TimeSpan.FromSeconds(60));
        bool deleteCalled = false;
        var purger = new StoreSet(database.CreateFactory());
        Task<PurgeResult> purging = Task.Run(() => purger.Purge.TryPurgeAsync(
            new PurgeRequest(image.Id, s_now.AddDays(400), s_retention),
            token =>
            {
                deleteCalled = true;
                return setup.Images.DeleteContentAsync(image.Id, token);
            },
            CancellationToken.None));

        release.SetResult();
        ApproveResult approved = await approving;
        PurgeResult purged = await purging;

        Assert.True(approved.IsApproved);
        Assert.Equal(PurgeOutcome.Retained, purged.Outcome);
        Assert.False(deleteCalled);
        Assert.False((await setup.Images.GetAsync(image.Id, CancellationToken.None))!.IsPurged);
        Assert.True((await setup.Images.OpenReadAsync(image.Id, CancellationToken.None)).IsSuccess);
    }

    [Fact]
    public async Task TryPurgeAsync_DeliveryLinkHeldBeforeItsInsertWhileOwningTheImageLock_PurgeWaitsThenRetainsTheImageAsync()
    {
        SqlPublishingStoreHarness setup = database.CreateHarness();
        PreparedImageRecord image = await PublishingTestData.SaveImageAsync(setup);
        NewApproval request = PublishingTestData.NewApproval(image);
        Assert.True((await setup.Approvals.ApproveAsync(request, CancellationToken.None)).IsApproved);
        Assert.True((await setup.Approvals.WithdrawAsync(request.ApprovalId, s_now, CancellationToken.None)).IsChanged);
        var locked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var creatorProbe = new CommandProbe();
        creatorProbe.RunBefore(CommandProbe.InsertInto("DeliveryLinks"), HoldAsync(locked, release));
        var creator = new StoreSet(database.CreateFactory(creatorProbe));
        var link = new NewDeliveryLink(Guid.NewGuid(), image.Id, request.ApprovalId, DeliveryTokenHash.FromBytes(Enumerable.Repeat((byte)7, 32).ToArray()), s_now, s_now.AddDays(60));
        Task<PenguinPlank.Domain.Common.Result<DeliveryLinkRecord>> creating = Task.Run(() => creator.Links.CreateAsync(link, CancellationToken.None));
        await locked.Task.WaitAsync(TimeSpan.FromSeconds(60));
        var purger = new StoreSet(database.CreateFactory());
        Task<PurgeResult> purging = Task.Run(() => purger.Purge.TryPurgeAsync(
            new PurgeRequest(image.Id, s_now.AddDays(40), s_retention),
            token => setup.Images.DeleteContentAsync(image.Id, token),
            CancellationToken.None));

        release.SetResult();
        PenguinPlank.Domain.Common.Result<DeliveryLinkRecord> created = await creating;
        PurgeResult purged = await purging;

        Assert.True(created.IsSuccess);
        Assert.Equal(PurgeOutcome.Retained, purged.Outcome);
        Assert.False((await setup.Images.GetAsync(image.Id, CancellationToken.None))!.IsPurged);
        Assert.True((await setup.Images.OpenReadAsync(image.Id, CancellationToken.None)).IsSuccess);
    }

    [Fact]
    public async Task TryPurgeAsync_CommitFailsAfterTheBytesWereDeleted_RecordStaysUnpurgedAndMarkPurgedRecoversItIdempotentlyAsync()
    {
        SqlPublishingStoreHarness setup = database.CreateHarness();
        PreparedImageRecord image = await PublishingTestData.SaveImageAsync(setup);
        var commitFailure = new CommitFailureInterceptor();
        var faulty = new StoreSet(database.CreateFactory(commitFailure));
        var purge = new PurgeRequest(image.Id, s_now, s_retention);
        bool deleteCalled = false;
        commitFailure.Arm();

        await StoreAssert.ThrowsInjectedAsync(() => faulty.Purge.TryPurgeAsync(
            purge,
            token =>
            {
                deleteCalled = true;
                return setup.Images.DeleteContentAsync(image.Id, token);
            },
            CancellationToken.None));

        Assert.True(deleteCalled);
        Assert.False((await setup.Images.GetAsync(image.Id, CancellationToken.None))!.IsPurged);
        Assert.True((await setup.Images.OpenReadAsync(image.Id, CancellationToken.None)).IsFailure);
        PurgeResult recovered = await setup.Purge.MarkPurgedAsync(purge, CancellationToken.None);
        DateTimeOffset? purgedAt = (await setup.Images.GetAsync(image.Id, CancellationToken.None))!.PurgedAtUtc;
        PurgeResult again = await setup.Purge.MarkPurgedAsync(new PurgeRequest(image.Id, s_now.AddMinutes(5), s_retention), CancellationToken.None);
        Assert.Equal(PurgeOutcome.Purged, recovered.Outcome);
        Assert.NotNull(purgedAt);
        Assert.Equal(PurgeOutcome.Retained, again.Outcome);
        Assert.Equal(purgedAt, (await setup.Images.GetAsync(image.Id, CancellationToken.None))!.PurgedAtUtc);
    }

    [Fact]
    public async Task TryPurgeAsync_ByteDeleteThrows_RollsBackLeavesTheImageUnpurgedAndAPurgeThenSucceedsAsync()
    {
        SqlPublishingStoreHarness setup = database.CreateHarness();
        PreparedImageRecord image = await PublishingTestData.SaveImageAsync(setup);
        var purge = new PurgeRequest(image.Id, s_now, s_retention);

        await Assert.ThrowsAsync<IOException>(() => setup.Purge.TryPurgeAsync(purge, _ => throw new IOException("injected delete failure"), CancellationToken.None));

        Assert.False((await setup.Images.GetAsync(image.Id, CancellationToken.None))!.IsPurged);
        Assert.True((await setup.Images.OpenReadAsync(image.Id, CancellationToken.None)).IsSuccess);
        Assert.Equal(PurgeOutcome.Purged, (await setup.Purge.TryPurgeAsync(purge, token => setup.Images.DeleteContentAsync(image.Id, token), CancellationToken.None)).Outcome);
    }

    [Theory]
    [InlineData("failed")]
    [InlineData("unknown")]
    public async Task TryPurgeAsync_ImageOfAnInvalidatedApprovalWhoseJobIsFailedOrOutcomeUnknown_IsRetainedAndTheBytesAreKeptAsync(string jobState)
    {
        SqlPublishingStoreHarness setup = database.CreateHarness();
        PreparedImageRecord image = await PublishingTestData.SaveImageAsync(setup);
        NewApproval request = PublishingTestData.NewApproval(image);
        Assert.True((await setup.Approvals.ApproveAsync(request, CancellationToken.None)).IsApproved);
        if (jobState == "failed")
        {
            PublishClaim claim = await PublishingTestData.ClaimAsync(setup, request.JobId);
            Assert.True((await setup.Jobs.RecordOutcomeAsync(claim, new OutcomeWrite(AttemptOutcome.PlatformRejected, PublishEvent.PermanentFailure, s_now.AddMinutes(1)), CancellationToken.None)).IsOk);
            Assert.Equal(PublishStatus.Failed, (await setup.Jobs.GetJobAsync(request.JobId, CancellationToken.None))!.Status);
        }
        else
        {
            await PublishingTestData.RunToUnknownAsync(setup, request.JobId);
        }

        // The approval itself no longer protects the image; only the job reference can.
        Assert.True((await setup.Approvals.InvalidateAsync(request.ApprovalId, InvalidationTrigger.CaptionEdited, s_now.AddMinutes(2), CancellationToken.None)).IsChanged);
        bool deleteCalled = false;

        PurgeResult result = await setup.Purge.TryPurgeAsync(
            new PurgeRequest(image.Id, s_now.AddDays(400), s_retention),
            token =>
            {
                deleteCalled = true;
                return setup.Images.DeleteContentAsync(image.Id, token);
            },
            CancellationToken.None);

        Assert.Equal(PurgeOutcome.Retained, result.Outcome);
        Assert.NotEmpty(result.RetentionReasons);
        Assert.False(deleteCalled);
        Assert.True((await setup.Images.OpenReadAsync(image.Id, CancellationToken.None)).IsSuccess);
    }

    private static Func<Task> HoldAsync(TaskCompletionSource reached, TaskCompletionSource release) =>
        async () =>
        {
            reached.SetResult();
            await release.Task.WaitAsync(TimeSpan.FromSeconds(60));
        };
}

/// <summary>A test-only transaction interceptor that fails the next commit, to model a database failure after the work of a transaction succeeded.</summary>
internal sealed class CommitFailureInterceptor : DbTransactionInterceptor
{
    private int _armed;

    public void Arm() => Volatile.Write(ref _armed, 1);

    public override ValueTask<InterceptionResult> TransactionCommittingAsync(
        DbTransaction transaction,
        TransactionEventData eventData,
        InterceptionResult result,
        CancellationToken cancellationToken = default)
    {
        if (Interlocked.Exchange(ref _armed, 0) == 1)
        {
            throw InjectedFailureException.ForStep("commit");
        }

        return ValueTask.FromResult(result);
    }
}
