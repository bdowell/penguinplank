using IntegrationTests.Persistence;
using PenguinPlank.Application.Marketing;
using PenguinPlank.Domain.Catalog;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Marketing;
using PenguinPlank.Domain.Production;
using PenguinPlank.Infrastructure.Marketing;
using PenguinPlank.Infrastructure.Persistence;

namespace IntegrationTests.Marketing;

/// <summary>The source reader against real SQL Server: allowed fields, storefront URL and batch stage rules.</summary>
[Collection(SqlServerDatabaseTestGroup.Name)]
public sealed class EfSocialSourceReaderTests
{
    private const string Shopify = "Shopify";

    private readonly SqlServerDatabaseFixture _fixture;

    public EfSocialSourceReaderTests(SqlServerDatabaseFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task ReadAsync_Event_ReturnsOnlyAllowedFactsInEventTimezoneAsync()
    {
        var marketEvent = SocialSeed.NewEvent("Holiday Market");
        marketEvent.Timezone = "America/New_York";
        marketEvent.StartDate = new DateTimeOffset(2026, 12, 12, 15, 0, 0, TimeSpan.Zero);
        marketEvent.EndDate = new DateTimeOffset(2026, 12, 12, 21, 0, 0, TimeSpan.Zero);
        await SaveAsync(marketEvent);

        Result<SocialSourceInfo> result = await ReadAsync(SocialSourceType.Event, marketEvent.Id);

        Assert.True(result.IsSuccess);
        Assert.Equal(
            new SocialPublicFacts(
                EventName: "Holiday Market",
                EventStartLocal: new DateTime(2026, 12, 12, 10, 0, 0, DateTimeKind.Unspecified),
                EventEndLocal: new DateTime(2026, 12, 12, 16, 0, 0, DateTimeKind.Unspecified),
                EventTimezone: "America/New_York",
                EventVenue: "Pier 39",
                EventAddress: "1 Beach St"),
            result.Value.Facts);
        Assert.Equal("Holiday Market", result.Value.SourceLabel);
        Assert.Equal(new DateOnly(2026, 12, 12), result.Value.DefaultTargetDate);
        Assert.Null(result.Value.VariantId);
        Assert.Null(result.Value.Facts.Availability);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("Mars/Phobos")]
    public async Task ReadAsync_EventWithoutUsableTimezone_UsesBusinessZoneAsync(string? timezone)
    {
        var marketEvent = SocialSeed.NewEvent();
        marketEvent.Timezone = timezone;
        marketEvent.Venue = "  ";
        marketEvent.Address = null;
        await SaveAsync(marketEvent);

        Result<SocialSourceInfo> result = await ReadAsync(SocialSourceType.Event, marketEvent.Id);

        Assert.Equal(LocalDateConverter.BusinessTimeZoneId, result.Value.Facts.EventTimezone);
        Assert.Equal(new DateTime(2026, 12, 12, 10, 0, 0, DateTimeKind.Unspecified), result.Value.Facts.EventStartLocal);
        Assert.Null(result.Value.Facts.EventVenue);
        Assert.Null(result.Value.Facts.EventAddress);
    }

    [Theory]
    [InlineData(SocialSourceType.Event)]
    [InlineData(SocialSourceType.Product)]
    [InlineData(SocialSourceType.Variant)]
    [InlineData(SocialSourceType.Batch)]
    public async Task ReadAsync_MissingSource_ReturnsNotFoundAsync(SocialSourceType type)
    {
        Result<SocialSourceInfo> result = await ReadAsync(type, Guid.NewGuid());

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorCode.NotFound, result.Error.Code);
    }

    [Fact]
    public async Task ReadAsync_ProductWithoutVariant_ReturnsNameAndNoVariantAsync()
    {
        Product product = SocialSeed.NewProduct("Walnut tray");
        ProductVariant variant = SocialSeed.NewVariant(product.Id);
        await SaveAsync(product, variant);

        Result<SocialSourceInfo> result = await ReadAsync(SocialSourceType.Product, product.Id);

        Assert.Equal(new SocialPublicFacts(ProductName: "Walnut tray"), result.Value.Facts);
        Assert.Equal("Walnut tray", result.Value.SourceLabel);
        Assert.Null(result.Value.DefaultTargetDate);
        Assert.Null(result.Value.VariantId);
    }

    [Fact]
    public async Task ReadAsync_ProductWithItsOwnVariant_ReturnsThatVariantAsync()
    {
        Product product = SocialSeed.NewProduct();
        ProductVariant variant = SocialSeed.NewVariant(product.Id);
        await SaveAsync(product, variant);

        Result<SocialSourceInfo> result = await ReadAsync(SocialSourceType.Product, product.Id, variant.Id);

        Assert.Equal(variant.Id, result.Value.VariantId);
    }

    [Fact]
    public async Task ReadAsync_ProductWithAnotherProductsVariant_ReturnsValidationAsync()
    {
        Product product = SocialSeed.NewProduct();
        Product other = SocialSeed.NewProduct("Other");
        ProductVariant otherVariant = SocialSeed.NewVariant(other.Id);
        await SaveAsync(product, other, otherVariant);

        Result<SocialSourceInfo> result = await ReadAsync(SocialSourceType.Product, product.Id, otherVariant.Id);

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorCode.Validation, result.Error.Code);
    }

    [Fact]
    public async Task ReadAsync_ProductWithInactiveVariant_ReturnsValidationAsync()
    {
        Product product = SocialSeed.NewProduct();
        ProductVariant inactive = SocialSeed.NewVariant(product.Id, active: false);
        await SaveAsync(product, inactive);

        Result<SocialSourceInfo> result = await ReadAsync(SocialSourceType.Product, product.Id, inactive.Id);

        Assert.Equal(ErrorCode.Validation, result.Error.Code);
    }

    [Fact]
    public async Task ReadAsync_Variant_ReturnsProductNameAndVariantAsync()
    {
        Product product = SocialSeed.NewProduct("Maple spoon");
        ProductVariant variant = SocialSeed.NewVariant(product.Id);
        await SaveAsync(product, variant);

        Result<SocialSourceInfo> result = await ReadAsync(SocialSourceType.Variant, variant.Id);

        Assert.Equal(new SocialPublicFacts(ProductName: "Maple spoon"), result.Value.Facts);
        Assert.Equal("Maple spoon", result.Value.SourceLabel);
        Assert.Equal(variant.Id, result.Value.VariantId);
    }

    [Fact]
    public async Task ReadAsync_VariantWithShopifyListing_UsesItsOwnListingBeforeTheProductsFirstAsync()
    {
        Product product = SocialSeed.NewProduct();
        ProductVariant first = SocialSeed.NewVariant(product.Id, Sku("A"));
        ProductVariant second = SocialSeed.NewVariant(product.Id, Sku("B"));
        await SaveAsync(
            product,
            first,
            second,
            SocialSeed.NewListing(first.Id, Shopify, "https://shop.example/products/first"),
            SocialSeed.NewListing(second.Id, "shopify", "https://shop.example/products/second"));

        Result<SocialSourceInfo> result = await ReadAsync(SocialSourceType.Variant, second.Id);

        Assert.Equal("https://shop.example/products/second", result.Value.Facts.StorefrontUrl);
    }

    [Fact]
    public async Task ReadAsync_ProductWithoutChosenVariant_UsesFirstListingBySkuAsync()
    {
        Product product = SocialSeed.NewProduct();
        ProductVariant later = SocialSeed.NewVariant(product.Id, Sku("Z"));
        ProductVariant earlier = SocialSeed.NewVariant(product.Id, Sku("A"));
        await SaveAsync(
            product,
            later,
            earlier,
            SocialSeed.NewListing(later.Id, Shopify, "https://shop.example/products/later"),
            SocialSeed.NewListing(earlier.Id, Shopify, "https://shop.example/products/earlier"));

        Result<SocialSourceInfo> result = await ReadAsync(SocialSourceType.Product, product.Id);

        Assert.Equal("https://shop.example/products/earlier", result.Value.Facts.StorefrontUrl);
    }

    [Fact]
    public async Task ReadAsync_VariantWithoutListing_FallsBackToProductListingAsync()
    {
        Product product = SocialSeed.NewProduct();
        ProductVariant bare = SocialSeed.NewVariant(product.Id, Sku("A"));
        ProductVariant listed = SocialSeed.NewVariant(product.Id, Sku("B"));
        await SaveAsync(product, bare, listed, SocialSeed.NewListing(listed.Id, Shopify, "https://shop.example/products/listed"));

        Result<SocialSourceInfo> result = await ReadAsync(SocialSourceType.Variant, bare.Id);

        Assert.Equal("https://shop.example/products/listed", result.Value.Facts.StorefrontUrl);
    }

    [Theory]
    [InlineData("Shopify", "http://shop.example/products/plain")]
    [InlineData("Shopify", "/products/relative")]
    [InlineData("Shopify", "javascript:alert(1)")]
    [InlineData("Shopify", "not a url")]
    [InlineData("Shopify", null)]
    [InlineData("Etsy", "https://etsy.example/listing/1")]
    public async Task ReadAsync_UnusableListing_GivesNoStorefrontUrlAsync(string channel, string? url)
    {
        Product product = SocialSeed.NewProduct();
        ProductVariant variant = SocialSeed.NewVariant(product.Id);
        await SaveAsync(product, variant, SocialSeed.NewListing(variant.Id, channel, url));

        Result<SocialSourceInfo> result = await ReadAsync(SocialSourceType.Variant, variant.Id);

        Assert.True(result.IsSuccess);
        Assert.Null(result.Value.Facts.StorefrontUrl);
    }

    [Fact]
    public async Task ReadAsync_ProductWithNoListings_GivesNoStorefrontUrlAsync()
    {
        Product product = SocialSeed.NewProduct();
        await SaveAsync(product, SocialSeed.NewVariant(product.Id));

        Result<SocialSourceInfo> result = await ReadAsync(SocialSourceType.Product, product.Id);

        Assert.Null(result.Value.Facts.StorefrontUrl);
    }

    [Fact]
    public async Task ReadAsync_Batch_ReturnsBatchVariantProductNameAndStageAsync()
    {
        BatchSeed seed = await SeedBatchAsync(["Glue-up", "Cure", "Sand"], (4, 1, "InProgress"));

        Result<SocialSourceInfo> result = await ReadAsync(SocialSourceType.Batch, seed.Batch.Id);

        Assert.Equal(new SocialPublicFacts(ProductName: seed.Product.Name, StageLabel: "Cure"), result.Value.Facts);
        Assert.Equal(seed.Product.Name, result.Value.SourceLabel);
        Assert.Equal(seed.Variant.Id, result.Value.VariantId);
        Assert.Null(result.Value.DefaultTargetDate);
    }

    [Fact]
    public async Task ReadAsync_Batch_OpenLineWithMostUnitsDecidesStageAsync()
    {
        BatchSeed seed = await SeedBatchAsync(
            ["Glue-up", "Cure", "Sand"],
            (3, 0, "InProgress"),
            (5, 1, "InProgress"),
            (9, 2, "Completed"),
            (8, 2, "Split"),
            (7, 2, "Canceled"));

        Result<SocialSourceInfo> result = await ReadAsync(SocialSourceType.Batch, seed.Batch.Id);

        Assert.Equal("Cure", result.Value.Facts.StageLabel);
    }

    [Fact]
    public async Task ReadAsync_Batch_TiedLinesUseTheEarlierWorkflowStageAsync()
    {
        BatchSeed seed = await SeedBatchAsync(["Glue-up", "Cure", "Sand"], (4, 2, "InProgress"), (4, 0, "InProgress"), (4, 1, "InProgress"));

        Result<SocialSourceInfo> result = await ReadAsync(SocialSourceType.Batch, seed.Batch.Id);

        Assert.Equal("Glue-up", result.Value.Facts.StageLabel);
    }

    [Fact]
    public async Task ReadAsync_Batch_LargestLineNotStarted_HasNoStageLabelAsync()
    {
        BatchSeed seed = await SeedBatchAsync(["Glue-up", "Cure"], (6, null, "InProgress"), (2, 1, "InProgress"));

        Result<SocialSourceInfo> result = await ReadAsync(SocialSourceType.Batch, seed.Batch.Id);

        Assert.True(result.IsSuccess);
        Assert.Null(result.Value.Facts.StageLabel);
    }

    [Fact]
    public async Task ReadAsync_CompletedBatch_HasNoStageLabelAsync()
    {
        BatchSeed seed = await SeedBatchAsync(["Glue-up", "Cure"], "Completed", (5, 1, "Completed"));

        Result<SocialSourceInfo> result = await ReadAsync(SocialSourceType.Batch, seed.Batch.Id);

        Assert.True(result.IsSuccess);
        Assert.Null(result.Value.Facts.StageLabel);
        Assert.Equal(seed.Product.Name, result.Value.Facts.ProductName);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ReadAsync_CanceledBatch_ReturnsNotFoundAsync(bool markedByTimestamp)
    {
        BatchSeed seed = await SeedBatchAsync(["Glue-up"], markedByTimestamp ? "InProgress" : "Canceled", (5, 0, "Canceled"));
        if (markedByTimestamp)
        {
            await using PenguinPlankDbContext context = _fixture.CreateContext();
            ProductionBatch tracked = context.ProductionBatches.Single(batch => batch.Id == seed.Batch.Id);
            tracked.CanceledAtUtc = SocialSeed.Now;
            await context.SaveChangesAsync();
        }

        Result<SocialSourceInfo> result = await ReadAsync(SocialSourceType.Batch, seed.Batch.Id);

        Assert.Equal(ErrorCode.NotFound, result.Error.Code);
    }

    [Fact]
    public async Task ReadAsync_BatchWithWorkflowSnapshot_UsesTheSnapshotStageNamesAsync()
    {
        BatchSeed seed = await SeedBatchAsync(["Glue-up", "Cure"], (4, 1, "InProgress"));
        WorkflowStage current = seed.Stages[1];
        var snapshot = new WorkflowSnapshot(
            seed.Workflow.Id,
            seed.Workflow.Name,
            [new WorkflowSnapshotStage(current.Id, "Curing (this job)", 0, 0)]);
        await using (PenguinPlankDbContext context = _fixture.CreateContext())
        {
            ProductionBatch tracked = context.ProductionBatches.Single(batch => batch.Id == seed.Batch.Id);
            tracked.WorkflowSnapshot = WorkflowSnapshotJson.Serialize(snapshot);
            await context.SaveChangesAsync();
        }

        Result<SocialSourceInfo> result = await ReadAsync(SocialSourceType.Batch, seed.Batch.Id);

        Assert.Equal("Curing (this job)", result.Value.Facts.StageLabel);
    }

    [Fact]
    public async Task ReadAsync_CanceledToken_ThrowsAsync()
    {
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();
        await using PenguinPlankDbContext context = _fixture.CreateContext();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            new EfSocialSourceReader(context).ReadAsync(SocialSourceType.Event, Guid.NewGuid(), null, cancellation.Token));
    }

    private static string Sku(string prefix) => $"{prefix}-{Guid.NewGuid():N}";

    private async Task<Result<SocialSourceInfo>> ReadAsync(SocialSourceType type, Guid id, Guid? variantId = null)
    {
        await using PenguinPlankDbContext context = _fixture.CreateContext();
        return await new EfSocialSourceReader(context).ReadAsync(type, id, variantId, CancellationToken.None);
    }

    private async Task SaveAsync(params object[] entities)
    {
        await using PenguinPlankDbContext context = _fixture.CreateContext();
        foreach (object entity in entities)
        {
            context.Add(entity);
        }

        await context.SaveChangesAsync();
    }

    private Task<BatchSeed> SeedBatchAsync(string[] stageNames, params (int Quantity, int? StageIndex, string Disposition)[] lines) =>
        SeedBatchAsync(stageNames, "InProgress", lines);

    private async Task<BatchSeed> SeedBatchAsync(
        string[] stageNames,
        string batchStatus,
        params (int Quantity, int? StageIndex, string Disposition)[] lines)
    {
        Product product = SocialSeed.NewProduct($"Board {Guid.NewGuid():N}");
        ProductVariant variant = SocialSeed.NewVariant(product.Id);
        ProductionWorkflow workflow = SocialSeed.NewWorkflow();
        WorkflowStage[] stages = SocialSeed.NewStages(workflow.Id, stageNames);
        ProductionBatch batch = SocialSeed.NewBatch(workflow.Id, variant.Id, batchStatus);
        await using PenguinPlankDbContext context = _fixture.CreateContext();
        context.AddRange(product, variant, workflow);
        context.AddRange(stages);
        context.Add(batch);
        await context.SaveChangesAsync();

        foreach ((int quantity, int? stageIndex, string disposition) in lines)
        {
            context.Add(SocialSeed.NewLine(batch.Id, variant.Id, quantity, stageIndex is { } index ? stages[index].Id : null, disposition));
        }

        await context.SaveChangesAsync();
        return new BatchSeed(product, variant, workflow, stages, batch);
    }

    private sealed record BatchSeed(
        Product Product,
        ProductVariant Variant,
        ProductionWorkflow Workflow,
        WorkflowStage[] Stages,
        ProductionBatch Batch);
}
