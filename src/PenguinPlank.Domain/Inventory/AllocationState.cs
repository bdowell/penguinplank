namespace PenguinPlank.Domain.Inventory;

/// <summary>The lifecycle state of an inventory allocation.</summary>
public enum AllocationState
{
    Reserved = 0,
    Fulfilled = 1,
    Released = 2,
}

