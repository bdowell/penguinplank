using System.Globalization;
using PenguinPlank.Contracts.Production;
namespace PenguinPlank.Web.Operations;

/// <summary>The attachments of one stage of a batch.</summary>
/// <param name="StageId">The stage.</param>
/// <param name="StageName">Its name.</param>
/// <param name="Items">Its design files and SOPs.</param>
public sealed record StageAttachments(Guid StageId, string StageName, IReadOnlyList<BatchAttachmentResponse> Items);

/// <summary>A batch's attachments grouped for workers.</summary>
/// <param name="ProductWide">The whole-product SOPs, shown throughout production.</param>
/// <param name="Current">The current stage's files, shown first, or <see langword="null"/> when the line has no stage.</param>
/// <param name="OtherStages">The other stages' files, in workflow order.</param>
public sealed record BatchAttachmentSections(IReadOnlyList<BatchAttachmentResponse> ProductWide, StageAttachments? Current, IReadOnlyList<StageAttachments> OtherStages);

/// <summary>A workflow stage a file can be attached to.</summary>
/// <param name="StageId">The stage.</param>
/// <param name="Label">For example "Cutting board › CNC cutout".</param>
public sealed record AttachmentStageChoice(Guid StageId, string Label);

/// <summary>A variant a CNC design can be specific to.</summary>
/// <param name="VariantId">The variant.</param>
/// <param name="Label">Its SKU and name.</param>
public sealed record AttachmentVariantChoice(Guid VariantId, string Label);

/// <summary>Groups and labels production attachments for display.</summary>
public static class AttachmentDisplay
{
    /// <summary>Lists the stages of active workflows as "Workflow › Stage", in workflow and stage order.</summary>
    /// <param name="workflows">The workflows.</param>
    /// <param name="includeWorkflowName">Whether to prefix each stage with its workflow's name.</param>
    /// <returns>The choices.</returns>
    public static IReadOnlyList<AttachmentStageChoice> StageChoices(IEnumerable<WorkflowResponse> workflows, bool includeWorkflowName = true)
    {
        ArgumentNullException.ThrowIfNull(workflows);
        return
        [
            .. workflows.Where(workflow => workflow.ActiveFlag)
                .OrderBy(workflow => workflow.Name, StringComparer.OrdinalIgnoreCase)
                .SelectMany(workflow => workflow.Stages.OrderBy(stage => stage.SequenceOrder)
                    .Select(stage => new AttachmentStageChoice(stage.StageId, includeWorkflowName ? $"{workflow.Name} › {stage.Name}" : stage.Name))),
        ];
    }

    /// <summary>Groups a batch's attachments: whole-product SOPs, then the current stage, then every other stage.</summary>
    /// <param name="batch">The batch's attachments.</param>
    /// <param name="currentStageId">The stage of the line being viewed.</param>
    /// <param name="stages">The batch's stages, in order.</param>
    /// <returns>The sections.</returns>
    public static BatchAttachmentSections Group(BatchAttachmentsResponse batch, Guid? currentStageId, IReadOnlyList<StageOption> stages)
    {
        ArgumentNullException.ThrowIfNull(batch);
        ArgumentNullException.ThrowIfNull(stages);
        BatchAttachmentResponse[] productWide = [.. batch.Items.Where(item => item.Attachment.StageId is null)];
        // Filtered to stage attachments in the same expression.
        ILookup<Guid, BatchAttachmentResponse> byStage = batch.Items.Where(item => item.Attachment.StageId is not null).ToLookup(item => item.Attachment.StageId!.Value);
        var ordered = stages.Select(stage => new StageAttachments(stage.StageId, stage.Name, [.. Order(byStage[stage.StageId])])).ToList();
        ordered.AddRange(byStage.Where(group => stages.All(stage => stage.StageId != group.Key))
            .Select(group => new StageAttachments(group.Key, group.First().Attachment.StageName ?? "Other stage", [.. Order(group)])));
        StageAttachments? current = currentStageId is Guid id ? ordered.FirstOrDefault(stage => stage.StageId == id) : null;
        return new BatchAttachmentSections(
            [.. Order(productWide)],
            current,
            [.. ordered.Where(stage => stage.StageId != currentStageId && stage.Items.Count > 0)]);
    }

    /// <summary>Gets "CNC design" or "SOP".</summary>
    /// <param name="kind">The kind name.</param>
    /// <returns>The label.</returns>
    public static string KindLabel(string kind) => string.Equals(kind, "Design", StringComparison.OrdinalIgnoreCase) ? "CNC design" : "SOP";

    /// <summary>Says where an attachment applies, naming the product, variant or workflow.</summary>
    /// <param name="attachment">The attachment.</param>
    /// <returns>For example "Variant BB-WAL-01 (Walnut)" or "Shared by workflow Cutting board".</returns>
    public static string ScopeLabel(AttachmentResponse attachment)
    {
        ArgumentNullException.ThrowIfNull(attachment);
        return attachment.Scope switch
        {
            "VariantStage" => $"Variant {attachment.VariantLabel ?? "(removed)"} of {attachment.ProductName ?? "the product"}",
            "ProductStage" => $"Product {attachment.ProductName ?? "(removed)"}",
            "Product" => $"Whole product: {attachment.ProductName ?? "(removed)"}",
            _ => $"Shared by workflow {attachment.WorkflowName ?? "(removed)"}",
        };
    }

    /// <summary>Says which set a batch's CNC design file comes from, or <see langword="null"/> for an SOP.</summary>
    /// <param name="item">The batch's attachment.</param>
    /// <returns>"Variant override", "Product file" or "Shared workflow file".</returns>
    public static string? SourceLabel(BatchAttachmentResponse item)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (!string.Equals(item.Attachment.Kind, "Design", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return item.Scope switch
        {
            "VariantStage" => "Variant override",
            "ProductStage" => "Product file",
            _ => "Shared workflow file",
        };
    }

    /// <summary>Describes a version: its number, file name, size and upload date.</summary>
    /// <param name="version">The version.</param>
    /// <returns>For example "v2 · body.c2d · 1.2 MB · uploaded 9 Dec 2026".</returns>
    public static string VersionLabel(AttachmentVersionResponse version)
    {
        ArgumentNullException.ThrowIfNull(version);
        return string.Create(CultureInfo.CurrentCulture,
            $"v{version.VersionNumber} · {version.FileName} · {Size(version.SizeBytes)} · uploaded {version.UploadedAtUtc.ToLocalTime():d MMM yyyy}");
    }

    /// <summary>Formats a size in bytes.</summary>
    /// <param name="bytes">The size.</param>
    /// <returns>For example "512 KB" or "1.2 MB".</returns>
    public static string Size(long bytes) => bytes switch
    {
        < 1024 => string.Create(CultureInfo.CurrentCulture, $"{bytes} B"),
        < 1024 * 1024 => string.Create(CultureInfo.CurrentCulture, $"{bytes / 1024.0:0} KB"),
        _ => string.Create(CultureInfo.CurrentCulture, $"{bytes / (1024.0 * 1024):0.0} MB"),
    };

    private static IEnumerable<BatchAttachmentResponse> Order(IEnumerable<BatchAttachmentResponse> items) =>
        items.OrderBy(item => string.Equals(item.Attachment.Kind, "Design", StringComparison.OrdinalIgnoreCase) ? 0 : 1)
            .ThenBy(item => item.Attachment.Title, StringComparer.OrdinalIgnoreCase);
}
