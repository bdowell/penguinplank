using PenguinPlank.Contracts.Inventory;

namespace PenguinPlank.Web.Stock;

/// <summary>Signs a movement line's quantity relative to the workshop for the Movements view (requirement 4.2).</summary>
/// <remarks>
/// <para>
/// Ledger convention, as recorded by <c>EfStockCommandService</c> and checked by <c>StockCommandValidator</c>: every line
/// <see cref="InventoryMovementLineResponse.Quantity"/> is a positive whole number, and the direction is carried only by
/// the movement's locations. Receipt and Return set only <see cref="InventoryMovementResponse.DestinationLocationId"/>;
/// Sale, Damage and Donation set only <see cref="InventoryMovementResponse.SourceLocationId"/>; Transfer sets both, and
/// they differ.
/// </para>
/// <para>
/// A Correction (an Owner adjustment or a reconciliation correction) follows the same rule: the requested signed
/// quantity is stored as its absolute value, with only the destination set for an increase and only the source set for
/// a decrease. So the signed correction amount is recovered from the locations, not from the line.
/// </para>
/// </remarks>
public static class MovementLineSign
{
    /// <summary>Returns the line's quantity signed relative to the workshop.</summary>
    /// <param name="movement">The movement the line belongs to.</param>
    /// <param name="line">The line.</param>
    /// <param name="workshopLocationId">The workshop Location identifier.</param>
    /// <returns>
    /// The positive quantity when the destination is the workshop; its negation when the source is the workshop. For a
    /// movement that does not touch the workshop, the positive quantity when only a destination is set and its negation
    /// when only a source is set; otherwise (a transfer between two other locations) the positive quantity.
    /// </returns>
    public static int For(InventoryMovementResponse movement, InventoryMovementLineResponse line, Guid workshopLocationId)
    {
        ArgumentNullException.ThrowIfNull(movement);
        ArgumentNullException.ThrowIfNull(line);
        int quantity = line.Quantity;
        if (workshopLocationId != Guid.Empty)
        {
            if (movement.DestinationLocationId == workshopLocationId)
            {
                return quantity;
            }
            if (movement.SourceLocationId == workshopLocationId)
            {
                return -quantity;
            }
        }
        return movement.SourceLocationId is not null && movement.DestinationLocationId is null ? -quantity : quantity;
    }
}
