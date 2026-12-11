using System.Net;
using System.Text;
using System.Text.Json;

namespace IntegrationTests.Acceptance;

/// <summary>
/// Shared CNC design files on workflow stages: Vectric upload and download, optional use, the variant, then product, then
/// shared precedence, stable stage ids across rename and reorder, and kept batch versions.
/// </summary>
public sealed partial class ProductionAttachmentApiTests
{
    private const string WorkflowRoute = "/api/v1/production-workflows";

    // Vectric files have no published signature; any content that is not a program or a web page is accepted.
    private static readonly byte[] s_crv = [.. Encoding.ASCII.GetBytes("VCarve Pro design"), 0, 1, 2, 3, 0xFE, 0xED];
    private static readonly byte[] s_crv3d = [.. Encoding.ASCII.GetBytes("Aspire 3D design"), 9, 8, 7, 0xCA, 0xFE];

    [Fact]
    public async Task SharedVectricDesign_UploadsDownloadsForStaffAndIsOwnerOnlyToChangeAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(factory);
        Setup setup = await SeedAsync(products: 1, variants: 1);
        Guid body = await UploadAsync(owner, "Design", "Body cutout", "body.crv", s_crv, null, null, setup.Cnc);
        Guid top = await UploadAsync(owner, "Design", "Top cutout", "top.crv3d", s_crv3d, null, null, setup.Cnc);
        Guid sop = await UploadAsync(owner, "Sop", "Clamp safety", "clamps.pdf", s_pdf, null, null, setup.Glue);

        JsonElement list = await GetJsonAsync(owner, $"{Route}?workflowId={setup.WorkflowId}");
        JsonElement[] items = [.. list.GetProperty("items").EnumerateArray()];
        Assert.Equal(new[] { body, top, sop }.Order(), items.Select(item => item.GetProperty("attachmentId").GetGuid()).Order());
        JsonElement bodyItem = items.Single(item => item.GetProperty("attachmentId").GetGuid() == body);
        Assert.Equal(("Design", "SharedStage", "CNC cutout"), (bodyItem.GetProperty("kind").GetString(), bodyItem.GetProperty("scope").GetString(), bodyItem.GetProperty("stageName").GetString()));
        Assert.Contains(".crv3d", list.GetProperty("designExtensions").EnumerateArray().Select(item => item.GetString()));
        Assert.Contains(".c2d", list.GetProperty("designExtensions").EnumerateArray().Select(item => item.GetString()));

        using HttpClient staff = await AcceptanceApiSession.AuthenticateNewStaffAsync(factory, $"staff-{Guid.NewGuid():N}@penguinplank.test", Password);
        Guid version = bodyItem.GetProperty("versions")[0].GetProperty("versionId").GetGuid();
        using (HttpResponseMessage download = await staff.GetAsync($"{Route}/versions/{version}/content"))
        {
            Assert.Equal(HttpStatusCode.OK, download.StatusCode);
            Assert.Equal("attachment", download.Content.Headers.ContentDisposition?.DispositionType);
            Assert.Contains("body.crv", download.Content.Headers.ContentDisposition!.ToString(), StringComparison.Ordinal);
            Assert.Equal(s_crv, await download.Content.ReadAsByteArrayAsync());
        }

        using HttpResponseMessage staffUpload = await SendBytesAsync(staff, UploadUri("Design", "Mine", "mine.crv", null, null, setup.Cnc), s_crv, null);
        using HttpResponseMessage staffReplace = await SendBytesAsync(staff, $"{Route}/{body}/versions?fileName=body.crv", s_crv, bodyItem.GetProperty("eTag").GetString());
        using HttpResponseMessage staffArchive = await SendJsonAsync(staff, HttpMethod.Put, $"{Route}/{body}", new { archived = true }, bodyItem.GetProperty("eTag").GetString());
        Assert.Equal(HttpStatusCode.Forbidden, staffUpload.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, staffReplace.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, staffArchive.StatusCode);

        // A shared design file still has to be an accepted design format, within the size limit.
        (string toolpathDetail, HttpStatusCode toolpath) = await RejectedAsync(owner, UploadUri("Design", "Toolpath", "body.nc", null, null, setup.Cnc), Encoding.ASCII.GetBytes("G0 X0"));
        (_, HttpStatusCode oversized) = await RejectedAsync(owner, UploadUri("Design", "Big", "big.crv", null, null, setup.Cnc), [.. s_crv, .. new byte[70_000]]);
        (string variantDetail, HttpStatusCode variantOnly) = await RejectedAsync(owner, UploadUri("Design", "Variant", "v.crv", null, setup.Products[0].Variants[0], setup.Cnc), s_crv);
        Assert.Equal(HttpStatusCode.BadRequest, toolpath);
        Assert.Contains(".crv", toolpathDetail, StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, oversized);
        Assert.Equal(HttpStatusCode.BadRequest, variantOnly);
        Assert.Contains("product", variantDetail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SharedDesigns_ApplyUnlessAProductOrVariantHasItsOwnFilesForTheStageAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(factory);
        Setup setup = await SeedAsync(products: 2, variants: 2);
        Guid sharedBody = await UploadAsync(owner, "Design", "Body cutout", "body.crv", s_crv, null, null, setup.Cnc);
        Guid sharedTop = await UploadAsync(owner, "Design", "Top cutout", "top.c2d", s_c2d, null, null, setup.Cnc);
        Guid productBody = await UploadAsync(owner, "Design", "Body cutout", "board-body.crv", s_crv, setup.Products[0].Id, null, setup.Cnc);
        Guid walnutBody = await UploadAsync(owner, "Design", "Walnut body", "walnut.crv3d", s_crv3d, setup.Products[0].Id, setup.Products[0].Variants[1], setup.Cnc);

        Guid cherry = await CreateBatchAsync(owner, setup.WorkflowId, setup.Products[0].Variants[0]);
        Guid walnut = await CreateBatchAsync(owner, setup.WorkflowId, setup.Products[0].Variants[1]);
        Guid tray = await CreateBatchAsync(owner, setup.WorkflowId, setup.Products[1].Variants[0]);

        Assert.Equal([productBody], await AssignedIdsAsync(owner, cherry));
        Assert.Equal([walnutBody], await AssignedIdsAsync(owner, walnut));
        Assert.Equal([sharedBody, sharedTop], await AssignedIdsAsync(owner, tray));
        Assert.Equal("ProductStage", Item(await GetJsonAsync(owner, $"{BatchRoute}/{cherry}/attachments"), productBody).GetProperty("scope").GetString());
        Assert.Equal("VariantStage", Item(await GetJsonAsync(owner, $"{BatchRoute}/{walnut}/attachments"), walnutBody).GetProperty("scope").GetString());
        JsonElement trayView = await GetJsonAsync(owner, $"{BatchRoute}/{tray}/attachments");
        Assert.All(trayView.GetProperty("items").EnumerateArray(), item => Assert.Equal("SharedStage", item.GetProperty("scope").GetString()));

        // Archiving the product's own file makes its batches fall back to the shared files; the batch that has it keeps it.
        JsonElement productItem = (await GetJsonAsync(owner, $"{Route}?productId={setup.Products[0].Id}")).GetProperty("items").EnumerateArray()
            .Single(item => item.GetProperty("attachmentId").GetGuid() == productBody);
        using (HttpResponseMessage archived = await SendJsonAsync(owner, HttpMethod.Put, $"{Route}/{productBody}", new { archived = true }, productItem.GetProperty("eTag").GetString()))
        {
            Assert.Equal(HttpStatusCode.NoContent, archived.StatusCode);
        }

        Guid later = await CreateBatchAsync(owner, setup.WorkflowId, setup.Products[0].Variants[0]);
        Assert.Equal([sharedBody, sharedTop], await AssignedIdsAsync(owner, later));
        JsonElement kept = Item(await GetJsonAsync(owner, $"{BatchRoute}/{cherry}/attachments"), productBody);
        Assert.NotEqual(JsonValueKind.Null, kept.GetProperty("assignedVersion").ValueKind);
        Assert.False(kept.GetProperty("applies").GetBoolean());
    }

    [Fact]
    public async Task ReplacingASharedDesign_KeepsExistingBatchVersionsUntilAnOwnerUpdatesThemAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(factory);
        Setup setup = await SeedAsync(products: 1, variants: 1);
        Guid before = await CreateBatchAsync(owner, setup.WorkflowId, setup.Products[0].Variants[0]);
        Guid shared = await UploadAsync(owner, "Design", "Body cutout", "body-v1.crv", s_crv, null, null, setup.Cnc);
        Guid batch = await CreateBatchAsync(owner, setup.WorkflowId, setup.Products[0].Variants[0]);
        JsonElement listed = Assert.Single((await GetJsonAsync(owner, $"{Route}?workflowId={setup.WorkflowId}")).GetProperty("items").EnumerateArray());

        using (HttpResponseMessage replaced = await SendBytesAsync(owner, $"{Route}/{shared}/versions?fileName=body-v2.crv", s_crv3d[..^1], listed.GetProperty("eTag").GetString()))
        {
            Assert.Equal(HttpStatusCode.NoContent, replaced.StatusCode);
        }

        JsonElement kept = Item(await GetJsonAsync(owner, $"{BatchRoute}/{batch}/attachments"), shared);
        Assert.Equal(1, kept.GetProperty("assignedVersion").GetProperty("versionNumber").GetInt32());
        Assert.True(kept.GetProperty("hasNewerVersion").GetBoolean());
        Guid newer = await CreateBatchAsync(owner, setup.WorkflowId, setup.Products[0].Variants[0]);
        Assert.Equal(2, Item(await GetJsonAsync(owner, $"{BatchRoute}/{newer}/attachments"), shared).GetProperty("assignedVersion").GetProperty("versionNumber").GetInt32());

        using (HttpResponseMessage updated = await SendJsonAsync(owner, HttpMethod.Put, $"{BatchRoute}/{batch}/attachments/{shared}", new { versionId = (Guid?)null }, null))
        {
            Assert.Equal(HttpStatusCode.NoContent, updated.StatusCode);
        }

        Assert.Equal(2, Item(await GetJsonAsync(owner, $"{BatchRoute}/{batch}/attachments"), shared).GetProperty("assignedVersion").GetProperty("versionNumber").GetInt32());

        // The batch made before the shared file existed has none until the owner assigns the current files.
        Assert.Equal(JsonValueKind.Null, Item(await GetJsonAsync(owner, $"{BatchRoute}/{before}/attachments"), shared).GetProperty("assignedVersion").ValueKind);
        using (HttpResponseMessage assigned = await SendJsonAsync(owner, HttpMethod.Post, $"{BatchRoute}/{before}/attachments/assign-current", null, null))
        {
            Assert.Equal(1, (await ReadJsonAsync(assigned)).GetProperty("assigned").GetInt32());
        }

        Assert.Equal(2, Item(await GetJsonAsync(owner, $"{BatchRoute}/{before}/attachments"), shared).GetProperty("assignedVersion").GetProperty("versionNumber").GetInt32());
    }

    [Fact]
    public async Task Workflow_SavedWithoutDesignsWorksAndRenamingOrReorderingStagesKeepsTheirFilesAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(factory);
        Setup setup = await SeedAsync(products: 1, variants: 1);
        string name = $"Plain-{Guid.NewGuid():N}"[..20];
        Guid workflowId;
        using (HttpResponseMessage created = await SendJsonAsync(owner, HttpMethod.Post, WorkflowRoute, new
        {
            name,
            stages = new object[] { new { name = "CNC cutout" }, new { name = "Sand" } },
        }, null))
        {
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
            workflowId = (await ReadJsonAsync(created)).GetProperty("id").GetGuid();
        }

        // No CNC file is required: the workflow is saved and a batch is made with no files.
        Guid plain = await CreateBatchAsync(owner, workflowId, setup.Products[0].Variants[0]);
        Assert.Empty((await GetJsonAsync(owner, $"{BatchRoute}/{plain}/attachments")).GetProperty("items").EnumerateArray());

        (JsonElement workflow, string eTag) = await GetWorkflowAsync(owner, workflowId);
        Guid cnc = Stage(workflow, "CNC cutout");
        Guid sand = Stage(workflow, "Sand");
        Guid design = await UploadAsync(owner, "Design", "Body cutout", "body.crv", s_crv, null, null, cnc);

        // Rename the CNC stage and move it after sanding; the stage keeps its id and so its file.
        using (HttpResponseMessage edited = await SendJsonAsync(owner, HttpMethod.Put, $"{WorkflowRoute}/{workflowId}", new
        {
            name,
            activeFlag = true,
            stages = new object[] { new { stageId = sand, name = "Sand" }, new { stageId = cnc, name = "CNC profile cut" } },
        }, eTag))
        {
            Assert.Equal(HttpStatusCode.NoContent, edited.StatusCode);
        }

        (JsonElement renamed, _) = await GetWorkflowAsync(owner, workflowId);
        Assert.Equal(cnc, Stage(renamed, "CNC profile cut"));
        JsonElement listed = Assert.Single((await GetJsonAsync(owner, $"{Route}?workflowId={workflowId}")).GetProperty("items").EnumerateArray());
        Assert.Equal((design, cnc, "CNC profile cut"), (listed.GetProperty("attachmentId").GetGuid(), listed.GetProperty("stageId").GetGuid(), listed.GetProperty("stageName").GetString()));
        Guid batch = await CreateBatchAsync(owner, workflowId, setup.Products[0].Variants[0]);
        Assert.Equal([design], await AssignedIdsAsync(owner, batch));

        // Removing the stage retires it: new batches no longer get its file, and the batch that has it keeps it.
        (_, string current) = await GetWorkflowAsync(owner, workflowId);
        using (HttpResponseMessage removed = await SendJsonAsync(owner, HttpMethod.Put, $"{WorkflowRoute}/{workflowId}", new
        {
            name,
            activeFlag = true,
            stages = new object[] { new { stageId = sand, name = "Sand" } },
        }, current))
        {
            Assert.Equal(HttpStatusCode.NoContent, removed.StatusCode);
        }

        Guid afterRemoval = await CreateBatchAsync(owner, workflowId, setup.Products[0].Variants[0]);
        Assert.Empty(await AssignedIdsAsync(owner, afterRemoval));
        Assert.Equal([design], await AssignedIdsAsync(owner, batch));
    }

    private static async Task<(JsonElement Workflow, string ETag)> GetWorkflowAsync(HttpClient client, Guid workflowId)
    {
        using HttpResponseMessage response = await client.GetAsync($"{WorkflowRoute}/{workflowId}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await ReadJsonAsync(response), response.Headers.ETag!.ToString());
    }

    private static Guid Stage(JsonElement workflow, string name) =>
        workflow.GetProperty("stages").EnumerateArray().Single(stage => stage.GetProperty("name").GetString() == name).GetProperty("stageId").GetGuid();
}
