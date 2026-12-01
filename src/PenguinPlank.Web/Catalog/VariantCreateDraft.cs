using PenguinPlank.Contracts.Catalog;

namespace PenguinPlank.Web.Catalog;

/// <summary>The form values for a new variant. The server remains the authority on validity.</summary>
public sealed class VariantCreateDraft
{
    /// <summary>The longest Variant_Name the form accepts before the server is asked.</summary>
    public const int MaximumNameLength = 200;

    /// <summary>Gets or sets the owning product.</summary>
    public Guid? ProductId { get; set; }

    /// <summary>Gets or sets the Variant_Name.</summary>
    public string? Name { get; set; }

    /// <summary>Gets or sets the SKU.</summary>
    public string Sku { get; set; } = string.Empty;

    /// <summary>Gets or sets the tracking mode ("Serialized" or "Quantity"); there is no default.</summary>
    public string? TrackingMode { get; set; }

    /// <summary>Gets or sets the unit of measure.</summary>
    public string UnitOfMeasure { get; set; } = string.Empty;

    /// <summary>Gets or sets the barcode.</summary>
    public string? Barcode { get; set; }

    /// <summary>Gets or sets the finish.</summary>
    public string? Finish { get; set; }

    /// <summary>Gets or sets the retail price in USD.</summary>
    public decimal? RetailPrice { get; set; }

    /// <summary>Gets or sets the wholesale price in USD.</summary>
    public decimal? WholesalePrice { get; set; }

    /// <summary>Gets or sets the wholesale case pack.</summary>
    public int? CasePack { get; set; }

    /// <summary>Gets or sets the length.</summary>
    public decimal? Length { get; set; }

    /// <summary>Gets or sets the width.</summary>
    public decimal? Width { get; set; }

    /// <summary>Gets or sets the thickness.</summary>
    public decimal? Thickness { get; set; }

    /// <summary>Gets or sets the diameter.</summary>
    public decimal? Diameter { get; set; }

    /// <summary>Gets or sets the unit the dimensions are measured in.</summary>
    public string? DimensionUnit { get; set; }

    /// <summary>Gets or sets the care profile reference.</summary>
    public Guid? CareProfileId { get; set; }

    /// <summary>Checks the values the form can verify without the server.</summary>
    /// <returns>Every problem found, or an empty list.</returns>
    public IReadOnlyList<string> Validate()
    {
        var problems = new List<string>();
        if (ProductId is null || ProductId == Guid.Empty)
        {
            problems.Add("Product is required.");
        }

        if (!string.IsNullOrWhiteSpace(Name) && Name.Trim().Length > MaximumNameLength)
        {
            problems.Add($"Variant name must be {MaximumNameLength} characters or fewer.");
        }

        if (string.IsNullOrWhiteSpace(Sku))
        {
            problems.Add("SKU is required.");
        }

        if (string.IsNullOrWhiteSpace(TrackingMode))
        {
            problems.Add("Tracking mode is required.");
        }

        if (string.IsNullOrWhiteSpace(UnitOfMeasure))
        {
            problems.Add("Unit of measure is required.");
        }

        if (RetailPrice is < 0)
        {
            problems.Add("Retail price cannot be negative.");
        }

        if (WholesalePrice is < 0)
        {
            problems.Add("Wholesale price cannot be negative.");
        }

        if (CasePack is < 1)
        {
            problems.Add("Case pack must be at least 1.");
        }

        DraftDimensions.Validate(Length, Width, Thickness, Diameter, DimensionUnit, problems);
        return problems;
    }

    /// <summary>Finds the first field, in form order, that <see cref="Validate"/> would report.</summary>
    /// <returns>The field to focus, or <see langword="null"/> when the draft has no problem.</returns>
    public VariantCreateField? FirstInvalidField()
    {
        if (ProductId is null || ProductId == Guid.Empty)
        {
            return VariantCreateField.Product;
        }

        if (!string.IsNullOrWhiteSpace(Name) && Name.Trim().Length > MaximumNameLength)
        {
            return VariantCreateField.Name;
        }

        if (string.IsNullOrWhiteSpace(Sku))
        {
            return VariantCreateField.Sku;
        }

        if (string.IsNullOrWhiteSpace(TrackingMode))
        {
            return VariantCreateField.TrackingMode;
        }

        if (string.IsNullOrWhiteSpace(UnitOfMeasure))
        {
            return VariantCreateField.UnitOfMeasure;
        }

        if (CasePack is < 1)
        {
            return VariantCreateField.CasePack;
        }

        if (RetailPrice is < 0)
        {
            return VariantCreateField.RetailPrice;
        }

        if (WholesalePrice is < 0)
        {
            return VariantCreateField.WholesalePrice;
        }

        var dimensionProblems = new List<string>();
        DraftDimensions.Validate(Length, Width, Thickness, Diameter, DimensionUnit, dimensionProblems);
        return dimensionProblems.Count > 0 ? VariantCreateField.Dimensions : null;
    }

    /// <summary>Builds the create request, trimming text and treating blank optional text as absent.</summary>
    /// <returns>The request.</returns>
    /// <exception cref="InvalidOperationException">Thrown when the product or tracking mode is missing; call <see cref="Validate"/> first.</exception>
    public CreateVariantContract ToContract()
    {
        if (ProductId is null || TrackingMode is null)
        {
            throw new InvalidOperationException("The draft must be valid before it is converted to a request.");
        }

        return new CreateVariantContract
        {
            ProductId = ProductId.Value,
            Sku = Sku.Trim(),
            TrackingMode = TrackingMode.Trim(),
            UnitOfMeasure = UnitOfMeasure.Trim(),
            Name = DraftText.OrNull(Name),
            Barcode = DraftText.OrNull(Barcode),
            Finish = DraftText.OrNull(Finish),
            RetailPrice = RetailPrice,
            WholesalePrice = WholesalePrice,
            CasePack = CasePack,
            CareProfileId = CareProfileId,
            Dimensions = DraftDimensions.ToContract(Length, Width, Thickness, Diameter, DimensionUnit),
        };
    }
}
