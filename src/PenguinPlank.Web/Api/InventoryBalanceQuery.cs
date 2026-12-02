namespace PenguinPlank.Web.Api;

/// <summary>Filters for <c>GET /api/v1/inventory/balances</c>.</summary>
public sealed record InventoryBalanceQuery
{
    /// <summary>Gets the variant filter.</summary>
    public Guid? VariantId { get; init; }

    /// <summary>Gets the location filter.</summary>
    public Guid? LocationId { get; init; }

    /// <summary>Gets the paging options.</summary>
    public PagingOptions Paging { get; init; } = new();

    /// <summary>Builds the query string, including the leading <c>?</c> when non-empty.</summary>
    /// <returns>The query string.</returns>
    public string ToQueryString() => QueryStringBuilder.Build(
    [
        new("variantId", QueryStringBuilder.Id(VariantId)),
        new("locationId", QueryStringBuilder.Id(LocationId)),
        .. Paging.ToParameters(),
    ]);
}
