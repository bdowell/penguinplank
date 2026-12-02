using PenguinPlank.Domain.Common;

namespace PenguinPlank.Domain.Markets;

/// <summary>
/// Decides what a checklist command may record for a packing line (requirements 8.1, 8.5, 8.6).
/// </summary>
/// <remarks>
/// A checklist command records state on the packing line only. It never moves stock, so a Product line's packed
/// quantity can change only through the pack command. A Consumable line records the packed quantity on the line.
/// Equipment tracks its checklist state only.
/// </remarks>
public static class PackingCheckPolicy
{
    /// <summary>The largest packed quantity a Consumable line may record.</summary>
    public const int MaximumConsumableQuantity = 1_000_000;

    /// <summary>Validates a checklist command.</summary>
    /// <param name="kind">The kind of the packing line.</param>
    /// <param name="packedQuantity">The packed quantity the command carries, or <see langword="null"/> for none.</param>
    /// <returns>Success, or a <see cref="ErrorCode.Validation"/> failure.</returns>
    public static Result Validate(PackingItemKind kind, int? packedQuantity)
    {
        if (packedQuantity is null)
        {
            return Result.Success();
        }

        if (kind != PackingItemKind.Consumable)
        {
            return Result.Failure(
                ErrorCode.Validation,
                kind == PackingItemKind.Product
                    ? "A product's packed quantity changes only through the pack command."
                    : "Equipment tracks its checklist state only and has no packed quantity.");
        }

        return packedQuantity is < 0 or > MaximumConsumableQuantity
            ? Result.Failure(
                ErrorCode.Validation,
                $"The packed quantity must be a whole number from 0 to {MaximumConsumableQuantity}.")
            : Result.Success();
    }
}
