namespace PenguinPlank.Web.Api;

/// <summary>Filters for <c>GET /api/v1/inventory/movements</c>.</summary>
public sealed record InventoryMovementQuery
{
    /// <summary>Gets the variant filter.</summary>
    public Guid? VariantId { get; init; }

    /// <summary>Gets the location filter.</summary>
    public Guid? LocationId { get; init; }

    /// <summary>Gets the movement type name filter, for example <c>Receipt</c>.</summary>
    public string? MovementType { get; init; }

    /// <summary>Gets the earliest movement instant included.</summary>
    public DateTimeOffset? FromDate { get; init; }

    /// <summary>Gets the latest movement instant included.</summary>
    public DateTimeOffset? ToDate { get; init; }

    /// <summary>Gets the paging options.</summary>
    public PagingOptions Paging { get; init; } = new();

    /// <summary>Builds the query string, including the leading <c>?</c> when non-empty.</summary>
    /// <returns>The query string.</returns>
    public string ToQueryString() => QueryStringBuilder.Build(
    [
        new("variantId", QueryStringBuilder.Id(VariantId)),
        new("locationId", QueryStringBuilder.Id(LocationId)),
        new("movementType", MovementType),
        new("fromDate", QueryStringBuilder.Instant(FromDate)),
        new("toDate", QueryStringBuilder.Instant(ToDate)),
        .. Paging.ToParameters(),
    ]);
}
