using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using PenguinPlank.Domain.Catalog;
using PenguinPlank.Domain.Inventory;
using PenguinPlank.Domain.Marketing;
using PenguinPlank.Domain.Markets;
using PenguinPlank.Domain.Production;
using PenguinPlank.Domain.Wholesale;
using PenguinPlank.Infrastructure.Persistence;
using PenguinPlank.Infrastructure.Persistence.ReferenceData;
using static IntegrationTests.Acceptance.SocialDraftApiHarness;
using static IntegrationTests.Marketing.SocialSeed;

namespace IntegrationTests.Acceptance;

/// <summary>
/// A wholesale batch carrying a buyer, an order, costs, notes and attachment names yields a behind-the-scenes draft with
/// none of them anywhere the API can show: the create response, the draft, the warnings, the library photo list, the
/// photo response headers, the zip entry names, and the rows stored for the draft.
/// </summary>
[Collection(AcceptanceApiTestGroup.Name)]
public sealed class SocialDraftSentinelAcceptanceTests(AcceptanceApiFactory factory)
{
    private const string SentinelOrder = "SENTINEL-ORDER-123";
    private const string SentinelBuyer = "SENTINEL-BUYER";
    private const string SentinelNote = "SENTINEL-NOTE";
    private const string SentinelFile = "SENTINEL-CNC.c2d";
    private const string SentinelClientName = "SENTINEL-CLIENT-PHOTO-NAME.png";

    private readonly SocialDraftApiHarness _harness = new(factory);

    [Fact]
    public async Task WholesaleBatchDraft_NoPrivateValueAppearsInAnyApiOutputOrStoredRowAsync()
    {
        Guid batchId = await SeedWholesaleBatchAsync();
        using HttpClient owner = await _harness.OwnerAsync();
        var seen = new StringBuilder();

        using HttpResponseMessage preview = await owner.GetAsync($"{Route}/preview?sourceType=Batch&sourceId={batchId}&template=BehindTheScenes");
        Assert.Equal(HttpStatusCode.OK, preview.StatusCode);
        seen.AppendLine(await preview.Content.ReadAsStringAsync());
        using HttpResponseMessage created = await SendJsonAsync(
            owner, HttpMethod.Post, Route, new { sourceType = "Batch", sourceId = batchId, template = "BehindTheScenes" }, idempotencyKey: Guid.NewGuid().ToString());
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        seen.AppendLine(await created.Content.ReadAsStringAsync());
        Guid draftId = (await ReadJsonAsync(created)).GetProperty("id").GetGuid();

        Guid photoId = (await UploadAsync(owner, draftId, (Png(4), SentinelClientName, "image/png")))[0];
        (JsonElement draft, _) = await GetDraftAsync(owner, draftId);
        seen.AppendLine(draft.GetRawText());
        using HttpResponseMessage warnings = await owner.GetAsync($"{Route}/{draftId}/warnings");
        seen.AppendLine(await warnings.Content.ReadAsStringAsync());
        using HttpResponseMessage library = await owner.GetAsync($"{Route}/{draftId}/library-photos");
        seen.AppendLine(await library.Content.ReadAsStringAsync());
        using HttpResponseMessage list = await owner.GetAsync($"{Route}?pageSize=200");
        seen.AppendLine(await list.Content.ReadAsStringAsync());
        using HttpResponseMessage photo = await owner.GetAsync($"{Route}/{draftId}/photos/{photoId}/content?download=true");
        seen.AppendLine(photo.Headers.ToString()).AppendLine(photo.Content.Headers.ToString());
        using HttpResponseMessage zip = await owner.GetAsync($"{Route}/{draftId}/photos.zip");
        seen.AppendLine(zip.Headers.ToString()).AppendLine(zip.Content.Headers.ToString());
        using (var archive = new ZipArchive(new MemoryStream(await zip.Content.ReadAsByteArrayAsync()), ZipArchiveMode.Read))
        {
            seen.AppendLine(string.Join('\n', archive.Entries.Select(entry => entry.FullName)));
        }

        await using (PenguinPlankDbContext context = factory.CreateContext())
        {
            SocialDraft row = await context.SocialDrafts.AsNoTracking().SingleAsync(item => item.Id == draftId);
            seen.AppendLine(JsonSerializer.Serialize(row));
            List<SocialDraftPhoto> photoRows = await context.SocialDraftPhotos.AsNoTracking().Where(item => item.SocialDraftId == draftId).ToListAsync();
            seen.AppendLine(JsonSerializer.Serialize(photoRows));
        }

        Assert.Equal(HttpStatusCode.OK, photo.StatusCode);
        Assert.Equal(HttpStatusCode.OK, zip.StatusCode);
        Assert.Contains("Cherry cutting board", draft.GetProperty("facebook").GetProperty("caption").GetString()!, StringComparison.Ordinal);
        Assert.Contains("Glue-up", draft.GetProperty("facebook").GetProperty("caption").GetString()!, StringComparison.Ordinal);
        AssertNoPrivateText(seen.ToString());
    }

    private static void AssertNoPrivateText(string text)
    {
        Assert.DoesNotContain("SENTINEL", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(SentinelOrder, text, StringComparison.Ordinal);
        Assert.DoesNotContain(SentinelBuyer, text, StringComparison.Ordinal);
        Assert.DoesNotContain(SentinelFile, text, StringComparison.Ordinal);
        Assert.DoesNotContain(SentinelClientName, text, StringComparison.Ordinal);
        Assert.DoesNotContain("Faire", text, StringComparison.Ordinal);
        Assert.DoesNotContain("7777.77", text, StringComparison.Ordinal);
        Assert.DoesNotContain("23333.31", text, StringComparison.Ordinal);
        Assert.DoesNotContain("1234.56", text, StringComparison.Ordinal);
        Assert.DoesNotContain("654.32", text, StringComparison.Ordinal);
    }

    private async Task<Guid> SeedWholesaleBatchAsync()
    {
        Product product = NewProduct("Cherry cutting board");
        product.InternalNotes = SentinelNote + "-PRODUCT";
        ProductVariant variant = NewVariant(product.Id);
        variant.RetailPrice = 1234.56m;
        variant.WholesalePrice = 654.32m;
        ChannelListing listing = NewListing(variant.Id, "Shopify", "https://shop.example/products/board");
        listing.ExternalId = "SENTINEL-EXTERNAL-ID";
        ProductionWorkflow workflow = NewWorkflow();
        WorkflowStage[] stages = NewStages(workflow.Id, "Glue-up", "Sand");
        Event linkedEvent = NewEvent("SENTINEL-LINKED-EVENT");
        linkedEvent.Notes = SentinelNote + "-EVENT";
        FaireOrder order = new()
        {
            Id = Guid.NewGuid(),
            Source = OrderSource.Faire,
            OrderNumber = SentinelOrder,
            OrderDate = new DateOnly(2026, 11, 20),
            ShipDate = new DateOnly(2026, 12, 20),
            RetailerName = SentinelBuyer,
            CreatedAtUtc = Now,
            UpdatedAtUtc = Now,
        };
        ProductionBatch batch = NewBatch(workflow.Id, variant.Id);
        batch.SourceOrderChannel = "Faire";
        batch.SourceOrderId = order.Id;
        batch.SourceOrderNumber = SentinelOrder;
        batch.EventId = linkedEvent.Id;
        batch.CancelReason = SentinelNote + "-CANCEL";
        ProductionBatchLine line = NewLine(batch.Id, variant.Id, 6, stages[0].Id);
        line.ScrapReason = SentinelNote + "-SCRAP";
        InventoryBalance cost = new()
        {
            Id = Guid.NewGuid(),
            VariantId = variant.Id,
            LocationId = PhaseBReferenceData.WorkshopLocationId,
            Quantity = 3,
            UnitCost = 7777.77m,
            TotalCost = 23333.31m,
            CreatedAtUtc = Now,
            UpdatedAtUtc = Now,
        };
        ProductionAttachment attachment = new()
        {
            Id = Guid.NewGuid(),
            Kind = AttachmentKind.Design,
            Title = SentinelFile,
            ProductId = product.Id,
            WorkflowStageId = stages[0].Id,
            ProductionWorkflowId = workflow.Id,
            CreatedAtUtc = Now,
            UpdatedAtUtc = Now,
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
            CreatedAtUtc = Now,
            UpdatedAtUtc = Now,
        };
        BatchAttachmentAssignment assignment = new()
        {
            Id = Guid.NewGuid(),
            ProductionBatchId = batch.Id,
            ProductionAttachmentId = attachment.Id,
            ProductionAttachmentVersionId = version.Id,
            IsExplicit = true,
            CreatedAtUtc = Now,
            UpdatedAtUtc = Now,
        };
        await using PenguinPlankDbContext context = factory.CreateContext();
        context.AddRange(product, variant, workflow, linkedEvent, order);
        context.AddRange(stages);
        await context.SaveChangesAsync();
        context.AddRange(listing, batch, cost, attachment);
        await context.SaveChangesAsync();
        context.AddRange(line, version);
        await context.SaveChangesAsync();
        context.Add(assignment);
        await context.SaveChangesAsync();
        return batch.Id;
    }
}
