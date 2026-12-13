using PenguinPlank.Domain.Catalog;
using PenguinPlank.Domain.Markets;
using PenguinPlank.Domain.Media;
using PenguinPlank.Domain.Production;

namespace IntegrationTests.Marketing;

/// <summary>Small builders for the rows the social planner reader tests arrange.</summary>
internal static class SocialSeed
{
    public static readonly DateTimeOffset Now = new(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);

    public static Product NewProduct(string name = "Cherry cutting board") => new()
    {
        Id = Guid.NewGuid(),
        Name = name,
        ActiveFlag = true,
        CreatedAtUtc = Now,
        UpdatedAtUtc = Now,
    };

    public static ProductVariant NewVariant(Guid productId, string? sku = null, bool active = true) => new()
    {
        Id = Guid.NewGuid(),
        ProductId = productId,
        Sku = sku ?? $"SKU-{Guid.NewGuid():N}",
        TrackingMode = TrackingMode.Quantity,
        UnitOfMeasure = "each",
        ActiveFlag = active,
        CreatedAtUtc = Now,
        UpdatedAtUtc = Now,
    };

    public static ChannelListing NewListing(Guid variantId, string channel, string? url) => new()
    {
        Id = Guid.NewGuid(),
        VariantId = variantId,
        Channel = channel,
        ExternalId = $"ext-{Guid.NewGuid():N}",
        Url = url,
        Status = "Active",
        CreatedAtUtc = Now,
        UpdatedAtUtc = Now,
    };

    public static Event NewEvent(string name = "Holiday Market") => new()
    {
        Id = Guid.NewGuid(),
        Name = name,
        Venue = "Pier 39",
        Address = "1 Beach St",
        Timezone = "America/Los_Angeles",
        StartDate = new DateTimeOffset(2026, 12, 12, 10, 0, 0, TimeSpan.FromHours(-8)),
        EndDate = new DateTimeOffset(2026, 12, 12, 16, 0, 0, TimeSpan.FromHours(-8)),
        CreatedAtUtc = Now,
        UpdatedAtUtc = Now,
    };

    public static MediaAsset NewAsset(string mimeType, string? caption = null) => new()
    {
        Id = Guid.NewGuid(),
        StorageKey = $"media-{Guid.NewGuid():N}",
        MimeType = mimeType,
        SizeBytes = 2048,
        Checksum = new string('b', 64),
        Caption = caption,
        CreatedAtUtc = Now,
        UpdatedAtUtc = Now,
    };

    public static ProductionWorkflow NewWorkflow() => new()
    {
        Id = Guid.NewGuid(),
        Name = $"Social-{Guid.NewGuid():N}",
        ActiveFlag = true,
        CreatedAtUtc = Now,
        UpdatedAtUtc = Now,
    };

    public static WorkflowStage[] NewStages(Guid workflowId, params string[] names) =>
        [.. names.Select((name, index) => new WorkflowStage
        {
            Id = Guid.NewGuid(),
            ProductionWorkflowId = workflowId,
            Name = name,
            SequenceOrder = index,
            CreatedAtUtc = Now,
            UpdatedAtUtc = Now,
        })];

    public static ProductionBatch NewBatch(Guid workflowId, Guid variantId, string status = "InProgress") => new()
    {
        Id = Guid.NewGuid(),
        ProductionWorkflowId = workflowId,
        VariantId = variantId,
        PlannedQuantity = 10,
        Priority = 1,
        Status = status,
        CreatedAtUtc = Now,
        UpdatedAtUtc = Now,
    };

    public static ProductionBatchLine NewLine(
        Guid batchId,
        Guid variantId,
        int quantity,
        Guid? stageId,
        string disposition = "InProgress") => new()
        {
            Id = Guid.NewGuid(),
            ProductionBatchId = batchId,
            VariantId = variantId,
            PlannedQuantity = quantity,
            CurrentStageId = stageId,
            Disposition = disposition,
            CreatedAtUtc = Now,
            UpdatedAtUtc = Now,
        };
}
