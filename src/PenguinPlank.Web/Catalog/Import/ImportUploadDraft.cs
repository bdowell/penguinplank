using PenguinPlank.Web.Api;

namespace PenguinPlank.Web.Catalog.Import;

/// <summary>The upload form values. The server remains the authority on validity.</summary>
public sealed class ImportUploadDraft
{
    /// <summary>The unit of measure the form starts with (requirement 17.2).</summary>
    public const string DefaultUnitOfMeasure = "each";

    /// <summary>Gets or sets the chosen Shopify connection, or <see langword="null"/> until one is chosen.</summary>
    public Guid? ConnectionId { get; set; }

    /// <summary>Gets or sets the unit of measure for new variants.</summary>
    public string UnitOfMeasure { get; set; } = DefaultUnitOfMeasure;

    /// <summary>Gets or sets a value indicating whether archived Shopify products are included.</summary>
    public bool IncludeArchived { get; set; }

    /// <summary>Checks the values the form can verify without the server.</summary>
    /// <param name="fileSizeBytes">The chosen file's size, or <see langword="null"/> when no file is chosen.</param>
    /// <returns>The problems found, or an empty list.</returns>
    public IReadOnlyList<string> Validate(long? fileSizeBytes)
    {
        var problems = new List<string>();
        if (ConnectionId is null)
        {
            problems.Add("Choose a Shopify connection.");
        }

        if (string.IsNullOrWhiteSpace(UnitOfMeasure))
        {
            problems.Add("Unit of measure is required.");
        }

        if (fileSizeBytes is null)
        {
            problems.Add("Choose a CSV file.");
        }
        else if (ImportUploadLimits.IsTooLarge(fileSizeBytes.Value))
        {
            problems.Add(ImportUploadLimits.DescribeTooLarge(fileSizeBytes.Value));
        }

        return problems;
    }

    /// <summary>Builds the upload options from validated values.</summary>
    /// <param name="fileName">The chosen file's name.</param>
    /// <returns>The options to send with the upload.</returns>
    /// <exception cref="InvalidOperationException">Thrown when no connection is chosen.</exception>
    public ImportPreviewUploadOptions ToOptions(string? fileName)
    {
        if (ConnectionId is not { } connectionId)
        {
            throw new InvalidOperationException("A connection must be chosen before building upload options.");
        }

        return new ImportPreviewUploadOptions(connectionId, UnitOfMeasure.Trim(), IncludeArchived, fileName);
    }
}
