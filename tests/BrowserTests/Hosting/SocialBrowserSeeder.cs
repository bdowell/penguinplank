using Microsoft.EntityFrameworkCore;
using PenguinPlank.Domain.Catalog;
using PenguinPlank.Domain.Integrations;
using PenguinPlank.Domain.Inventory;
using PenguinPlank.Domain.Markets;
using PenguinPlank.Domain.Production;
using PenguinPlank.Domain.Wholesale;
using PenguinPlank.Infrastructure.Persistence;
using PenguinPlank.Infrastructure.Persistence.ReferenceData;

namespace BrowserTests.Hosting;

/// <summary>
/// Arranges the rows the social planner browser scenarios need but no public API creates: a wholesale batch
/// carrying private values, and a product whose Shopify and workshop stock puts a restock draft in a chosen state.
/// </summary>
/// <remarks>
/// Rows go into the isolated per-run test database only. The Shopify workshop-location mapping is shared state, so a
/// restock arrangement hands back the connection id and the caller removes it with <see cref="UnlinkWorkshopAsync"/>.
/// </remarks>
public sealed class SocialBrowserSeeder
{
    /// <summary>The public product name a wholesale batch is made of. It sorts late so it never pushes other tests' products off the first page of the product list.</summary>
    public const string BatchProductName = "Walnut cutting board";

    /// <summary>The workflow stage name the wholesale batch sits in.</summary>
    public const string BatchStageName = "Glue-up";

    /// <summary>Every private text the wholesale batch carries; none may reach a draft, the page or an export.</summary>
    public static readonly IReadOnlyList<string> PrivateTexts =
    [
        "SENTINEL",
        "Faire",
        "1234.56",
        "654.32",
        "7777.77",
        "23333.31",
    ];

    private const string SentinelOrder = "SENTINEL-ORDER-123";
    private const string SentinelBuyer = "SENTINEL-BUYER";
    private const string SentinelNote = "SENTINEL-NOTE";
    private const string SentinelFile = "SENTINEL-CNC.c2d";
    private const string StorefrontUrl = "https://shop.example/products/board";

    private readonly string _connectionString;

    /// <summary>Initializes a new instance of the <see cref="SocialBrowserSeeder"/> class.</summary>
    /// <param name="connectionString">The isolated test database's connection string.</param>
    public SocialBrowserSeeder(string connectionString)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        _connectionString = connectionString;
    }

    /// <summary>The stock arrangement for a restock scenario.</summary>
    /// <param name="ShopifyAvailable">The Shopify count at the workshop, or <see langword="null"/> when the variant is not linked.</param>
    /// <param name="SyncAge">How long ago the Shopify snapshot was taken.</param>
    /// <param name="WorkshopQuantity">The workshop on-hand quantity.</param>
    public sealed record StockArrangement(int? ShopifyAvailable, TimeSpan SyncAge, int WorkshopQuantity);

    /// <summary>The ids of a seeded restock product.</summary>
    /// <param name="ProductId">The product.</param>
    /// <param name="ProductName">The product's public name.</param>
    /// <param name="VariantId">The variant to feature.</param>
    /// <param name="ConnectionId">The Shopify connection to unlink afterwards.</param>
    public sealed record RestockProduct(Guid ProductId, string ProductName, Guid VariantId, Guid ConnectionId);

    /// <summary>Seeds a wholesale batch with private buyer, order, cost, note and attachment values.</summary>
    /// <returns>The batch id.</returns>
    public async Task<Guid> SeedWholesaleBatchAsync()
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        Product product = NewProduct(BatchProductName, now);
        product.InternalNotes = SentinelNote + "-PRODUCT";
        ProductVariant variant = NewVariant(product.Id, now);
        variant.RetailPrice = 1234.56m;
        variant.WholesalePrice = 654.32m;
        ChannelListing listing = new()
        {
            Id = Guid.NewGuid(),
            VariantId = variant.Id,
            Channel = "Shopify",
            ExternalId = "SENTINEL-EXTERNAL-ID",
            Url = StorefrontUrl,
            Status = "Active",
            CreatedAtUtc = now,
            UpdatedAtUtc = now,
        };
        ProductionWorkflow workflow = new()
        {
            Id = Guid.NewGuid(),
            Name = $"Social-{Guid.NewGuid():N}",
            ActiveFlag = true,
            CreatedAtUtc = now,
            UpdatedAtUtc = now,
        };
        WorkflowStage stage = new()
        {
            Id = Guid.NewGuid(),
            ProductionWorkflowId = workflow.Id,
            Name = BatchStageName,
            SequenceOrder = 0,
            CreatedAtUtc = now,
            UpdatedAtUtc = now,
        };
        Event linkedEvent = NewEvent("SENTINEL-LINKED-EVENT", now);
        linkedEvent.Notes = SentinelNote + "-EVENT";
        FaireOrder order = new()
        {
            Id = Guid.NewGuid(),
            Source = OrderSource.Faire,
            OrderNumber = SentinelOrder,
            OrderDate = new DateOnly(2026, 11, 20),
            ShipDate = new DateOnly(2026, 12, 20),
            RetailerName = SentinelBuyer,
            CreatedAtUtc = now,
            UpdatedAtUtc = now,
        };
        ProductionBatch batch = new()
        {
            Id = Guid.NewGuid(),
            ProductionWorkflowId = workflow.Id,
            VariantId = variant.Id,
            PlannedQuantity = 10,
            Priority = 1,
            Status = "InProgress",
            SourceOrderChannel = "Faire",
            SourceOrderId = order.Id,
            SourceOrderNumber = SentinelOrder,
            EventId = linkedEvent.Id,
            CancelReason = SentinelNote + "-CANCEL",
            CreatedAtUtc = now,
            UpdatedAtUtc = now,
        };
        ProductionBatchLine line = new()
        {
            Id = Guid.NewGuid(),
            ProductionBatchId = batch.Id,
            VariantId = variant.Id,
            PlannedQuantity = 6,
            CurrentStageId = stage.Id,
            Disposition = "InProgress",
            ScrapReason = SentinelNote + "-SCRAP",
            CreatedAtUtc = now,
            UpdatedAtUtc = now,
        };
        InventoryBalance cost = new()
        {
            Id = Guid.NewGuid(),
            VariantId = variant.Id,
            LocationId = PhaseBReferenceData.WorkshopLocationId,
            Quantity = 3,
            UnitCost = 7777.77m,
            TotalCost = 23333.31m,
            CreatedAtUtc = now,
            UpdatedAtUtc = now,
        };
        ProductionAttachment attachment = new()
        {
            Id = Guid.NewGuid(),
            Kind = AttachmentKind.Design,
            Title = SentinelFile,
            ProductId = product.Id,
            WorkflowStageId = stage.Id,
            ProductionWorkflowId = workflow.Id,
            CreatedAtUtc = now,
            UpdatedAtUtc = now,
        };
        ProductionAttachmentVersion version = new()
        {
            Id = Guid.NewGuid(),
            ProductionAttachmentId = attachment.Id,
            VersionNumber = 1,
            FileName = SentinelFile,
            ContentType = "application/octet-stream",
            SizeBytes = 100,
            Checksum = new string('c', 64),
            StorageKey = Guid.NewGuid().ToString("N"),
            CreatedAtUtc = now,
            UpdatedAtUtc = now,
        };
        BatchAttachmentAssignment assignment = new()
        {
            Id = Guid.NewGuid(),
            ProductionBatchId = batch.Id,
            ProductionAttachmentId = attachment.Id,
            ProductionAttachmentVersionId = version.Id,
            IsExplicit = true,
            CreatedAtUtc = now,
            UpdatedAtUtc = now,
        };

        await using PenguinPlankDbContext context = CreateContext();
        context.AddRange(product, variant, workflow, linkedEvent, order, stage);
        await context.SaveChangesAsync();
        context.AddRange(listing, batch, cost, attachment);
        await context.SaveChangesAsync();
        context.AddRange(line, version);
        await context.SaveChangesAsync();
        context.Add(assignment);
        await context.SaveChangesAsync();
        return batch.Id;
    }

    /// <summary>Seeds a product and variant with the given Shopify and workshop stock.</summary>
    /// <param name="scenario">A short label that makes the product name unique and readable.</param>
    /// <param name="stock">The stock arrangement.</param>
    /// <returns>The seeded ids; pass them to <see cref="UnlinkWorkshopAsync"/> when the test ends.</returns>
    public async Task<RestockProduct> SeedRestockProductAsync(string scenario, StockArrangement stock)
    {
        ArgumentNullException.ThrowIfNull(stock);

        DateTimeOffset now = DateTimeOffset.UtcNow;
        Product product = NewProduct($"Restock {scenario} {Guid.NewGuid().ToString("N")[..8]}", now);
        ProductVariant variant = NewVariant(product.Id, now);
        Guid connectionId = Guid.NewGuid();
        string account = $"{Guid.NewGuid():N}.myshopify.com";
        string workshopLocation = $"gid://shopify/Location/{Guid.NewGuid():N}";
        string itemId = $"gid://shopify/InventoryItem/{variant.Id:N}";

        await using PenguinPlankDbContext context = CreateContext();
        context.AddRange(product, variant);
        await context.SaveChangesAsync();
        context.Add(new InventoryBalance
        {
            Id = Guid.NewGuid(),
            VariantId = variant.Id,
            LocationId = PhaseBReferenceData.WorkshopLocationId,
            Quantity = stock.WorkshopQuantity,
        });
        context.Add(new IntegrationConnection { Id = connectionId, Platform = "Shopify", Account = account, ApiVersion = "2025-01" });
        await context.SaveChangesAsync();
        if (stock.ShopifyAvailable is int available)
        {
            context.Add(new ShopifyVariantLink
            {
                Id = Guid.NewGuid(),
                ConnectionId = connectionId,
                VariantId = variant.Id,
                ShopifyVariantId = $"gid://shopify/ProductVariant/{variant.Id:N}",
                ShopifyInventoryItemId = itemId,
            });
            context.Add(new ShopifyInventorySnapshot
            {
                Id = Guid.NewGuid(),
                ConnectionId = connectionId,
                ShopifyInventoryItemId = itemId,
                ShopifyLocationId = workshopLocation,
                LocationName = "Workshop",
                Available = available,
                SyncedAtUtc = now - stock.SyncAge,
            });
        }

        context.Add(new EntityMapping
        {
            Id = Guid.NewGuid(),
            ConnectionId = connectionId,
            Platform = "Shopify",
            Account = account,
            ExternalId = workshopLocation,
            OwnerType = "Location",
            InternalId = PhaseBReferenceData.WorkshopLocationId,
        });
        await context.SaveChangesAsync();
        return new RestockProduct(product.Id, product.Name, variant.Id, connectionId);
    }

    /// <summary>Removes the shared workshop-location mapping a restock arrangement added.</summary>
    /// <param name="seeded">The arrangement to undo.</param>
    /// <returns>A task that completes when the mapping is gone.</returns>
    public async Task UnlinkWorkshopAsync(RestockProduct seeded)
    {
        ArgumentNullException.ThrowIfNull(seeded);

        await using PenguinPlankDbContext context = CreateContext();
        await context.EntityMappings.Where(mapping => mapping.ConnectionId == seeded.ConnectionId).ExecuteDeleteAsync();
    }

    private static Product NewProduct(string name, DateTimeOffset now) => new()
    {
        Id = Guid.NewGuid(),
        Name = name,
        ActiveFlag = true,
        CreatedAtUtc = now,
        UpdatedAtUtc = now,
    };

    private static ProductVariant NewVariant(Guid productId, DateTimeOffset now) => new()
    {
        Id = Guid.NewGuid(),
        ProductId = productId,
        Sku = $"SKU-{Guid.NewGuid():N}",
        TrackingMode = TrackingMode.Quantity,
        UnitOfMeasure = "each",
        ActiveFlag = true,
        CreatedAtUtc = now,
        UpdatedAtUtc = now,
    };

    private static Event NewEvent(string name, DateTimeOffset now) => new()
    {
        Id = Guid.NewGuid(),
        Name = name,
        Venue = "Pier 39",
        Timezone = "America/Los_Angeles",
        StartDate = new DateTimeOffset(2031, 6, 7, 9, 0, 0, TimeSpan.FromHours(-7)),
        EndDate = new DateTimeOffset(2031, 6, 7, 17, 0, 0, TimeSpan.FromHours(-7)),
        CreatedAtUtc = now,
        UpdatedAtUtc = now,
    };

    private PenguinPlankDbContext CreateContext()
    {
        DbContextOptions<PenguinPlankDbContext> options =
            new DbContextOptionsBuilder<PenguinPlankDbContext>().UseSqlServer(_connectionString).Options;
        return new PenguinPlankDbContext(options);
    }
}
