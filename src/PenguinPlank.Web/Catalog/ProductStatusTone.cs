using PenguinPlank.Contracts.Catalog;
using PenguinPlank.Web.Emphasis;

namespace PenguinPlank.Web.Catalog;

/// <summary>Chooses the status badges shown for a product on the Products page (requirement 2.2).</summary>
public static class ProductStatusTone
{
    /// <summary>The publication state of a product that is not yet public.</summary>
    public const string DraftState = "Draft";

    /// <summary>The publication state of a product approved for public display.</summary>
    public const string PublicApprovedState = "PublicApproved";

    /// <summary>The badge text for a <see cref="PublicApprovedState"/> product.</summary>
    public const string PublishedText = "Published";

    /// <summary>The badge text added for an archived product.</summary>
    public const string ArchivedText = "Archived";

    /// <summary>The badge text when the publication state is missing.</summary>
    public const string UnknownText = "Unknown";

    /// <summary>Returns the badges for <paramref name="product"/>, matching state names case-insensitively.</summary>
    /// <param name="product">The product to describe.</param>
    /// <returns>
    /// The publication badge (Neutral "Draft", Success "Published", or the raw state in Neutral when unknown),
    /// followed by a Neutral "Archived" badge when the product is not active.
    /// </returns>
    public static IReadOnlyList<StatusBadgeModel> For(ProductResponse product)
    {
        ArgumentNullException.ThrowIfNull(product);

        List<StatusBadgeModel> badges = [PublicationBadge(product.PublicationState)];
        if (!product.IsActive)
        {
            badges.Add(new StatusBadgeModel(ArchivedText, Tone.Neutral));
        }

        return badges;
    }

    private static StatusBadgeModel PublicationBadge(string? state)
    {
        if (string.IsNullOrWhiteSpace(state))
        {
            return new StatusBadgeModel(UnknownText, Tone.Neutral);
        }

        string trimmed = state.Trim();
        return Is(trimmed, DraftState) ? new StatusBadgeModel(DraftState, Tone.Neutral)
            : Is(trimmed, PublicApprovedState) ? new StatusBadgeModel(PublishedText, Tone.Success)
            : new StatusBadgeModel(trimmed, Tone.Neutral);
    }

    private static bool Is(string state, string name) =>
        string.Equals(state, name, StringComparison.OrdinalIgnoreCase);
}
