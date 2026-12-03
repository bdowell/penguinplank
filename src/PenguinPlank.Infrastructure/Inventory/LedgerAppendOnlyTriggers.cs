namespace PenguinPlank.Infrastructure.Inventory;

/// <summary>
/// Names of the database triggers that make the stock ledger append-only (requirement 1.4). Each trigger
/// is an <c>INSTEAD OF UPDATE, DELETE</c> trigger that raises an error, so any attempt to change or remove
/// an <c>InventoryMovement</c> or <c>InventoryMovementLine</c> fails whichever client issues it.
/// </summary>
internal static class LedgerAppendOnlyTriggers
{
    /// <summary>The trigger on <c>InventoryMovements</c>.</summary>
    public const string MovementsTriggerName = "TR_InventoryMovements_AppendOnly";

    /// <summary>The trigger on <c>InventoryMovementLines</c>.</summary>
    public const string LinesTriggerName = "TR_InventoryMovementLines_AppendOnly";
}
