using Microsoft.EntityFrameworkCore;
using PenguinPlank.Domain.Markets;
using PenguinPlank.Infrastructure.Persistence;

namespace PenguinPlank.Infrastructure.Markets;

/// <summary>
/// Looks up the display names of the records that packing rows reference, so the readers can label Product and
/// Equipment items without a join per row.
/// </summary>
internal sealed class PackingReferenceLabels
{
    private readonly Dictionary<Guid, string> _variantLabels;
    private readonly Dictionary<Guid, string> _equipmentLabels;

    private PackingReferenceLabels(Dictionary<Guid, string> variantLabels, Dictionary<Guid, string> equipmentLabels)
    {
        _variantLabels = variantLabels;
        _equipmentLabels = equipmentLabels;
    }

    /// <summary>Loads the labels of every Product and Equipment reference among the rows.</summary>
    /// <param name="dbContext">The context to read with.</param>
    /// <param name="references">The kind and reference id of every row.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The loaded labels.</returns>
    public static async Task<PackingReferenceLabels> LoadAsync(
        PenguinPlankDbContext dbContext,
        IEnumerable<(string ReferenceType, Guid? ReferenceId)> references,
        CancellationToken cancellationToken)
    {
        (string ReferenceType, Guid? ReferenceId)[] all = [.. references];
        Guid[] variantIds = IdsOf(all, PackingItemKind.Product);
        Guid[] equipmentIds = IdsOf(all, PackingItemKind.Equipment);

        Dictionary<Guid, string> variantLabels = variantIds.Length == 0
            ? []
            : await dbContext.ProductVariants
                .AsNoTracking()
                .Where(variant => variantIds.Contains(variant.Id))
                .Select(variant => new { variant.Id, variant.Name, variant.Sku })
                .ToDictionaryAsync(variant => variant.Id, variant => variant.Name ?? variant.Sku, cancellationToken)
                .ConfigureAwait(false);

        Dictionary<Guid, string> equipmentLabels = equipmentIds.Length == 0
            ? []
            : await dbContext.EventEquipment
                .AsNoTracking()
                .Where(item => equipmentIds.Contains(item.Id))
                .ToDictionaryAsync(item => item.Id, item => item.Name, cancellationToken)
                .ConfigureAwait(false);

        return new PackingReferenceLabels(variantLabels, equipmentLabels);
    }

    /// <summary>Gets the label of a row: a Consumable's own name, or the referenced record's name.</summary>
    /// <param name="kind">The row's kind.</param>
    /// <param name="referenceId">The row's reference, if any.</param>
    /// <param name="displayName">The row's own name, used by a Consumable.</param>
    /// <returns>The label, or <see langword="null"/> when the referenced record no longer exists.</returns>
    public string? LabelFor(PackingItemKind kind, Guid? referenceId, string? displayName)
    {
        if (kind == PackingItemKind.Consumable)
        {
            return displayName;
        }

        if (referenceId is not Guid id)
        {
            return null;
        }

        Dictionary<Guid, string> source = kind == PackingItemKind.Product ? _variantLabels : _equipmentLabels;
        return source.TryGetValue(id, out string? label) ? label : null;
    }

    private static Guid[] IdsOf((string ReferenceType, Guid? ReferenceId)[] rows, PackingItemKind kind) =>
        [
            .. rows
                .Where(row => PackingItemKindNames.TryParse(row.ReferenceType, out PackingItemKind parsed) && parsed == kind)
                .Where(row => row.ReferenceId is not null)
                // The Where above keeps only rows with a reference.
                .Select(row => row.ReferenceId!.Value)
                .Distinct(),
        ];
}
