using PenguinPlank.Domain.Common;

namespace PenguinPlank.Domain.Wholesale;

/// <summary>
/// An order excluded from planning demand calculations. The exclusion persists across
/// marketplace syncs, preventing re-import. The order and its lines remain intact for
/// historical record-keeping.
/// </summary>
public sealed class ExcludedOrder : VersionedEntity
{
    /// <summary>Gets or sets the excluded order.</summary>
    public Guid FaireOrderId { get; set; }

    /// <summary>Gets or sets when the order was excluded from planning.</summary>
    public DateTimeOffset ExcludedAtUtc { get; set; }

    /// <summary>Gets or sets who excluded the order (FK to AppUser).</summary>
    public Guid ExcludedByUserId { get; set; }

    /// <summary>Gets or sets the optional reason for exclusion.</summary>
    public string? Reason { get; set; }
}
