using PenguinPlank.Contracts.Catalog;
using PenguinPlank.Web.Api;
using PenguinPlank.Web.Catalog;

namespace PenguinPlank.Web.Stock;

/// <summary>Plain-language text for stock failures and for stock labels.</summary>
public static class StockMessages
{
    /// <summary>Describes a failed stock call, showing the server's own explanation when it gave one.</summary>
    /// <param name="error">The failure.</param>
    /// <returns>The text to show.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="error"/> is <see langword="null"/>.</exception>
    public static string Describe(ApiError error)
    {
        ArgumentNullException.ThrowIfNull(error);
        if (error.Kind is ApiErrorKind.Connectivity or ApiErrorKind.Unauthenticated or ApiErrorKind.Forbidden
            or ApiErrorKind.RateLimited or ApiErrorKind.Server)
        {
            return CatalogMessages.Describe(error);
        }

        string text = string.IsNullOrWhiteSpace(error.Detail) ? error.Title : $"{error.Title}: {error.Detail}";
        if (!string.IsNullOrWhiteSpace(error.ErrorCode))
        {
            text = $"{text} (Code: {error.ErrorCode})";
        }

        return string.IsNullOrWhiteSpace(error.CorrelationId) ? text : $"{text} (Reference: {error.CorrelationId})";
    }

    /// <summary>Names a variant for display.</summary>
    /// <param name="variantId">The variant id.</param>
    /// <param name="variants">The variants known to the page.</param>
    /// <returns>The SKU and name when known, otherwise the id.</returns>
    public static string VariantLabel(Guid variantId, IReadOnlyList<VariantResponse> variants)
    {
        ArgumentNullException.ThrowIfNull(variants);
        VariantResponse? variant = variants.FirstOrDefault(candidate => candidate.VariantId == variantId);
        if (variant is null)
        {
            return variantId.ToString();
        }

        return string.IsNullOrWhiteSpace(variant.Name) ? variant.Sku : $"{variant.Sku} ({variant.Name})";
    }
}
