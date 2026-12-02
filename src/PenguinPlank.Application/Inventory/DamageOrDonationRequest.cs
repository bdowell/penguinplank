namespace PenguinPlank.Application.Inventory;

/// <summary>
/// The inputs for a Damage or Donation movement that removes stock from a source Location
/// (requirement 2.6).
/// </summary>
public sealed record DamageOrDonationRequest
{
    /// <summary>
    /// Which kind of removal this is. Only <see cref="Domain.Inventory.MovementType.Damage"/> and
    /// <see cref="Domain.Inventory.MovementType.Donation"/> are accepted.
    /// </summary>
    public required Domain.Inventory.MovementType MovementType { get; init; }

    /// <summary>The Location whose balance decreases. Required and non-empty.</summary>
    public required Guid SourceLocationId { get; init; }

    /// <summary>The lines removed. Must contain at least one line.</summary>
    public required IReadOnlyList<StockLineRequest> Lines { get; init; }

    /// <summary>An optional free-text reason or note recorded on the movement.</summary>
    public string? Reason { get; init; }
}
