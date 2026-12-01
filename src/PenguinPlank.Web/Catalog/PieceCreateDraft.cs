using PenguinPlank.Contracts.Catalog;

namespace PenguinPlank.Web.Catalog;

/// <summary>The form values for a new piece. The server remains the authority on validity.</summary>
public sealed class PieceCreateDraft
{
    /// <summary>Gets or sets the owning serialized variant.</summary>
    public Guid? VariantId { get; set; }

    /// <summary>Gets or sets the optional piece code.</summary>
    public string? PieceCode { get; set; }

    /// <summary>Gets or sets the actual finish.</summary>
    public string? Finish { get; set; }

    /// <summary>Gets or sets the maker's story.</summary>
    public string? Story { get; set; }

    /// <summary>Gets or sets the production date.</summary>
    public DateTimeOffset? ProductionDate { get; set; }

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

    /// <summary>Checks the values the form can verify without the server.</summary>
    /// <returns>Every problem found, or an empty list.</returns>
    public IReadOnlyList<string> Validate()
    {
        var problems = new List<string>();
        if (VariantId is null || VariantId == Guid.Empty)
        {
            problems.Add("Variant is required.");
        }

        DraftDimensions.Validate(Length, Width, Thickness, Diameter, DimensionUnit, problems);
        return problems;
    }

    /// <summary>Builds the create request, trimming text and treating blank optional text as absent.</summary>
    /// <returns>The request.</returns>
    /// <exception cref="InvalidOperationException">Thrown when the variant is missing; call <see cref="Validate"/> first.</exception>
    public CreatePieceContract ToContract()
    {
        if (VariantId is null)
        {
            throw new InvalidOperationException("The draft must be valid before it is converted to a request.");
        }

        return new CreatePieceContract
        {
            VariantId = VariantId.Value,
            PieceCode = DraftText.OrNull(PieceCode),
            Finish = DraftText.OrNull(Finish),
            Story = DraftText.OrNull(Story),
            ProductionDate = ProductionDate,
            Dimensions = DraftDimensions.ToContract(Length, Width, Thickness, Diameter, DimensionUnit),
        };
    }
}
