using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.Abstractions.Auditing;
using PenguinPlank.Domain.Auditing;

namespace UnitTests.Auditing;

public sealed class AuditPermittedDetailsTests
{
    private static readonly DateTimeOffset s_timestamp = new(2025, 1, 2, 3, 4, 5, TimeSpan.Zero);

    [Fact]
    public void Constructor_UnknownDetailKey_ThrowsArgumentException()
    {
        Dictionary<string, string> details = new() { ["Password"] = "x" };

        Assert.Throws<ArgumentException>(
            () => new AuditChange("ProductVariant", Guid.NewGuid(), AuditOperation.ImportCreated, null, details));
    }

    [Fact]
    public void CreateEntry_ImportCreatedWithDetails_AppendsSortedDetailsAndImportAction()
    {
        Dictionary<string, string> details = new()
        {
            [AuditPermittedDetailKeys.Sku] = "SKU-1",
            [AuditPermittedDetailKeys.Handle] = "plank",
        };
        AuditChange change = new("ProductVariant", Guid.NewGuid(), AuditOperation.ImportCreated, null, details);

        AuditEntry entry = AuditEntryFactory.CreateEntry(change, ActorContext.SystemWorker(), s_timestamp);

        Assert.Equal("ProductVariantImportCreated", entry.Action);
        Assert.Equal("ImportCreated; Handle=plank; Sku=SKU-1", entry.PermittedChangeSummary);
    }

    [Fact]
    public void CreateEntry_NoDetails_SummaryUnchanged()
    {
        AuditChange change = new("Product", Guid.NewGuid(), AuditOperation.Updated, ["SalePrice"]);

        AuditEntry entry = AuditEntryFactory.CreateEntry(change, ActorContext.SystemWorker(), s_timestamp);

        Assert.Equal("Updated: SalePrice", entry.PermittedChangeSummary);
    }
}
