using Bunit;
using Microsoft.Extensions.DependencyInjection;
using PenguinPlank.Contracts.Production;
using PenguinPlank.Web.Api;
using PenguinPlank.Web.Operations;
using PenguinPlank.Web.Pages.Operations;

namespace PenguinPlank.UnitTests.Web;

/// <summary>
/// A batch's files in the Workshop details: the whole-product SOP throughout production, the current stage's files first,
/// the other stages on request, the version each file has for this batch, and owner-only version changes.
/// </summary>
public sealed class BatchAttachmentsPanelTests : IDisposable
{
    private static readonly Guid s_batch = Guid.NewGuid();
    private static readonly Guid s_cnc = Guid.NewGuid();
    private static readonly Guid s_glue = Guid.NewGuid();
    private static readonly StageOption[] s_stages = [new(s_cnc, "CNC cutout"), new(s_glue, "Glue-up")];
    private readonly BunitContext _context = new();
    private readonly FakeProductionAttachmentClient _api = new();

    public BatchAttachmentsPanelTests()
    {
        _context.Services.AddSingleton<IProductionAttachmentApiClient>(_api);
    }

    public void Dispose() => _context.Dispose();

    [Fact]
    public void Panel_ShowsTheProductSopTheCurrentStageAndOtherStagesWithLabelsAndVersions()
    {
        BatchAttachmentResponse procedure = Item("Sop", "Complete procedure", "Product", null, assigned: 1, versions: 1, fileName: "procedure.pdf", inline: true);
        BatchAttachmentResponse body = Item("Design", "Body cutout", "VariantStage", s_cnc, assigned: 1, versions: 1, fileName: "walnut-body.c2d");
        BatchAttachmentResponse glue = Item("Sop", "Clamp safety", "SharedStage", s_glue, assigned: 1, versions: 1, fileName: "clamps.pdf", inline: true);
        _api.Batch = new BatchAttachmentsResponse(s_batch, "Bread Board", "BB-WAL-01 (Walnut)", true, [procedure, body, glue]);

        IRenderedComponent<BatchAttachmentsPanel> panel = Render(isOwner: false, currentStage: s_cnc);

        Assert.Contains("Complete procedure", panel.Find("#attachments-product").TextContent, StringComparison.Ordinal);
        string current = panel.Find("#attachments-current").TextContent;
        Assert.Contains("At this stage: CNC cutout", current, StringComparison.Ordinal);
        Assert.Contains("Body cutout", current, StringComparison.Ordinal);
        Assert.Contains("Variant BB-WAL-01 (Walnut) of Bread Board", current, StringComparison.Ordinal);
        Assert.Contains("v1 · walnut-body.c2d", current, StringComparison.Ordinal);
        Assert.Contains("Clamp safety", panel.Find("#attachments-other").TextContent, StringComparison.Ordinal);
        Assert.Contains("Shared by workflow Cutting board", panel.Find("#attachments-other").TextContent, StringComparison.Ordinal);

        // The design is a download only; the PDF SOP can also be viewed in place.
        string[] bodyLinks = [.. panel.Find($"#attachment-{body.Attachment.AttachmentId:N}").QuerySelectorAll("a").Select(link => link.TextContent)];
        Assert.Equal(["Download"], bodyLinks);
        Assert.Contains("View", panel.Find($"#attachment-{procedure.Attachment.AttachmentId:N}").TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public void Panel_NewerVersion_OwnerCanUpdateExplicitlyStaffOnlySeesIt()
    {
        BatchAttachmentResponse body = Item("Design", "Body cutout", "ProductStage", s_cnc, assigned: 1, versions: 2, fileName: "body.c2d");
        _api.Batch = new BatchAttachmentsResponse(s_batch, "Bread Board", "BB-CH-01", true, [body]);

        IRenderedComponent<BatchAttachmentsPanel> staff = Render(isOwner: false, currentStage: s_cnc);
        Assert.Contains("this batch uses v1", staff.Find(".attachment-newer").TextContent, StringComparison.Ordinal);
        Assert.Empty(staff.FindAll(".attachment-update"));

        IRenderedComponent<BatchAttachmentsPanel> owner = Render(isOwner: true, currentStage: s_cnc);
        owner.Find(".attachment-update").Click();

        (Guid batchId, Guid attachmentId, Guid? versionId) = Assert.Single(_api.Assignments);
        Assert.Equal((s_batch, body.Attachment.AttachmentId, body.Attachment.Versions[0].VersionId), (batchId, attachmentId, versionId));
    }

    [Fact]
    public void Panel_BatchWithoutAssignedVersions_SaysSoAndOwnerCanAssignTheCurrentFiles()
    {
        BatchAttachmentResponse body = Item("Design", "Body cutout", "ProductStage", s_cnc, assigned: null, versions: 1, fileName: "body.c2d");
        _api.Batch = new BatchAttachmentsResponse(s_batch, "Bread Board", "BB-CH-01", false, [body]);

        IRenderedComponent<BatchAttachmentsPanel> owner = Render(isOwner: true, currentStage: s_cnc);

        Assert.Contains("No file versions are assigned to this batch", owner.Find("#attachments-none-assigned").TextContent, StringComparison.Ordinal);
        Assert.Contains("Not assigned to this batch", owner.Find("#attachments-current").TextContent, StringComparison.Ordinal);
        owner.Find("#attachments-assign-current").Click();
        Assert.Equal([s_batch], _api.AssignCurrentCalls);
    }

    [Fact]
    public void Panel_Staff_HasNoChangeControls()
    {
        _api.Batch = new BatchAttachmentsResponse(s_batch, "Bread Board", "BB-CH-01", false,
            [Item("Design", "Body cutout", "ProductStage", s_cnc, assigned: null, versions: 1, fileName: "body.c2d")]);

        IRenderedComponent<BatchAttachmentsPanel> staff = Render(isOwner: false, currentStage: s_cnc);

        Assert.Empty(staff.FindAll("button"));
    }

    [Fact]
    public void Panel_LabelsTheSourceOfEachDesignAndKeptFilesNewBatchesNoLongerGet()
    {
        BatchAttachmentResponse shared = Item("Design", "Top cutout", "SharedStage", s_cnc, assigned: 1, versions: 1, fileName: "top.crv") with { Applies = false };
        BatchAttachmentResponse product = Item("Design", "Body cutout", "ProductStage", s_cnc, assigned: 1, versions: 1, fileName: "body.crv3d");
        BatchAttachmentResponse variant = Item("Design", "Walnut body", "VariantStage", s_glue, assigned: 1, versions: 1, fileName: "walnut.c2d");
        BatchAttachmentResponse sop = Item("Sop", "Clamp safety", "SharedStage", s_cnc, assigned: 1, versions: 1, fileName: "clamps.pdf");
        _api.Batch = new BatchAttachmentsResponse(s_batch, "Bread Board", "BB-CH-01", true, [shared, product, variant, sop]);

        IRenderedComponent<BatchAttachmentsPanel> panel = Render(isOwner: false, currentStage: s_cnc);

        string Source(BatchAttachmentResponse item) => panel.Find($"#attachment-{item.Attachment.AttachmentId:N} .attachment-source").TextContent;
        Assert.Contains("Shared workflow file:", Source(shared), StringComparison.Ordinal);
        Assert.Contains("Product file:", Source(product), StringComparison.Ordinal);
        Assert.Contains("Variant override:", Source(variant), StringComparison.Ordinal);
        Assert.DoesNotContain(":", Source(sop).Split("Shared by")[0], StringComparison.Ordinal);
        Assert.Contains("new batches no longer get it", panel.Find($"#attachment-{shared.Attachment.AttachmentId:N}").TextContent, StringComparison.Ordinal);
        Assert.Empty(panel.FindAll($"#attachment-{product.Attachment.AttachmentId:N} .attachment-superseded"));
        Assert.Contains("v1 · top.crv", panel.Find($"#attachment-{shared.Attachment.AttachmentId:N}").TextContent, StringComparison.Ordinal);
    }

    private IRenderedComponent<BatchAttachmentsPanel> Render(bool isOwner, Guid currentStage) =>
        _context.Render<BatchAttachmentsPanel>(parameters => parameters
            .Add(panel => panel.BatchId, s_batch)
            .Add(panel => panel.CurrentStageId, currentStage)
            .Add(panel => panel.Stages, s_stages)
            .Add(panel => panel.IsOwner, isOwner));

    private static BatchAttachmentResponse Item(string kind, string title, string scope, Guid? stage, int? assigned, int versions, string fileName, bool inline = false)
    {
        AttachmentVersionResponse[] all =
        [
            .. Enumerable.Range(1, versions).Reverse().Select(number =>
                new AttachmentVersionResponse(Guid.NewGuid(), number, fileName, "application/octet-stream", 2048, new DateTimeOffset(2026, 12, number, 12, 0, 0, TimeSpan.Zero), inline)),
        ];
        var attachment = new AttachmentResponse(Guid.NewGuid(), kind, scope, title, scope == "SharedStage" ? null : Guid.NewGuid(), "Bread Board",
            scope == "VariantStage" ? Guid.NewGuid() : null, scope == "VariantStage" ? "BB-WAL-01 (Walnut)" : null, Guid.NewGuid(), "Cutting board",
            stage, stage is null ? null : "stage", false, "\"AAAAAAAAAAA=\"", all);
        AttachmentVersionResponse? assignedVersion = assigned is int number ? all.Single(version => version.VersionNumber == number) : null;
        return new BatchAttachmentResponse(attachment, assignedVersion, assignedVersion is null ? null : DateTimeOffset.UtcNow, null, false, scope,
            assignedVersion is not null && versions > assignedVersion.VersionNumber);
    }
}
