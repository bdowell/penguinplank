using PenguinPlank.Domain.Common;

namespace PenguinPlank.Domain.Markets;

/// <summary>
/// Decides whether the records a packing template item references exist and are active (requirement 6.8, and the
/// archived-record rule of requirement 1.8). The policy is pure: the caller supplies what the database holds.
/// </summary>
public static class PackingReferencePolicy
{
    /// <summary>Checks every Product and Equipment item against the records that exist.</summary>
    /// <param name="items">The validated items.</param>
    /// <param name="variantActiveById">Every existing ProductVariant that was looked up, mapped to its active flag.</param>
    /// <param name="equipmentActiveById">
    /// Every existing reusable EventEquipment catalog entry that was looked up, mapped to its active flag.
    /// </param>
    /// <returns>
    /// Success, an <see cref="ErrorCode.Validation"/> failure when a referenced record does not exist, or an
    /// <see cref="ErrorCode.ArchivedRecord"/> failure when it exists but is archived. Consumables reference nothing
    /// and are not checked.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when an argument is <see langword="null"/>.</exception>
    public static Result Check(
        IReadOnlyList<PackingItemDetails> items,
        IReadOnlyDictionary<Guid, bool> variantActiveById,
        IReadOnlyDictionary<Guid, bool> equipmentActiveById)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(variantActiveById);
        ArgumentNullException.ThrowIfNull(equipmentActiveById);

        foreach (PackingItemDetails item in items)
        {
            if (item.Kind == PackingItemKind.Consumable || item.ReferenceId is not Guid referenceId)
            {
                continue;
            }

            bool isProduct = item.Kind == PackingItemKind.Product;
            IReadOnlyDictionary<Guid, bool> known = isProduct ? variantActiveById : equipmentActiveById;
            string noun = isProduct ? "product variant" : "equipment record";

            if (!known.TryGetValue(referenceId, out bool isActive))
            {
                return Result.Failure(ErrorCode.Validation, $"The {noun} {referenceId} does not exist.");
            }

            if (!isActive)
            {
                return Result.Failure(ErrorCode.ArchivedRecord, $"The {noun} {referenceId} is archived.");
            }
        }

        return Result.Success();
    }
}
