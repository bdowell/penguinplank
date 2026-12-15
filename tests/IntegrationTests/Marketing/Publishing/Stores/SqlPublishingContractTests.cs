using UnitTests.Marketing.Publishing.Contracts;

namespace IntegrationTests.Marketing.Publishing.Stores;

// Each class runs a B1 abstract contract test class against the real EF stores over a real, migrated, isolated SQL Server
// database. The in-memory fakes run the same classes in UnitTests, so the two implementations cannot drift apart.

/// <summary>Runs <see cref="PublishJobStoreContractTests"/> against SQL Server.</summary>
[Collection(PublishingStoreTestGroup.Name)]
public sealed class SqlPublishJobStoreContractTests(PublishingStoreDatabase database) : PublishJobStoreContractTests
{
    protected override IPublishingStoreHarness CreateHarness() => database.CreateHarness();
}

/// <summary>Runs <see cref="PublicationCompletionContractTests"/> against SQL Server.</summary>
[Collection(PublishingStoreTestGroup.Name)]
public sealed class SqlPublicationCompletionContractTests(PublishingStoreDatabase database) : PublicationCompletionContractTests
{
    protected override IPublishingStoreHarness CreateHarness() => database.CreateHarness();
}

/// <summary>Runs <see cref="PublishingApprovalStoreContractTests"/> against SQL Server.</summary>
[Collection(PublishingStoreTestGroup.Name)]
public sealed class SqlPublishingApprovalStoreContractTests(PublishingStoreDatabase database) : PublishingApprovalStoreContractTests
{
    protected override IPublishingStoreHarness CreateHarness() => database.CreateHarness();
}

/// <summary>Runs <see cref="PreparedImageStoreContractTests"/> (image reads, purge) against SQL Server.</summary>
[Collection(PublishingStoreTestGroup.Name)]
public sealed class SqlPreparedImageStoreContractTests(PublishingStoreDatabase database) : PreparedImageStoreContractTests
{
    protected override IPublishingStoreHarness CreateHarness() => database.CreateHarness();
}

/// <summary>Runs <see cref="PreparedImageRecordStoreContractTests"/> against SQL Server.</summary>
[Collection(PublishingStoreTestGroup.Name)]
public sealed class SqlPreparedImageRecordStoreContractTests(PublishingStoreDatabase database) : PreparedImageRecordStoreContractTests
{
    protected override IPublishingStoreHarness CreateHarness() => database.CreateHarness();
}

/// <summary>Runs <see cref="DeliveryLinkStoreContractTests"/> against SQL Server.</summary>
[Collection(PublishingStoreTestGroup.Name)]
public sealed class SqlDeliveryLinkStoreContractTests(PublishingStoreDatabase database) : DeliveryLinkStoreContractTests
{
    // A new database per test: this contract uses fixed token hashes, and the token hash column is unique.
    protected override IPublishingStoreHarness CreateHarness() => database.CreateFreshHarness();
}

/// <summary>Runs <see cref="PublishAuditLogContractTests"/> against SQL Server.</summary>
[Collection(PublishingStoreTestGroup.Name)]
public sealed class SqlPublishAuditLogContractTests(PublishingStoreDatabase database) : PublishAuditLogContractTests
{
    protected override IPublishingStoreHarness CreateHarness() => database.CreateHarness();
}

/// <summary>Runs <see cref="MetaConnectionStoreContractTests"/> against SQL Server, with fake ciphertext bytes only.</summary>
[Collection(PublishingStoreTestGroup.Name)]
public sealed class SqlMetaConnectionStoreContractTests(PublishingStoreDatabase database) : MetaConnectionStoreContractTests
{
    protected override IPublishingStoreHarness CreateHarness() => database.CreateHarness();
}

/// <summary>Runs the store properties against SQL Server with fewer samples (each sample is several round trips to a real database).</summary>
[Collection(PublishingStoreTestGroup.Name)]
public sealed class SqlPublishingStorePropertyTests(PublishingStoreDatabase database) : PublishingStorePropertyTests
{
    protected override int Iterations => 40;

    protected override IPublishingStoreHarness CreateHarness() => database.CreateHarness();
}

/// <summary>Runs the outcome and event pairing properties against SQL Server with fewer samples.</summary>
[Collection(PublishingStoreTestGroup.Name)]
public sealed class SqlPublishOutcomePairingPropertyTests(PublishingStoreDatabase database) : PublishOutcomePairingPropertyTests
{
    protected override int Iterations => 40;

    protected override IPublishingStoreHarness CreateHarness() => database.CreateHarness();
}
