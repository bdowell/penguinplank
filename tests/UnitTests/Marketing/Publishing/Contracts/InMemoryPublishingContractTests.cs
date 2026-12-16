using UnitTests.Marketing.Publishing.Fakes;

namespace UnitTests.Marketing.Publishing.Contracts;

/// <summary>Runs <see cref="PublishJobStoreContractTests"/> against the in-memory job store.</summary>
public sealed class InMemoryPublishJobStoreContractTests : PublishJobStoreContractTests
{
    protected override IPublishingStoreHarness CreateHarness() => new InMemoryPublishingStoreHarness();
}

/// <summary>Runs <see cref="PublishOutcomePairingPropertyTests"/> against the in-memory job store.</summary>
public sealed class InMemoryPublishOutcomePairingPropertyTests : PublishOutcomePairingPropertyTests
{
    protected override IPublishingStoreHarness CreateHarness() => new InMemoryPublishingStoreHarness();
}

/// <summary>Runs <see cref="PublishingApprovalStoreContractTests"/> against the in-memory approval store.</summary>
public sealed class InMemoryPublishingApprovalStoreContractTests : PublishingApprovalStoreContractTests
{
    protected override IPublishingStoreHarness CreateHarness() => new InMemoryPublishingStoreHarness();
}

/// <summary>Runs <see cref="PreparedImageStoreContractTests"/> against the in-memory image and purge stores.</summary>
public sealed class InMemoryPreparedImageStoreContractTests : PreparedImageStoreContractTests
{
    protected override IPublishingStoreHarness CreateHarness() => new InMemoryPublishingStoreHarness();
}

/// <summary>Runs <see cref="DeliveryLinkStoreContractTests"/> against the in-memory delivery link store.</summary>
public sealed class InMemoryDeliveryLinkStoreContractTests : DeliveryLinkStoreContractTests
{
    protected override IPublishingStoreHarness CreateHarness() => new InMemoryPublishingStoreHarness();
}

/// <summary>Runs <see cref="PublishAuditLogContractTests"/> against the in-memory audit log.</summary>
public sealed class InMemoryPublishAuditLogContractTests : PublishAuditLogContractTests
{
    protected override IPublishingStoreHarness CreateHarness() => new InMemoryPublishingStoreHarness();
}

/// <summary>Runs <see cref="MetaConnectionStoreContractTests"/> against the in-memory connection store.</summary>
public sealed class InMemoryMetaConnectionStoreContractTests : MetaConnectionStoreContractTests
{
    protected override IPublishingStoreHarness CreateHarness() => new InMemoryPublishingStoreHarness();
}

/// <summary>Runs <see cref="TokenVaultContractTests"/> against the fake token vault.</summary>
public sealed class InMemoryPublicationCompletionContractTests : PublicationCompletionContractTests
{
    protected override IPublishingStoreHarness CreateHarness() => new InMemoryPublishingStoreHarness();
}

public sealed class InMemoryPreparedImageRecordStoreContractTests : PreparedImageRecordStoreContractTests
{
    protected override IPublishingStoreHarness CreateHarness() => new InMemoryPublishingStoreHarness();
}

public sealed class FakeTokenVaultContractTests : TokenVaultContractTests
{
    protected override ITokenVaultHarness CreateHarness() => new FakeTokenVault(PublishingTestData.Now.AddYears(3));
}
