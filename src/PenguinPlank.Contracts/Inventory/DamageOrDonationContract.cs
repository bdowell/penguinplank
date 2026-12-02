namespace PenguinPlank.Contracts.Inventory;

/// <summary>The request body for recording damaged or donated stock. The <c>Idempotency-Key</c> travels as a header.</summary>
public sealed record DamageOrDonationContract
{
    /// <summary>The movement kind as a stable string: "Damage" or "Donation".</summary>
    public required string MovementType { get; init; }

    /// <summary>The Location whose balance decreases.</summary>
    public required Guid SourceLocationId { get; init; }

    /// <summary>The lines removed. At least one is required.</summary>
    public required IReadOnlyList<StockLineContract> Lines { get; init; }

    /// <summary>An optional free-text reason or note.</summary>
    public string? Reason { get; init; }
}
