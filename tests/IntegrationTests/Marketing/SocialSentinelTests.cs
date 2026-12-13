using System.Text.Json;
using IntegrationTests.Persistence;
using Microsoft.EntityFrameworkCore;
using PenguinPlank.Application.Marketing;
using PenguinPlank.Domain.Catalog;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Inventory;
using PenguinPlank.Domain.Marketing;
using PenguinPlank.Domain.Markets;
using PenguinPlank.Domain.Production;
using PenguinPlank.Domain.Wholesale;
using PenguinPlank.Infrastructure.Marketing;
using PenguinPlank.Infrastructure.Persistence;

namespace IntegrationTests.Marketing;

/// <summary>
/// Proves private values never reach the public facts. Each private column is seeded with a recognizable value and the
/// facts, serialized the way a draft snapshot is, must contain none of them.
/// </summary>
[Collection(SqlServerDatabaseTestGroup.Name)]
public sealed class SocialSentinelTests
{
    private const string SentinelNumber = "SENTINEL-ORDER-123";
    private const string SentinelBuyer = "SENTINEL-BUYER";
    private const string SentinelNote = "SENTINEL-NOTE";
    private const string SentinelFile = "SENTINEL-CNC.c2d";

    private readonly SqlServerDatabaseFixture _fixture;

    public SocialSentinelTests(SqlServerDatabaseFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task ReadAsync_WholesaleBatchWithPrivateData_FactsContainNoSentinelAsync()
    {
        Product product = SocialSeed.NewProduct("Cherry cutting board");
        product.InternalNotes = SentinelNote + "-PRODUCT";
        ProductVariant variant = SocialSeed.NewVariant(product.Id);
        variant.RetailPrice = 1234.56m;
        variant.WholesalePrice = 654.32m;
        ChannelListing listing = SocialSeed.NewListing(variant.Id, "Shopify", "https://shop.example/products/board");
        listing.ExternalId = "SENTINEL-EXTERNAL-ID";
        ProductionWorkflow workflow = SocialSeed.NewWorkflow();
        WorkflowStage[] stages = SocialSeed.NewStages(workflow.Id, "Glue-up", "Sand");
        Event linkedEvent = SocialSeed.NewEvent("SENTINEL-LINKED-EVENT");
        linkedEvent.Notes = SentinelNote + "-EVENT";
        FaireOrder order = new()
        {
            Id = Guid.NewGuid(),
            Source = OrderSource.Faire,
            OrderNumber = SentinelNumber,
            OrderDate = new DateOnly(2026, 11, 20),
            ShipDate = new DateOnly(2026, 12, 20),
            RetailerName = SentinelBuyer,
            CreatedAtUtc = SocialSeed.Now,
            UpdatedAtUtc = SocialSeed.Now,
        };
        ProductionBatch batch = SocialSeed.NewBatch(workflow.Id, variant.Id);
        batch.SourceOrderChannel = "Faire";
        batch.SourceOrderId = order.Id;
        batch.SourceOrderNumber = SentinelNumber;
        batch.EventId = linkedEvent.Id;
        batch.CancelReason = SentinelNote + "-CANCEL";
        ProductionBatchLine line = SocialSeed.NewLine(batch.Id, variant.Id, 6, stages[0].Id);
        line.ScrapReason = SentinelNote + "-SCRAP";
        Location location = new()
        {
            Id = Guid.NewGuid(),
            LocationCode = $"SENT-{Guid.NewGuid():N}",
            Name = "Sentinel shelf",
            Type = LocationType.Workshop,
            CreatedAtUtc = SocialSeed.Now,
            UpdatedAtUtc = SocialSeed.Now,
        };
        InventoryBalance cost = new()
        {
            Id = Guid.NewGuid(),
            VariantId = variant.Id,
            LocationId = location.Id,
            Quantity = 3,
            UnitCost = 7777.77m,
            TotalCost = 23333.31m,
            CreatedAtUtc = SocialSeed.Now,
            UpdatedAtUtc = SocialSeed.Now,
        };
        ProductionAttachment attachment = new()
        {
            Id = Guid.NewGuid(),
            Kind = AttachmentKind.Design,
            Title = SentinelFile,
            ProductId = product.Id,
            WorkflowStageId = stages[0].Id,
            ProductionWorkflowId = workflow.Id,
            CreatedAtUtc = SocialSeed.Now,
            UpdatedAtUtc = SocialSeed.Now,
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
            CreatedAtUtc = SocialSeed.Now,
            UpdatedAtUtc = SocialSeed.Now,
        };
        BatchAttachmentAssignment assignment = new()
        {
            Id = Guid.NewGuid(),
            ProductionBatchId = batch.Id,
            ProductionAttachmentId = attachment.Id,
            ProductionAttachmentVersionId = version.Id,
            IsExplicit = true,
            CreatedAtUtc = SocialSeed.Now,
            UpdatedAtUtc = SocialSeed.Now,
        };
        await using (PenguinPlankDbContext context = _fixture.CreateContext())
        {
            context.AddRange(product, variant, workflow, linkedEvent, order, location);
            context.AddRange(stages);
            await context.SaveChangesAsync();
            context.AddRange(listing, batch, cost, attachment);
            await context.SaveChangesAsync();
            context.AddRange(line, version);
            await context.SaveChangesAsync();
            context.Add(assignment);
            await context.SaveChangesAsync();
        }

        try
        {
            Result<SocialSourceInfo> result = await ReadAsync(SocialSourceType.Batch, batch.Id);

            Assert.True(result.IsSuccess);
            Assert.Equal(
                new SocialPublicFacts(
                    ProductName: "Cherry cutting board",
                    StorefrontUrl: "https://shop.example/products/board",
                    StageLabel: "Glue-up"),
                result.Value.Facts);
            AssertNoPrivateText(SocialFactsSnapshotSerializer.Serialize(result.Value.Facts));
            AssertNoPrivateText(JsonSerializer.Serialize(result.Value));
        }
        finally
        {
            // The shared database's seed tests expect exactly one workshop location and no stock balances.
            await using PenguinPlankDbContext cleanup = _fixture.CreateContext();
            await cleanup.InventoryBalances.Where(b => b.Id == cost.Id).ExecuteDeleteAsync();
            await cleanup.Locations.Where(l => l.Id == location.Id).ExecuteDeleteAsync();
        }
    }

    [Fact]
    public async Task ReadAsync_EventWithFeesAndNotes_FactsContainNoneOfThemAsync()
    {
        var marketEvent = SocialSeed.NewEvent("Holiday Market");
        marketEvent.BoothFee = 987.65m;
        marketEvent.ApplicationFee = 123.45m;
        marketEvent.Notes = SentinelNote + "-EVENT";
        marketEvent.InternalDescription = "SENTINEL-INTERNAL-DESCRIPTION";
        marketEvent.PublicDescription = "SENTINEL-PUBLIC-DESCRIPTION";
        marketEvent.SetupNotes = "SENTINEL-SETUP";
        marketEvent.LoadOutNotes = "SENTINEL-LOADOUT";
        marketEvent.ApplicationStatus = "SENTINEL-APPLIED";
        marketEvent.Status = "SENTINEL-STATUS";
        await using (PenguinPlankDbContext context = _fixture.CreateContext())
        {
            context.Add(marketEvent);
            await context.SaveChangesAsync();
        }

        Result<SocialSourceInfo> result = await ReadAsync(SocialSourceType.Event, marketEvent.Id);

        Assert.Equal(
            new SocialPublicFacts(
                EventName: "Holiday Market",
                EventStartLocal: new DateTime(2026, 12, 12, 10, 0, 0, DateTimeKind.Unspecified),
                EventEndLocal: new DateTime(2026, 12, 12, 16, 0, 0, DateTimeKind.Unspecified),
                EventTimezone: "America/Los_Angeles",
                EventVenue: "Pier 39",
                EventAddress: "1 Beach St"),
            result.Value.Facts);
        string json = SocialFactsSnapshotSerializer.Serialize(result.Value.Facts) + JsonSerializer.Serialize(result.Value);
        Assert.DoesNotContain("SENTINEL", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("987", json, StringComparison.Ordinal);
        Assert.DoesNotContain("123.45", json, StringComparison.Ordinal);
    }

    private static void AssertNoPrivateText(string json)
    {
        Assert.DoesNotContain("SENTINEL", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(SentinelNumber, json, StringComparison.Ordinal);
        Assert.DoesNotContain(SentinelBuyer, json, StringComparison.Ordinal);
        Assert.DoesNotContain(SentinelFile, json, StringComparison.Ordinal);
        Assert.DoesNotContain("Faire", json, StringComparison.Ordinal);
        Assert.DoesNotContain("7777", json, StringComparison.Ordinal);
        Assert.DoesNotContain("1234.56", json, StringComparison.Ordinal);
        Assert.DoesNotContain("654.32", json, StringComparison.Ordinal);
    }

    private async Task<Result<SocialSourceInfo>> ReadAsync(SocialSourceType type, Guid id)
    {
        await using PenguinPlankDbContext context = _fixture.CreateContext();
        return await new EfSocialSourceReader(context).ReadAsync(type, id, null, CancellationToken.None);
    }
}
