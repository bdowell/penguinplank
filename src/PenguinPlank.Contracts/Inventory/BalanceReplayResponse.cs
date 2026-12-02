namespace PenguinPlank.Contracts.Inventory;

/// <summary>The result of the reconciliation replay for one variant and Location.</summary>
public sealed record BalanceReplayResponse
{
    /// <summary>The variant replayed.</summary>
    public required Guid VariantId { get; init; }

    /// <summary>The Location replayed.</summary>
    public required Guid LocationId { get; init; }

    /// <summary>The signed sum of ledger lines for the variant and Location.</summary>
    public required int ReplayedQuantity { get; init; }
}
