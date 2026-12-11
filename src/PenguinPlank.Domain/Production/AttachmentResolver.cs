namespace PenguinPlank.Domain.Production;

/// <summary>An attachment that may apply to a batch's product, variant and workflow.</summary>
/// <param name="Id">The attachment.</param>
/// <param name="Kind">Design file or SOP.</param>
/// <param name="Title">Its title.</param>
/// <param name="ProductId">Its product, or <see langword="null"/> for a shared stage file.</param>
/// <param name="VariantId">Its variant, for a design override.</param>
/// <param name="WorkflowStageId">Its stage, or <see langword="null"/> for a whole-product SOP.</param>
/// <param name="IsArchived">Whether it is archived.</param>
public sealed record AttachmentCandidate(Guid Id, AttachmentKind Kind, string Title, Guid? ProductId, Guid? VariantId, Guid? WorkflowStageId, bool IsArchived);

/// <summary>An attachment that applies, with where it applies.</summary>
/// <param name="Id">The attachment.</param>
/// <param name="Scope">Where it applies.</param>
public sealed record ResolvedAttachment(Guid Id, AttachmentScope Scope);

/// <summary>Decides which attachments apply to a product variant made with a workflow.</summary>
public static class AttachmentResolver
{
    /// <summary>
    /// Picks the current attachments for the variant. CNC design files are chosen per stage as one set, the most specific
    /// that exists: the variant's files for the stage, else the product's files for the stage, else the files the workflow
    /// shares for the stage. So a product with its own "Body cutout" at CNC cutout does not also get the workflow's shared
    /// files there, and a variant with its own files gets only those. Designs of other variants, other products and other
    /// workflows never apply. Every SOP for the product, for its stages, and shared by its workflow's stages applies.
    /// Archived attachments are not picked, so archiving every override falls back to the next set.
    /// </summary>
    /// <param name="productId">The variant's product.</param>
    /// <param name="variantId">The variant.</param>
    /// <param name="stageIds">The stages of the batch's workflow.</param>
    /// <param name="candidates">The attachments of the product and of the workflow's stages.</param>
    /// <returns>The attachments that apply, ordered by stage, kind and title.</returns>
    public static IReadOnlyList<ResolvedAttachment> Resolve(Guid productId, Guid variantId, IReadOnlyCollection<Guid> stageIds, IEnumerable<AttachmentCandidate> candidates)
    {
        ArgumentNullException.ThrowIfNull(stageIds);
        ArgumentNullException.ThrowIfNull(candidates);
        var stages = new HashSet<Guid>(stageIds);
        AttachmentCandidate[] current = [.. candidates.Where(candidate => !candidate.IsArchived)];
        var picked = new List<(AttachmentCandidate Candidate, AttachmentScope Scope)>();
        foreach (AttachmentCandidate candidate in current)
        {
            AttachmentScope? scope = ScopeFor(candidate, productId, variantId, stages);
            if (scope is AttachmentScope known)
            {
                picked.Add((candidate, known));
            }
        }

        // Per stage, only the most specific set of design files applies: variant, then product, then shared.
        Dictionary<Guid, int> bestDesign = picked
            .Where(item => item.Candidate.Kind == AttachmentKind.Design)
            .GroupBy(item => item.Candidate.WorkflowStageId ?? Guid.Empty)
            .ToDictionary(group => group.Key, group => group.Min(item => Specificity(item.Scope)));
        return
        [
            .. picked
                .Where(item => item.Candidate.Kind != AttachmentKind.Design
                    || Specificity(item.Scope) == bestDesign[item.Candidate.WorkflowStageId ?? Guid.Empty])
                .OrderBy(item => item.Candidate.WorkflowStageId is null ? 0 : 1)
                .ThenBy(item => item.Candidate.WorkflowStageId)
                .ThenBy(item => item.Candidate.Kind)
                .ThenBy(item => item.Candidate.Title, StringComparer.OrdinalIgnoreCase)
                .ThenBy(item => item.Candidate.Id)
                .Select(item => new ResolvedAttachment(item.Candidate.Id, item.Scope)),
        ];
    }

    /// <summary>Gets an attachment's scope from where it is placed.</summary>
    /// <param name="candidate">The attachment.</param>
    /// <returns>Its scope.</returns>
    public static AttachmentScope ScopeOf(AttachmentCandidate candidate)
    {
        ArgumentNullException.ThrowIfNull(candidate);
        return (candidate.ProductId, candidate.VariantId, candidate.WorkflowStageId) switch
        {
            (not null, not null, _) => AttachmentScope.VariantStage,
            (not null, null, not null) => AttachmentScope.ProductStage,
            (not null, null, null) => AttachmentScope.Product,
            _ => AttachmentScope.SharedStage,
        };
    }

    private static AttachmentScope? ScopeFor(AttachmentCandidate candidate, Guid productId, Guid variantId, HashSet<Guid> stages)
    {
        AttachmentScope scope = ScopeOf(candidate);
        bool stageApplies = candidate.WorkflowStageId is Guid stage && stages.Contains(stage);
        return scope switch
        {
            AttachmentScope.VariantStage when candidate.ProductId == productId && candidate.VariantId == variantId && stageApplies => scope,
            AttachmentScope.ProductStage when candidate.ProductId == productId && stageApplies => scope,
            AttachmentScope.Product when candidate.ProductId == productId && candidate.Kind == AttachmentKind.Sop => scope,
            AttachmentScope.SharedStage when stageApplies => scope,
            _ => null,
        };
    }

    // Lower is more specific.
    private static int Specificity(AttachmentScope scope) => scope switch
    {
        AttachmentScope.VariantStage => 0,
        AttachmentScope.ProductStage => 1,
        _ => 2,
    };
}
