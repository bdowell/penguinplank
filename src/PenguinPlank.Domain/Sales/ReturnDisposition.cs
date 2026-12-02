namespace PenguinPlank.Domain.Sales;

/// <summary>What happens to stock returned from a sale.</summary>
public enum ReturnDisposition
{
    Restock = 0,
    Quarantine = 1,
    Scrap = 2,
}

