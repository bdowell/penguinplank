namespace PenguinPlank.Web.Api;

/// <summary>Filters for <c>GET /api/v1/production-batches</c>.</summary>
public sealed record ProductionBatchListQuery
{
    /// <summary>Gets the batch status label filter.</summary>
    public string? Status { get; init; }

    /// <summary>Gets the exact priority filter.</summary>
    public int? Priority { get; init; }

    /// <summary>Gets the first local target date included.</summary>
    public DateOnly? TargetFrom { get; init; }

    /// <summary>Gets the last local target date included.</summary>
    public DateOnly? TargetTo { get; init; }

    /// <summary>Gets the variant filter.</summary>
    public Guid? VariantId { get; init; }

    /// <summary>Gets only batches made for this stored order, or <see langword="null" /> for any.</summary>
    public Guid? SourceOrderId { get; init; }

    /// <summary>Gets whether to list only in-progress batches made for an order.</summary>
    public bool InProgressForOrders { get; init; }

    /// <summary>Gets whether to list only batches still in production.</summary>
    public bool OpenOnly { get; init; }

    /// <summary>Gets the paging options.</summary>
    public PagingOptions Paging { get; init; } = new();

    /// <summary>Builds the query string, including the leading <c>?</c> when non-empty.</summary>
    /// <returns>The query string.</returns>
    public string ToQueryString() => QueryStringBuilder.Build(
    [
        new("status", Status),
        new("priority", QueryStringBuilder.Number(Priority)),
        new("targetFrom", QueryStringBuilder.Date(TargetFrom)),
        new("targetTo", QueryStringBuilder.Date(TargetTo)),
        new("variantId", QueryStringBuilder.Id(VariantId)),
        new("sourceOrderId", QueryStringBuilder.Id(SourceOrderId)),
        new("inProgressForOrders", InProgressForOrders ? "true" : null),
        new("open", OpenOnly ? "true" : null),
        .. Paging.ToParameters(),
    ]);
}
