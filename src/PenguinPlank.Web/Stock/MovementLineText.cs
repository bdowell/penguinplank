using System.Globalization;
using PenguinPlank.Contracts.Catalog;
using PenguinPlank.Contracts.Inventory;
using PenguinPlank.Web.Catalog;

namespace PenguinPlank.Web.Stock;

/// <summary>Names and signs a movement line for the Movements view (requirement 4.2).</summary>
public static class MovementLineText
{
    /// <summary>The minus sign shown before a quantity that left the workshop (U+2212, not a hyphen).</summary>
    public const string MinusSign = "\u2212";

    /// <summary>The text colour class for a quantity that came into the workshop.</summary>
    public const string AddedClass = "text-success";

    /// <summary>The text colour class for a quantity that left the workshop.</summary>
    public const string RemovedClass = "text-danger";

    /// <summary>The text colour class for a zero quantity.</summary>
    public const string UnchangedClass = "text-body-secondary";

    /// <summary>Builds the shown line.</summary>
    /// <param name="movement">The movement the line belongs to.</param>
    /// <param name="line">The line.</param>
    /// <param name="variantsById">The variants the page read, by identifier.</param>
    /// <param name="variants">The same variants as a list, used for the label of an unknown variant.</param>
    /// <param name="productNames">The product names by product identifier.</param>
    /// <param name="workshopLocationId">The workshop Location identifier, or <see cref="Guid.Empty"/> when it is not known.</param>
    /// <returns>
    /// The product name (the SKU when the product is not known), the variant name and the SKU for a known variant;
    /// <see cref="StockMessages.VariantLabel"/> and empty names otherwise; and the signed quantity from
    /// <see cref="MovementLineSign.For"/> with its text, words and colour.
    /// </returns>
    public static MovementLineModel Build(
        InventoryMovementResponse movement,
        InventoryMovementLineResponse line,
        IReadOnlyDictionary<Guid, VariantResponse> variantsById,
        IReadOnlyList<VariantResponse> variants,
        IReadOnlyDictionary<Guid, string> productNames,
        Guid workshopLocationId)
    {
        ArgumentNullException.ThrowIfNull(movement);
        ArgumentNullException.ThrowIfNull(line);
        ArgumentNullException.ThrowIfNull(variantsById);
        ArgumentNullException.ThrowIfNull(variants);
        ArgumentNullException.ThrowIfNull(productNames);
        int signed = MovementLineSign.For(movement, line, workshopLocationId);
        string quantityText = QuantityText(signed);
        string accessibleText = AccessibleText(signed);
        string toneClass = ToneClass(signed);
        if (!variantsById.TryGetValue(line.VariantId, out VariantResponse? variant))
        {
            return new MovementLineModel(
                false, StockMessages.VariantLabel(line.VariantId, variants), string.Empty, string.Empty, signed, quantityText, accessibleText, toneClass);
        }

        string productName = productNames.TryGetValue(variant.ProductId, out string? name) && !string.IsNullOrWhiteSpace(name)
            ? name.Trim()
            : variant.Sku;
        return new MovementLineModel(
            true, productName, VariantNameText.For(variant), variant.Sku, signed, quantityText, accessibleText, toneClass);
    }

    /// <summary>Formats a signed quantity: "+3", "−2" (U+2212) or "0".</summary>
    /// <param name="signedQuantity">The signed quantity.</param>
    /// <returns>The text.</returns>
    public static string QuantityText(int signedQuantity)
    {
        string magnitude = Magnitude(signedQuantity);
        return signedQuantity switch
        {
            > 0 => "+" + magnitude,
            < 0 => MinusSign + magnitude,
            _ => magnitude,
        };
    }

    /// <summary>Words the direction so it is not shown by colour or sign alone: "added 3", "removed 2" or "no change".</summary>
    /// <param name="signedQuantity">The signed quantity.</param>
    /// <returns>The text.</returns>
    public static string AccessibleText(int signedQuantity) => signedQuantity switch
    {
        > 0 => "added " + Magnitude(signedQuantity),
        < 0 => "removed " + Magnitude(signedQuantity),
        _ => "no change",
    };

    /// <summary>Chooses the quantity's text colour class.</summary>
    /// <param name="signedQuantity">The signed quantity.</param>
    /// <returns><see cref="AddedClass"/>, <see cref="RemovedClass"/> or <see cref="UnchangedClass"/>.</returns>
    public static string ToneClass(int signedQuantity) => signedQuantity switch
    {
        > 0 => AddedClass,
        < 0 => RemovedClass,
        _ => UnchangedClass,
    };

    // Widened to long so int.MinValue has a magnitude.
    private static string Magnitude(int signedQuantity) =>
        Math.Abs((long)signedQuantity).ToString("N0", CultureInfo.CurrentCulture);
}
