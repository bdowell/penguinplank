namespace PenguinPlank.Web.Catalog;

/// <summary>A field on the new-variant form that the page can focus.</summary>
public enum VariantCreateField
{
    /// <summary>The product selector.</summary>
    Product,

    /// <summary>The Variant_Name field.</summary>
    Name,

    /// <summary>The SKU field.</summary>
    Sku,

    /// <summary>The tracking mode selector.</summary>
    TrackingMode,

    /// <summary>The unit of measure field.</summary>
    UnitOfMeasure,

    /// <summary>The barcode field.</summary>
    Barcode,

    /// <summary>The case pack field.</summary>
    CasePack,

    /// <summary>The retail price field.</summary>
    RetailPrice,

    /// <summary>The wholesale price field.</summary>
    WholesalePrice,

    /// <summary>The dimension fields; focus lands on the dimension unit.</summary>
    Dimensions,
}
