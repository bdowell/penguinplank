using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using PenguinPlank.Domain.Catalog;
using PenguinPlank.Domain.Production;
using PenguinPlank.Infrastructure.Persistence;

namespace IntegrationTests.Acceptance;

/// <summary>
/// CNC design files and SOPs end to end: upload through the API into the real file store and SQL Server, resolution when a
/// batch is created, versions kept for existing batches, explicit batch updates, archive, staff read-only access and upload
/// validation.
/// </summary>
[Collection(AcceptanceApiTestGroup.Name)]
public sealed partial class ProductionAttachmentApiTests(AcceptanceApiFactory factory)
{
    private const string Route = "/api/v1/production-attachments";
    private const string BatchRoute = "/api/v1/production-batches";
    private const string Password = "Staff!Member#2025";
    private static readonly byte[] s_c2d = [.. Encoding.ASCII.GetBytes("SQLite format 3\0"), .. new byte[64]];
    private static readonly byte[] s_svg = Encoding.UTF8.GetBytes("<svg xmlns=\"http://www.w3.org/2000/svg\"><path d=\"M0 0h10\"/></svg>");
    private static readonly byte[] s_pdf = Encoding.ASCII.GetBytes("%PDF-1.4\n1 0 obj<<>>endobj\ntrailer<<>>\n%%EOF");
    private static readonly byte[] s_markdown = Encoding.UTF8.GetBytes("# Glue-up\nClamp for one hour.");

    [Fact]
    public async Task NewBatches_TwoProductsSharingAWorkflowGetTheirOwnDesignsAndAVariantSetReplacesTheProductSetAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(factory);
        Setup setup = await SeedAsync(products: 2, variants: 2);
        Guid boardBody = await UploadAsync(owner, "Design", "Body cutout", "board-body.c2d", s_c2d, setup.Products[0].Id, null, setup.Cnc);
        Guid boardTop = await UploadAsync(owner, "Design", "Top cutout", "board-top.svg", s_svg, setup.Products[0].Id, null, setup.Cnc);
        Guid walnutBody = await UploadAsync(owner, "Design", "Body cutout", "walnut-body.c2d", s_c2d, setup.Products[0].Id, setup.Products[0].Variants[1], setup.Cnc);
        Guid trayBody = await UploadAsync(owner, "Design", "Body cutout", "tray-body.c2d", s_c2d, setup.Products[1].Id, null, setup.Cnc);

        Guid cherryBatch = await CreateBatchAsync(owner, setup.WorkflowId, setup.Products[0].Variants[0]);
        Guid walnutBatch = await CreateBatchAsync(owner, setup.WorkflowId, setup.Products[0].Variants[1]);
        Guid trayBatch = await CreateBatchAsync(owner, setup.WorkflowId, setup.Products[1].Variants[0]);

        Assert.Equal([boardBody, boardTop], await AssignedIdsAsync(owner, cherryBatch));
        // The variant has its own file at CNC cutout, so the product's files there do not apply to it.
        Assert.Equal([walnutBody], await AssignedIdsAsync(owner, walnutBatch));
        Assert.Equal([trayBody], await AssignedIdsAsync(owner, trayBatch));
        JsonElement walnut = await GetJsonAsync(owner, $"{BatchRoute}/{walnutBatch}/attachments");
        JsonElement overrideItem = Item(walnut, walnutBody);
        Assert.Equal("VariantStage", overrideItem.GetProperty("scope").GetString());
        Assert.Contains("WAL", overrideItem.GetProperty("attachment").GetProperty("variantLabel").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Sops_ProductWideProductStageAndSharedStage_AllReachTheBatchWithTheirScopesAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(factory);
        Setup setup = await SeedAsync(products: 1, variants: 1);
        Guid whole = await UploadAsync(owner, "Sop", "Complete procedure", "procedure.pdf", s_pdf, setup.Products[0].Id, null, null);
        Guid stage = await UploadAsync(owner, "Sop", "Glue-up instructions", "glue.md", s_markdown, setup.Products[0].Id, null, setup.Glue);
        Guid shared = await UploadAsync(owner, "Sop", "Clamp safety", "clamps.pdf", s_pdf, null, null, setup.Glue);

        Guid batch = await CreateBatchAsync(owner, setup.WorkflowId, setup.Products[0].Variants[0]);
        JsonElement view = await GetJsonAsync(owner, $"{BatchRoute}/{batch}/attachments");

        Assert.Equal("Product", Item(view, whole).GetProperty("scope").GetString());
        Assert.Equal("ProductStage", Item(view, stage).GetProperty("scope").GetString());
        Assert.Equal("SharedStage", Item(view, shared).GetProperty("scope").GetString());
        JsonElement workflowList = await GetJsonAsync(owner, $"{Route}?workflowId={setup.WorkflowId}");
        Assert.Equal([shared], workflowList.GetProperty("items").EnumerateArray().Select(item => item.GetProperty("attachmentId").GetGuid()));
    }

    [Fact]
    public async Task Replace_KeepsTheExistingBatchVersionAndAnExplicitUpdateIsRecordedAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(factory);
        Setup setup = await SeedAsync(products: 1, variants: 1);
        Guid design = await UploadAsync(owner, "Design", "Body cutout", "body-v1.c2d", s_c2d, setup.Products[0].Id, null, setup.Cnc);
        Guid batch = await CreateBatchAsync(owner, setup.WorkflowId, setup.Products[0].Variants[0]);
        JsonElement listed = Assert.Single((await GetJsonAsync(owner, $"{Route}?productId={setup.Products[0].Id}")).GetProperty("items").EnumerateArray());

        using (HttpResponseMessage replaced = await SendBytesAsync(owner, $"{Route}/{design}/versions?fileName=body-v2.c2d", s_c2d, listed.GetProperty("eTag").GetString()))
        {
            Assert.Equal(HttpStatusCode.NoContent, replaced.StatusCode);
        }

        // A stale version is refused rather than adding a third file.
        using (HttpResponseMessage stale = await SendBytesAsync(owner, $"{Route}/{design}/versions?fileName=body-v3.c2d", s_c2d, listed.GetProperty("eTag").GetString()))
        {
            Assert.Equal(HttpStatusCode.PreconditionFailed, stale.StatusCode);
        }

        JsonElement before = Item(await GetJsonAsync(owner, $"{BatchRoute}/{batch}/attachments"), design);
        Assert.Equal(1, before.GetProperty("assignedVersion").GetProperty("versionNumber").GetInt32());
        Assert.True(before.GetProperty("hasNewerVersion").GetBoolean());
        Assert.False(before.GetProperty("isExplicit").GetBoolean());
        Guid newBatch = await CreateBatchAsync(owner, setup.WorkflowId, setup.Products[0].Variants[0]);
        Assert.Equal(2, Item(await GetJsonAsync(owner, $"{BatchRoute}/{newBatch}/attachments"), design).GetProperty("assignedVersion").GetProperty("versionNumber").GetInt32());

        using (HttpResponseMessage updated = await SendJsonAsync(owner, HttpMethod.Put, $"{BatchRoute}/{batch}/attachments/{design}", new { versionId = (Guid?)null }, null))
        {
            Assert.Equal(HttpStatusCode.NoContent, updated.StatusCode);
        }

        JsonElement after = Item(await GetJsonAsync(owner, $"{BatchRoute}/{batch}/attachments"), design);
        Assert.Equal(2, after.GetProperty("assignedVersion").GetProperty("versionNumber").GetInt32());
        Assert.True(after.GetProperty("isExplicit").GetBoolean());
        await using PenguinPlankDbContext verify = factory.CreateContext();
        List<BatchAttachmentAssignment> history = await verify.BatchAttachmentAssignments.Where(item => item.ProductionBatchId == batch).OrderBy(item => item.CreatedAtUtc).ToListAsync();
        Assert.Equal(2, history.Count);
        Assert.NotNull(history[0].ReplacedAtUtc);
        Assert.Null(history[1].ReplacedAtUtc);
        Assert.NotNull(history[1].AssignedByUserId);
        Assert.Equal(2, await verify.ProductionAttachmentVersions.CountAsync(item => item.ProductionAttachmentId == design));
    }

    [Fact]
    public async Task Archive_StaysReadableForItsBatchButIsNotGivenToNewBatchesAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(factory);
        Setup setup = await SeedAsync(products: 1, variants: 1);
        Guid design = await UploadAsync(owner, "Design", "Body cutout", "body.c2d", s_c2d, setup.Products[0].Id, null, setup.Cnc);
        Guid batch = await CreateBatchAsync(owner, setup.WorkflowId, setup.Products[0].Variants[0]);
        JsonElement listed = Assert.Single((await GetJsonAsync(owner, $"{Route}?productId={setup.Products[0].Id}")).GetProperty("items").EnumerateArray());
        using (HttpResponseMessage archived = await SendJsonAsync(owner, HttpMethod.Put, $"{Route}/{design}", new { archived = true }, listed.GetProperty("eTag").GetString()))
        {
            Assert.Equal(HttpStatusCode.NoContent, archived.StatusCode);
        }

        JsonElement item = Item(await GetJsonAsync(owner, $"{BatchRoute}/{batch}/attachments"), design);
        Assert.True(item.GetProperty("attachment").GetProperty("isArchived").GetBoolean());
        Guid version = item.GetProperty("assignedVersion").GetProperty("versionId").GetGuid();
        using (HttpResponseMessage download = await owner.GetAsync($"{Route}/versions/{version}/content"))
        {
            Assert.Equal(HttpStatusCode.OK, download.StatusCode);
            Assert.Equal(s_c2d, await download.Content.ReadAsByteArrayAsync());
        }

        Assert.Empty((await GetJsonAsync(owner, $"{Route}?productId={setup.Products[0].Id}")).GetProperty("items").EnumerateArray());
        Guid later = await CreateBatchAsync(owner, setup.WorkflowId, setup.Products[0].Variants[0]);
        Assert.Empty(await AssignedIdsAsync(owner, later));
    }

    [Fact]
    public async Task Staff_CanListViewAndDownloadButNotChangeAttachmentsAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(factory);
        Setup setup = await SeedAsync(products: 1, variants: 1);
        Guid design = await UploadAsync(owner, "Design", "Top cutout", "top.svg", s_svg, setup.Products[0].Id, null, setup.Cnc);
        Guid sop = await UploadAsync(owner, "Sop", "Procedure", "procedure.pdf", s_pdf, setup.Products[0].Id, null, null);
        Guid batch = await CreateBatchAsync(owner, setup.WorkflowId, setup.Products[0].Variants[0]);
        using HttpClient staff = await AcceptanceApiSession.AuthenticateNewStaffAsync(factory, $"staff-{Guid.NewGuid():N}@penguinplank.test", Password);

        JsonElement list = await GetJsonAsync(staff, $"{Route}?productId={setup.Products[0].Id}");
        JsonElement svg = list.GetProperty("items").EnumerateArray().Single(item => item.GetProperty("attachmentId").GetGuid() == design);
        JsonElement pdf = list.GetProperty("items").EnumerateArray().Single(item => item.GetProperty("attachmentId").GetGuid() == sop);
        Guid svgVersion = svg.GetProperty("versions")[0].GetProperty("versionId").GetGuid();
        Guid pdfVersion = pdf.GetProperty("versions")[0].GetProperty("versionId").GetGuid();

        // SVG can carry script, so it is always a download, even when inline viewing is asked for.
        using (HttpResponseMessage svgDownload = await staff.GetAsync($"{Route}/versions/{svgVersion}/content?inline=true"))
        {
            Assert.Equal(HttpStatusCode.OK, svgDownload.StatusCode);
            Assert.Equal("attachment", svgDownload.Content.Headers.ContentDisposition?.DispositionType);
            Assert.Equal("application/octet-stream", svgDownload.Content.Headers.ContentType?.MediaType);
            Assert.Contains("nosniff", svgDownload.Headers.GetValues("X-Content-Type-Options"));
        }

        using (HttpResponseMessage pdfView = await staff.GetAsync($"{Route}/versions/{pdfVersion}/content?inline=true"))
        {
            Assert.Equal("inline", pdfView.Content.Headers.ContentDisposition?.DispositionType);
            Assert.Equal("application/pdf", pdfView.Content.Headers.ContentType?.MediaType);
        }

        Assert.Equal(HttpStatusCode.OK, (await staff.GetAsync($"{BatchRoute}/{batch}/attachments")).StatusCode);
        using HttpResponseMessage upload = await SendBytesAsync(staff, UploadUri("Sop", "Mine", "mine.pdf", setup.Products[0].Id, null, null), s_pdf, null);
        using HttpResponseMessage replace = await SendBytesAsync(staff, $"{Route}/{design}/versions?fileName=top.svg", s_svg, svg.GetProperty("eTag").GetString());
        using HttpResponseMessage rename = await SendJsonAsync(staff, HttpMethod.Put, $"{Route}/{design}", new { title = "Renamed" }, svg.GetProperty("eTag").GetString());
        using HttpResponseMessage assign = await SendJsonAsync(staff, HttpMethod.Put, $"{BatchRoute}/{batch}/attachments/{design}", new { versionId = (Guid?)null }, null);
        Assert.Equal(HttpStatusCode.Forbidden, upload.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, replace.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, rename.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, assign.StatusCode);
    }

    [Fact]
    public async Task InvalidUploads_AreRejectedWithAReasonAndLeaveNoRecordOrFileAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(factory);
        Setup setup = await SeedAsync(products: 1, variants: 1);
        Guid product = setup.Products[0].Id;
        string folder = Path.Combine(factory.MediaRootPath, "attachments");
        int filesBefore = Directory.Exists(folder) ? Directory.GetFiles(folder).Length : 0;

        (string Detail, HttpStatusCode Status) toolpath = await RejectedAsync(owner, UploadUri("Design", "Toolpath", "body.nc", product, null, setup.Cnc), Encoding.ASCII.GetBytes("G0 X0 Y0"));
        (string Detail, HttpStatusCode Status) disguised = await RejectedAsync(owner, UploadUri("Design", "Fake", "body.c2d", product, null, setup.Cnc), Encoding.ASCII.GetBytes("MZ\x90\0not a design"));
        (string Detail, HttpStatusCode Status) oversized = await RejectedAsync(owner, UploadUri("Sop", "Big", "big.pdf", product, null, null), [.. s_pdf, .. new byte[70_000]]);
        (string Detail, HttpStatusCode Status) noStage = await RejectedAsync(owner, UploadUri("Design", "No stage", "body.c2d", product, null, null), s_c2d);

        Assert.Contains(".c2d", toolpath.Detail, StringComparison.Ordinal);
        Assert.Contains("program", disguised.Detail, StringComparison.Ordinal);
        Assert.Contains("64 KB limit", oversized.Detail, StringComparison.Ordinal);
        Assert.Contains("stage", noStage.Detail, StringComparison.Ordinal);
        Assert.All([toolpath.Status, disguised.Status, noStage.Status], status => Assert.Equal(HttpStatusCode.BadRequest, status));
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, oversized.Status);
        await using PenguinPlankDbContext verify = factory.CreateContext();
        Assert.False(await verify.ProductionAttachments.AnyAsync(item => item.ProductId == product));
        Assert.Equal(filesBefore, Directory.Exists(folder) ? Directory.GetFiles(folder).Length : 0);
    }

    [Fact]
    public async Task BatchMadeBeforeAttachments_ShowsNoneAssignedUntilTheOwnerAssignsThemAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(factory);
        Setup setup = await SeedAsync(products: 1, variants: 1);
        Guid batch = await CreateBatchAsync(owner, setup.WorkflowId, setup.Products[0].Variants[0]);
        Guid design = await UploadAsync(owner, "Design", "Body cutout", "body.c2d", s_c2d, setup.Products[0].Id, null, setup.Cnc);

        JsonElement before = await GetJsonAsync(owner, $"{BatchRoute}/{batch}/attachments");
        Assert.False(before.GetProperty("hasAssignments").GetBoolean());
        Assert.Equal(JsonValueKind.Null, Item(before, design).GetProperty("assignedVersion").ValueKind);

        using HttpResponseMessage assigned = await SendJsonAsync(owner, HttpMethod.Post, $"{BatchRoute}/{batch}/attachments/assign-current", null, null);
        Assert.Equal(HttpStatusCode.OK, assigned.StatusCode);
        Assert.Equal(1, (await ReadJsonAsync(assigned)).GetProperty("assigned").GetInt32());
        Assert.Equal([design], await AssignedIdsAsync(owner, batch));
    }

    private static JsonElement Item(JsonElement batch, Guid attachmentId) =>
        batch.GetProperty("items").EnumerateArray().Single(item => item.GetProperty("attachment").GetProperty("attachmentId").GetGuid() == attachmentId);

    private static async Task<Guid[]> AssignedIdsAsync(HttpClient client, Guid batchId)
    {
        JsonElement view = await GetJsonAsync(client, $"{BatchRoute}/{batchId}/attachments");
        return
        [
            .. view.GetProperty("items").EnumerateArray()
                .Where(item => item.GetProperty("assignedVersion").ValueKind != JsonValueKind.Null)
                .Select(item => item.GetProperty("attachment"))
                .OrderBy(item => item.GetProperty("title").GetString(), StringComparer.Ordinal)
                .Select(item => item.GetProperty("attachmentId").GetGuid()),
        ];
    }

    private static string UploadUri(string kind, string title, string fileName, Guid? productId, Guid? variantId, Guid? stageId)
    {
        var query = new List<string> { $"kind={kind}", $"title={Uri.EscapeDataString(title)}", $"fileName={Uri.EscapeDataString(fileName)}" };
        if (productId is Guid product)
        {
            query.Add($"productId={product}");
        }

        if (variantId is Guid variant)
        {
            query.Add($"variantId={variant}");
        }

        if (stageId is Guid stage)
        {
            query.Add($"stageId={stage}");
        }

        return $"{Route}?{string.Join('&', query)}";
    }

    private static async Task<Guid> UploadAsync(HttpClient owner, string kind, string title, string fileName, byte[] content, Guid? productId, Guid? variantId, Guid? stageId)
    {
        using HttpResponseMessage response = await SendBytesAsync(owner, UploadUri(kind, title, fileName, productId, variantId, stageId), content, null);
        Assert.True(response.StatusCode == HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        return (await ReadJsonAsync(response)).GetProperty("attachmentId").GetGuid();
    }

    private static async Task<(string Detail, HttpStatusCode Status)> RejectedAsync(HttpClient owner, string uri, byte[] content)
    {
        using HttpResponseMessage response = await SendBytesAsync(owner, uri, content, null);
        string detail = (await ReadJsonAsync(response)).TryGetProperty("detail", out JsonElement value) ? value.GetString() ?? string.Empty : string.Empty;
        return (detail, response.StatusCode);
    }

    private static async Task<HttpResponseMessage> SendBytesAsync(HttpClient client, string uri, byte[] content, string? ifMatch)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, uri) { Content = new ByteArrayContent(content) };
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        request.Headers.Add("X-CSRF-TOKEN", await AcceptanceApiSession.FetchCsrfTokenAsync(client));
        if (ifMatch is not null)
        {
            request.Headers.TryAddWithoutValidation("If-Match", ifMatch);
        }

        return await client.SendAsync(request);
    }

    private static async Task<HttpResponseMessage> SendJsonAsync(HttpClient client, HttpMethod method, string uri, object? body, string? ifMatch)
    {
        using var request = new HttpRequestMessage(method, uri);
        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        request.Headers.Add("X-CSRF-TOKEN", await AcceptanceApiSession.FetchCsrfTokenAsync(client));
        request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        if (ifMatch is not null)
        {
            request.Headers.TryAddWithoutValidation("If-Match", ifMatch);
        }

        return await client.SendAsync(request);
    }

    private static async Task<Guid> CreateBatchAsync(HttpClient owner, Guid workflowId, Guid variantId)
    {
        using HttpResponseMessage created = await SendJsonAsync(owner, HttpMethod.Post, BatchRoute, new
        {
            workflowId,
            targetDate = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(7).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            priority = 1,
            lines = new[] { new { variantId, quantity = 2 } },
        }, null);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        return (await ReadJsonAsync(created)).GetProperty("id").GetGuid();
    }

    private async Task<Setup> SeedAsync(int products, int variants)
    {
        string token = Guid.NewGuid().ToString("N")[..8];
        var workflow = new ProductionWorkflow { Id = Guid.NewGuid(), Name = $"Attach-{token}", ActiveFlag = true };
        var cnc = new WorkflowStage { Id = Guid.NewGuid(), ProductionWorkflowId = workflow.Id, Name = "CNC cutout", SequenceOrder = 0 };
        var glue = new WorkflowStage { Id = Guid.NewGuid(), ProductionWorkflowId = workflow.Id, Name = "Glue-up", SequenceOrder = 1 };
        var seeded = new List<SeededProduct>();
        await using PenguinPlankDbContext context = factory.CreateContext();
        context.ProductionWorkflows.Add(workflow);
        context.WorkflowStages.AddRange(cnc, glue);
        string[] woods = ["CH", "WAL", "MAP"];
        for (int p = 0; p < products; p++)
        {
            var product = new Product { Id = Guid.NewGuid(), Name = $"Board {p} {token}", PublicationState = PublicationState.Draft, ActiveFlag = true };
            context.Products.Add(product);
            var ids = new List<Guid>();
            for (int v = 0; v < variants; v++)
            {
                var variant = new ProductVariant
                {
                    Id = Guid.NewGuid(),
                    ProductId = product.Id,
                    Sku = $"AT-{token}-{p}-{woods[v]}",
                    Name = woods[v],
                    TrackingMode = TrackingMode.Quantity,
                    UnitOfMeasure = "each",
                    ActiveFlag = true,
                };
                context.ProductVariants.Add(variant);
                ids.Add(variant.Id);
            }

            seeded.Add(new SeededProduct(product.Id, ids));
        }

        await context.SaveChangesAsync();
        return new Setup(workflow.Id, cnc.Id, glue.Id, seeded);
    }

    private static async Task<JsonElement> GetJsonAsync(HttpClient client, string uri)
    {
        using HttpResponseMessage response = await client.GetAsync(uri);
        Assert.True(response.StatusCode == HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        return await ReadJsonAsync(response);
    }

    private static async Task<JsonElement> ReadJsonAsync(HttpResponseMessage response)
    {
        await using Stream stream = await response.Content.ReadAsStreamAsync();
        using JsonDocument document = await JsonDocument.ParseAsync(stream);
        return document.RootElement.Clone();
    }

    private sealed record SeededProduct(Guid Id, List<Guid> Variants);

    private sealed record Setup(Guid WorkflowId, Guid Cnc, Guid Glue, List<SeededProduct> Products);
}
