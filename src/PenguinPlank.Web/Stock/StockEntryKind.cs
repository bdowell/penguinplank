namespace PenguinPlank.Web.Stock;

/// <summary>The kinds of stock entry the stock page offers.</summary>
public enum StockEntryKind
{
    /// <summary>Stock received into a Location.</summary>
    Receipt,

    /// <summary>Stock moved between two Locations.</summary>
    Transfer,

    /// <summary>Stock removed because it is damaged.</summary>
    Damage,

    /// <summary>Stock removed because it is donated.</summary>
    Donation,

    /// <summary>An Owner-only signed correction of a balance.</summary>
    Adjustment,
}
