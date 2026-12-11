using Bunit;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.Extensions.DependencyInjection;
using PenguinPlank.Contracts.Production;
using PenguinPlank.Web.Api;
using PenguinPlank.Web.Operations;
using PenguinPlank.Web.Pages.Operations;

namespace PenguinPlank.UnitTests.Web;

/// <summary>Managing a product's files and a workflow's shared SOPs: owners upload, replace, rename and archive; staff only read.</summary>
public sealed class AttachmentManagerTests : IDisposable
{
    private static readonly Guid s_product = Guid.NewGuid();
    private static readonly Guid s_cnc = Guid.NewGuid();
    private static readonly Guid s_walnut = Guid.NewGuid();
    private readonly BunitContext _context = new();
    private readonly FakeProductionAttachmentClient _api = new();

    public AttachmentManagerTests()
    {
        _context.Services.AddSingleton<IProductionAttachmentApiClient>(_api);
        _context.JSInterop.Mode = JSRuntimeMode.Loose;
    }

    public void Dispose() => _context.Dispose();

    [Fact]
    public void Owner_UploadsAVariantDesignForAStage()
    {
        IRenderedComponent<AttachmentManager> page = Render(isOwner: true);

        page.Find("#attachment-title").Change("Body cutout");
        page.Find("#attachment-stage").Change(s_cnc.ToString());
        page.Find("#attachment-variant").Change(s_walnut.ToString());
        page.FindComponent<InputFile>().UploadFiles(InputFileContent.CreateFromBinary("SQLite format 3\0data"u8.ToArray(), "walnut-body.c2d"));
        page.Find("#attachment-upload").Submit();

        (NewAttachment attachment, int bytes) = Assert.Single(_api.Created);
        Assert.Equal(new NewAttachment("Design", "Body cutout", "walnut-body.c2d", s_product, s_walnut, s_cnc), attachment);
        Assert.True(bytes > 0);
        Assert.Contains("Added \"Body cutout\"", page.Find("#attachments-message").TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public void Owner_DesignWithoutAStage_IsNotSent()
    {
        IRenderedComponent<AttachmentManager> page = Render(isOwner: true);

        page.Find("#attachment-title").Change("Body cutout");
        page.FindComponent<InputFile>().UploadFiles(InputFileContent.CreateFromBinary("SQLite format 3\0"u8.ToArray(), "body.c2d"));
        page.Find("#attachment-upload").Submit();

        Assert.Empty(_api.Created);
        Assert.Contains("Choose the workflow stage", page.Find("#attachments-message").TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public void Owner_RejectedUpload_ShowsTheServersReason()
    {
        _api.CommandError = new ApiError(ApiErrorKind.Validation, 400, "Validation", "Rejected", ".nc files cannot be attached as a CNC design. Use .c2d, .svg.", null);
        IRenderedComponent<AttachmentManager> page = Render(isOwner: true);

        page.Find("#attachment-title").Change("Toolpath");
        page.Find("#attachment-stage").Change(s_cnc.ToString());
        page.FindComponent<InputFile>().UploadFiles(InputFileContent.CreateFromText("G0 X0", "body.nc"));
        page.Find("#attachment-upload").Submit();

        Assert.Contains(".nc files cannot be attached", page.Find("#attachments-message").TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public void Owner_ArchivesWithTheAttachmentVersion()
    {
        _api.Items.Add(Attachment("Body cutout"));
        IRenderedComponent<AttachmentManager> page = Render(isOwner: true);

        page.Find(".attachment-archive").Click();

        (Guid _, UpdateAttachmentContract change, string eTag) = Assert.Single(_api.Updates);
        Assert.Equal((true, "\"AAAAAAAAAAA=\""), (change.Archived, eTag));
    }

    [Fact]
    public void Staff_SeesFilesButNoChangeControls()
    {
        _api.Items.Add(Attachment("Body cutout"));

        IRenderedComponent<AttachmentManager> page = Render(isOwner: false);

        Assert.Contains("Body cutout", page.Find("#attachments-list").TextContent, StringComparison.Ordinal);
        Assert.Contains("Download", page.Find("#attachments-list").TextContent, StringComparison.Ordinal);
        Assert.Empty(page.FindAll("#attachment-upload"));
        Assert.Empty(page.FindAll(".attachment-archive"));
        Assert.Empty(page.FindAll(".attachment-replace"));
    }

    [Fact]
    public void Workflow_OwnerUploadsASharedVectricDesignForAStage()
    {
        Guid workflow = Guid.NewGuid();
        IRenderedComponent<AttachmentManager> page = RenderWorkflow(workflow, isOwner: true);

        Assert.Equal("Shared stage files", page.Find("#attachments-heading").TextContent.Trim());
        Assert.Contains("unless the product or variant has its own CNC files", page.Find("#attachments-help").TextContent, StringComparison.Ordinal);
        Assert.Equal(["Sop", "Design"], page.FindAll("#attachment-kind option").Select(option => option.GetAttribute("value")));
        Assert.Empty(page.FindAll("#attachment-variant"));
        page.Find("#attachment-kind").Change("Design");
        page.Find("#attachment-title").Change("Body cutout");
        page.Find("#attachment-stage").Change(s_cnc.ToString());
        page.FindComponent<InputFile>().UploadFiles(InputFileContent.CreateFromBinary([1, 2, 3, 4], "body.crv"));
        page.Find("#attachment-upload").Submit();

        Assert.Empty(page.FindAll("#attachment-variant"));
        (NewAttachment attachment, _) = Assert.Single(_api.Created);
        Assert.Equal(new NewAttachment("Design", "Body cutout", "body.crv", null, null, s_cnc), attachment);
    }

    [Fact]
    public void Workflow_SopIsStillTheDefaultAndNeedsAStage()
    {
        IRenderedComponent<AttachmentManager> page = RenderWorkflow(Guid.NewGuid(), isOwner: true);

        page.Find("#attachment-title").Change("Clamp safety");
        page.FindComponent<InputFile>().UploadFiles(InputFileContent.CreateFromBinary("%PDF-1.4"u8.ToArray(), "clamps.pdf"));
        page.Find("#attachment-upload").Submit();

        Assert.Empty(_api.Created);
        page.Find("#attachment-stage").Change(s_cnc.ToString());
        page.Find("#attachment-upload").Submit();
        Assert.Equal("Sop", Assert.Single(_api.Created).Attachment.Kind);
    }

    private IRenderedComponent<AttachmentManager> RenderWorkflow(Guid workflowId, bool isOwner) =>
        _context.Render<AttachmentManager>(parameters => parameters
            .Add(manager => manager.WorkflowId, workflowId)
            .Add(manager => manager.Stages, [new AttachmentStageChoice(s_cnc, "CNC cutout")])
            .Add(manager => manager.IsOwner, isOwner));

    private IRenderedComponent<AttachmentManager> Render(bool isOwner) =>
        _context.Render<AttachmentManager>(parameters => parameters
            .Add(manager => manager.ProductId, s_product)
            .Add(manager => manager.Stages, [new AttachmentStageChoice(s_cnc, "Cutting board › CNC cutout")])
            .Add(manager => manager.Variants, [new AttachmentVariantChoice(s_walnut, "BB-WAL-01 (Walnut)")])
            .Add(manager => manager.IsOwner, isOwner));

    private static AttachmentResponse Attachment(string title) =>
        new(Guid.NewGuid(), "Design", "ProductStage", title, s_product, "Bread Board", null, null, Guid.NewGuid(), "Cutting board", s_cnc, "CNC cutout", false,
            "\"AAAAAAAAAAA=\"", [new AttachmentVersionResponse(Guid.NewGuid(), 1, "body.c2d", "application/octet-stream", 1024, DateTimeOffset.UtcNow, false)]);
}
