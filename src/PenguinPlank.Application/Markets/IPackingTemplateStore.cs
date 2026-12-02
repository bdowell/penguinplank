using PenguinPlank.Domain.Markets;

namespace PenguinPlank.Application.Markets;

/// <summary>
/// Persists packing templates that a use case has already decided. The store makes no business decision.
/// </summary>
public interface IPackingTemplateStore
{
    /// <summary>
    /// Looks up which of the named records exist and whether each is active, so the use case can judge the
    /// references of a template.
    /// </summary>
    /// <param name="variantIds">The ProductVariant identifiers to look up.</param>
    /// <param name="equipmentIds">The reusable EventEquipment catalog identifiers to look up.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The records found. An identifier with no record is absent.</returns>
    Task<PackingReferenceFacts> GetReferenceFactsAsync(
        IReadOnlyCollection<Guid> variantIds,
        IReadOnlyCollection<Guid> equipmentIds,
        CancellationToken cancellationToken);

    /// <summary>Inserts a template and all of its items in a single write, so all exist or none do.</summary>
    /// <param name="record">The decided template.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A task that completes when the rows are saved.</returns>
    Task CreateTemplateAsync(NewPackingTemplateRecord record, CancellationToken cancellationToken);
}

/// <summary>The existing records a template's items reference, with their active flags.</summary>
/// <param name="VariantActiveById">Each existing ProductVariant identifier mapped to its active flag.</param>
/// <param name="EquipmentActiveById">Each existing reusable equipment catalog identifier mapped to its active flag.</param>
public sealed record PackingReferenceFacts(
    IReadOnlyDictionary<Guid, bool> VariantActiveById,
    IReadOnlyDictionary<Guid, bool> EquipmentActiveById);

/// <summary>A decided new packing template together with its items.</summary>
public sealed record NewPackingTemplateRecord
{
    /// <summary>The new template identifier.</summary>
    public required Guid TemplateId { get; init; }

    /// <summary>The validated template.</summary>
    public required PackingTemplateDetails Details { get; init; }

    /// <summary>One identifier per item of <see cref="Details"/>, in the same order.</summary>
    public required IReadOnlyList<Guid> ItemIds { get; init; }

    /// <summary>The creation instant.</summary>
    public required DateTimeOffset CreatedAtUtc { get; init; }
}
