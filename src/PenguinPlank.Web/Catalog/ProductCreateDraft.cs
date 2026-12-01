using PenguinPlank.Contracts.Catalog;

namespace PenguinPlank.Web.Catalog;

/// <summary>The form values for a new product. The server remains the authority on validity.</summary>
public sealed class ProductCreateDraft
{
    /// <summary>Gets or sets the product name.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Gets or sets the category.</summary>
    public string? Category { get; set; }

    /// <summary>Gets or sets the public description.</summary>
    public string? PublicDescription { get; set; }

    /// <summary>Gets or sets the internal notes.</summary>
    public string? InternalNotes { get; set; }

    /// <summary>Checks the values the form can verify without the server.</summary>
    /// <returns>The problems found, or an empty list.</returns>
    public IReadOnlyList<string> Validate()
    {
        var problems = new List<string>();
        if (string.IsNullOrWhiteSpace(Name))
        {
            problems.Add("Name is required.");
        }
        else if (Name.Trim().Length > ProductDraft.MaximumNameLength)
        {
            problems.Add($"Name must be {ProductDraft.MaximumNameLength} characters or fewer.");
        }

        return problems;
    }

    /// <summary>Builds the create request, trimming text and treating blank optional text as absent.</summary>
    /// <returns>The request.</returns>
    public CreateProductContract ToContract() => new()
    {
        Name = Name.Trim(),
        Category = DraftText.OrNull(Category),
        PublicDescription = DraftText.OrNull(PublicDescription),
        InternalNotes = DraftText.OrNull(InternalNotes),
    };
}
