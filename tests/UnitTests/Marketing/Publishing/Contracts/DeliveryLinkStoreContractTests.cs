using PenguinPlank.Application.Marketing.Publishing;
using PenguinPlank.Domain.Common;

namespace UnitTests.Marketing.Publishing.Contracts;

/// <summary>The behavior every <see cref="IDeliveryLinkStore"/> must have: hash only, expiry, revocation and serve counting.</summary>
public abstract class DeliveryLinkStoreContractTests
{
    private static readonly DateTimeOffset s_now = PublishingTestData.Now;

    protected abstract IPublishingStoreHarness CreateHarness();

    [Fact]
    public async Task CreateAsync_ValidLink_CanBeFoundOnlyByTheTokenHashAsync()
    {
        IPublishingStoreHarness harness = CreateHarness();
        NewDeliveryLink link = await NewLinkAsync(harness, 7);

        Result<DeliveryLinkRecord> created = await harness.Links.CreateAsync(link, CancellationToken.None);
        DeliveryLinkRecord? found = await harness.Links.FindByTokenHashAsync(link.TokenHash, CancellationToken.None);
        DeliveryLinkRecord? other = await harness.Links.FindByTokenHashAsync(HashOf(8), CancellationToken.None);

        Assert.True(created.IsSuccess);
        Assert.Equal(link.LinkId, found!.LinkId);
        Assert.Null(other);
        Assert.Equal(0, found.ServeCount);
    }

    [Fact]
    public async Task CreateAsync_ExpiryNotAfterIssue_OrDuplicateHash_IsRefusedAsync()
    {
        IPublishingStoreHarness harness = CreateHarness();
        NewDeliveryLink link = await NewLinkAsync(harness, 7);
        Assert.True((await harness.Links.CreateAsync(link, CancellationToken.None)).IsSuccess);

        Result<DeliveryLinkRecord> badExpiry = await harness.Links.CreateAsync(link with { LinkId = Guid.NewGuid(), TokenHash = HashOf(9), ExpiresAtUtc = link.IssuedAtUtc }, CancellationToken.None);
        Result<DeliveryLinkRecord> duplicate = await harness.Links.CreateAsync(link with { LinkId = Guid.NewGuid() }, CancellationToken.None);

        Assert.True(badExpiry.IsFailure);
        Assert.True(duplicate.IsFailure);
        Assert.Equal(ErrorCode.Validation, duplicate.Error.Code);
    }

    [Fact]
    public async Task TryRecordServeAsync_ServableLink_CountsAndExpiredOrRevokedDoesNotAsync()
    {
        IPublishingStoreHarness harness = CreateHarness();
        NewDeliveryLink link = await NewLinkAsync(harness, 7);
        Assert.True((await harness.Links.CreateAsync(link, CancellationToken.None)).IsSuccess);

        bool served = await harness.Links.TryRecordServeAsync(link.LinkId, s_now.AddMinutes(1), CancellationToken.None);
        bool expired = await harness.Links.TryRecordServeAsync(link.LinkId, link.ExpiresAtUtc, CancellationToken.None);
        Assert.True(await harness.Links.RevokeAsync(link.LinkId, s_now.AddMinutes(2), CancellationToken.None));
        bool revoked = await harness.Links.TryRecordServeAsync(link.LinkId, s_now.AddMinutes(3), CancellationToken.None);

        Assert.True(served);
        Assert.False(expired);
        Assert.False(revoked);
        Assert.Equal(1, (await harness.Links.FindByTokenHashAsync(link.TokenHash, CancellationToken.None))!.ServeCount);
    }

    [Fact]
    public async Task RevokeForApprovalAsync_RevokesEachUnrevokedLinkOnceAsync()
    {
        IPublishingStoreHarness harness = CreateHarness();
        NewDeliveryLink first = await NewLinkAsync(harness, 7);
        NewDeliveryLink second = first with { LinkId = Guid.NewGuid(), TokenHash = HashOf(8) };
        Assert.True((await harness.Links.CreateAsync(first, CancellationToken.None)).IsSuccess);
        Assert.True((await harness.Links.CreateAsync(second, CancellationToken.None)).IsSuccess);

        int firstRun = await harness.Links.RevokeForApprovalAsync(first.ApprovalId, s_now.AddMinutes(1), CancellationToken.None);
        int secondRun = await harness.Links.RevokeForApprovalAsync(first.ApprovalId, s_now.AddMinutes(2), CancellationToken.None);

        Assert.Equal(2, firstRun);
        Assert.Equal(0, secondRun);
        Assert.Equal(s_now.AddMinutes(1), (await harness.Links.FindByTokenHashAsync(first.TokenHash, CancellationToken.None))!.RevokedAtUtc);
    }

    [Fact]
    public async Task CreateAsync_PurgedImage_IsRefusedAsync()
    {
        IPublishingStoreHarness harness = CreateHarness();
        NewDeliveryLink link = await NewLinkAsync(harness, 7);
        Assert.True((await harness.Approvals.WithdrawAsync(link.ApprovalId, s_now, CancellationToken.None)).IsChanged);
        PurgeResult purge = await harness.Purge.MarkPurgedAsync(new PurgeRequest(link.PreparedImageId, s_now.AddDays(60), TimeSpan.FromDays(30)), PurgeMarkMode.PolicyChecked, CancellationToken.None);
        Assert.True(purge.IsPurged);

        Result<DeliveryLinkRecord> result = await harness.Links.CreateAsync(link, CancellationToken.None);

        Assert.True(result.IsFailure);
    }

    private static DeliveryTokenHash HashOf(byte fill) => DeliveryTokenHash.FromBytes(Enumerable.Repeat(fill, DeliveryTokenHash.ByteLength).ToArray());

    private static async Task<NewDeliveryLink> NewLinkAsync(IPublishingStoreHarness harness, byte hashFill)
    {
        PreparedImageRecord image = await PublishingTestData.SaveImageAsync(harness, seed: hashFill);
        NewApproval approval = PublishingTestData.NewApproval(image);
        Assert.True((await harness.Approvals.ApproveAsync(approval, CancellationToken.None)).IsApproved);
        return new NewDeliveryLink(Guid.NewGuid(), image.Id, approval.ApprovalId, HashOf(hashFill), s_now, s_now.AddHours(2));
    }
}
