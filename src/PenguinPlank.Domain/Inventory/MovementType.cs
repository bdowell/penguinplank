namespace PenguinPlank.Domain.Inventory;

/// <summary>The kind of stock movement recorded in the inventory ledger. Values are explicit so stored values stay stable.</summary>
public enum MovementType
{
    Receipt = 0,
    Transfer = 1,
    Sale = 2,
    Return = 3,
    Damage = 4,
    Donation = 5,
    Correction = 6,
}

