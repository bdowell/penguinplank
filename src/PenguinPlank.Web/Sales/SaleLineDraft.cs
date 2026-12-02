namespace PenguinPlank.Web.Sales;

/// <summary>One line being entered in a sale: the item and the typed quantity, price, discount, and tax.</summary>
public sealed class SaleLineDraft
{
    /// <summary>Gets or sets the variant sold.</summary>
    public Guid VariantId { get; set; }

    /// <summary>Gets or sets the serialized piece sold, or <see langword="null"/> for a quantity-tracked variant.</summary>
    public Guid? PieceId { get; set; }

    /// <summary>Gets or sets the text that names the item on screen.</summary>
    public string Label { get; set; } = string.Empty;

    /// <summary>Gets or sets the quantity.</summary>
    public int? Quantity { get; set; } = 1;

    /// <summary>Gets or sets the unit price in USD.</summary>
    public decimal? UnitPrice { get; set; }

    /// <summary>Gets or sets the line discount in USD.</summary>
    public decimal? LineDiscount { get; set; } = 0m;

    /// <summary>Gets or sets the line tax in USD.</summary>
    public decimal? Tax { get; set; } = 0m;

    /// <summary>Gets a value indicating whether the line sells one serialized piece.</summary>
    public bool IsPiece => PieceId is not null;
}
