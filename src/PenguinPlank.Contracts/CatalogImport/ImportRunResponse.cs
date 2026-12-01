namespace PenguinPlank.Contracts.CatalogImport;

/// <summary>
/// The result of a successful apply, or of a later run lookup (requirement 8.10).
/// </summary>
public sealed record ImportRunResponse
{
    /// <summary>The import run identifier.</summary>
    public required Guid RunId { get; init; }

    /// <summary>The preview that was applied.</summary>
    public required Guid PreviewId { get; init; }

    /// <summary>The number of products created.</summary>
    public required int ProductsCreated { get; init; }

    /// <summary>The number of products updated.</summary>
    public required int ProductsUpdated { get; init; }

    /// <summary>The number of products left unchanged.</summary>
    public required int ProductsUnchanged { get; init; }

    /// <summary>The number of variants created.</summary>
    public required int VariantsCreated { get; init; }

    /// <summary>The number of variants updated.</summary>
    public required int VariantsUpdated { get; init; }

    /// <summary>The number of variants left unchanged.</summary>
    public required int VariantsUnchanged { get; init; }

    /// <summary>The number of entity mappings created.</summary>
    public required int MappingsCreated { get; init; }

    /// <summary>The number of rows that were not selected.</summary>
    public required int RowsNotSelected { get; init; }

    /// <summary>When the run was applied (UTC).</summary>
    public required DateTimeOffset AppliedAtUtc { get; init; }
}
