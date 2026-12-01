using PenguinPlank.Contracts.Catalog;

namespace PenguinPlank.Web.Catalog;

/// <summary>
/// The editable form values for a piece. The piece code, production date, care version, and
/// publication state are not editable here; the server is the authority on validity.
/// </summary>
public sealed class PieceDraft
{
    /// <summary>Gets or sets the piece's actual finish.</summary>
    public string? Finish { get; set; }

    /// <summary>Gets or sets the maker's story.</summary>
    public string? Story { get; set; }

    /// <summary>Gets or sets the operational status label.</summary>
    public string? Status { get; set; }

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

    private bool HasDimensionValue => Length is not null || Width is not null || Thickness is not null || Diameter is not null;

    /// <summary>Creates a draft holding the values of a loaded piece.</summary>
    /// <param name="piece">The loaded piece.</param>
    /// <returns>The draft.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="piece"/> is <see langword="null"/>.</exception>
    public static PieceDraft From(PieceResponse piece)
    {
        ArgumentNullException.ThrowIfNull(piece);
        return new PieceDraft
        {
            Finish = piece.Finish,
            Story = piece.Story,
            Status = piece.Status,
            Length = piece.Dimensions?.Length,
            Width = piece.Dimensions?.Width,
            Thickness = piece.Dimensions?.Thickness,
            Diameter = piece.Dimensions?.Diameter,
            DimensionUnit = piece.Dimensions?.Unit,
        };
    }

    /// <summary>Checks the values the form can verify without the server.</summary>
    /// <returns>The problems found, or an empty list.</returns>
    public IReadOnlyList<string> Validate()
    {
        var problems = new List<string>();
        if (HasDimensionValue && string.IsNullOrWhiteSpace(DimensionUnit))
        {
            problems.Add("Choose a unit for the dimensions.");
        }

        if (new[] { Length, Width, Thickness, Diameter }.Any(value => value is <= 0))
        {
            problems.Add("Dimensions must be greater than zero.");
        }

        return problems;
    }

    /// <summary>Builds the edit request, trimming text and treating blank optional text as absent.</summary>
    /// <returns>The request.</returns>
    public UpdatePieceContract ToContract() => new()
    {
        Finish = DraftText.OrNull(Finish),
        Story = DraftText.OrNull(Story),
        Status = DraftText.OrNull(Status),
        Dimensions = HasDimensionValue
            ? new DimensionsContract
            {
                Length = Length,
                Width = Width,
                Thickness = Thickness,
                Diameter = Diameter,
                Unit = DraftText.OrNull(DimensionUnit),
            }
            : null,
    };
}
