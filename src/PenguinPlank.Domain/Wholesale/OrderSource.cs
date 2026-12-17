using PenguinPlank.Domain.Common;
namespace PenguinPlank.Domain.Wholesale;

/// <summary>The marketplace an imported order came from.</summary>
public enum OrderSource
{
    /// <summary>A Faire wholesale order. It may be entered in Shopify and linked to that Shopify order.</summary>
    Faire = 0,

    /// <summary>An Etsy order. Etsy orders are not entered in Shopify, so they are never linked to a Shopify order.</summary>
    Etsy = 1,

    /// <summary>A Willaphant wholesale order received via email notification.</summary>
    Willaphant = 2,
}

/// <summary>Rules that differ by order source.</summary>
public static class OrderSourcePolicy
{
    /// <summary>Checks that an order may be linked to a Shopify order.</summary>
    /// <param name="source">The order's source.</param>
    /// <param name="reference">The normalized reference, or <see langword="null"/> to remove the link.</param>
    /// <returns>Success, or a validation failure for an Etsy or Willaphant order.</returns>
    public static Result CheckShopifyLink(OrderSource source, string? reference) =>
        (source == OrderSource.Etsy || source == OrderSource.Willaphant) && reference is not null
            ? Result.Failure(ErrorCode.Validation, $"{source} orders are not entered in Shopify, so they cannot be linked to a Shopify order.")
            : Result.Success();
}
