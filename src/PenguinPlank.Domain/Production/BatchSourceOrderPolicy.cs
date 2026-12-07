using PenguinPlank.Domain.Common;

namespace PenguinPlank.Domain.Production;

/// <summary>The customer order a batch is made for.</summary>
/// <param name="Channel">The sales channel: "Faire", "Shopify" or "Etsy".</param>
/// <param name="OrderId">The stored order, when the channel's orders are stored in the app.</param>
/// <param name="OrderNumber">The order number shown to the user.</param>
public sealed record BatchSourceOrder(string Channel, Guid? OrderId, string OrderNumber)
{
    /// <summary>Gets the short label shown on batches, for example "Faire PVS5XPKGAX".</summary>
    public string Label => Channel + " " + OrderNumber;
}

/// <summary>Validates the order a batch is made for.</summary>
public static class BatchSourceOrderPolicy
{
    /// <summary>The longest channel name stored.</summary>
    public const int MaximumChannelLength = 20;

    /// <summary>The longest order number stored, matching the Faire order number column.</summary>
    public const int MaximumOrderNumberLength = 100;

    /// <summary>Gets the channels a batch can be made for.</summary>
    public static IReadOnlyList<string> Channels { get; } = ["Faire", "Shopify", "Etsy"];

    /// <summary>Validates and normalizes the source order; no source order is valid.</summary>
    /// <param name="source">The source order, or <see langword="null"/>.</param>
    /// <returns>The normalized source order, or a validation failure.</returns>
    public static Result<BatchSourceOrder?> Normalize(BatchSourceOrder? source)
    {
        if (source is null)
        {
            return Result.Success<BatchSourceOrder?>(null);
        }

        string? channel = Channels.FirstOrDefault(name => string.Equals(name, source.Channel?.Trim(), StringComparison.OrdinalIgnoreCase));
        if (channel is null)
        {
            return Result.Failure<BatchSourceOrder?>(ErrorCode.Validation, "The order channel must be Faire, Shopify or Etsy.");
        }

        string number = source.OrderNumber?.Trim() ?? string.Empty;
        if (number.Length is 0 or > MaximumOrderNumberLength || number.Any(char.IsControl))
        {
            return Result.Failure<BatchSourceOrder?>(ErrorCode.Validation, $"The order number must be 1 to {MaximumOrderNumberLength} characters.");
        }

        if (source.OrderId == Guid.Empty)
        {
            return Result.Failure<BatchSourceOrder?>(ErrorCode.Validation, "The order identifier is not valid.");
        }

        return Result.Success<BatchSourceOrder?>(new BatchSourceOrder(channel, source.OrderId, number));
    }

    /// <summary>Gets the batch statuses that no longer hold work for an order: completed and canceled.</summary>
    public static IReadOnlyList<string> ClosedStatuses { get; } = [BatchCompletionPolicy.CompletedBatchStatus, BatchRemovalPolicy.CanceledBatchStatus];

    /// <summary>Checks whether a batch with this status is still in progress for its order.</summary>
    /// <param name="status">The batch status.</param>
    /// <returns><see langword="true"/> unless the batch is completed or canceled.</returns>
    public static bool IsInProgress(string? status) => !ClosedStatuses.Contains(status, StringComparer.Ordinal);

    /// <summary>
    /// Refuses a new batch for an order when any of its products already has a batch in progress for that order, so the
    /// same order item is not made twice. A completed or canceled batch does not block a new one.
    /// </summary>
    /// <param name="source">The order the new batch is for.</param>
    /// <param name="variantIds">The products of the new batch.</param>
    /// <param name="inProgressVariantIds">The products that already have a batch in progress for the order.</param>
    /// <returns>Success, or an <see cref="ErrorCode.OrderItemInProduction"/> failure.</returns>
    public static Result CheckNotInProduction(
        BatchSourceOrder source,
        IEnumerable<Guid> variantIds,
        IReadOnlySet<Guid> inProgressVariantIds)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(variantIds);
        ArgumentNullException.ThrowIfNull(inProgressVariantIds);
        int blocked = variantIds.Distinct().Count(inProgressVariantIds.Contains);
        return blocked == 0
            ? Result.Success()
            : Result.Failure(
                ErrorCode.OrderItemInProduction,
                $"{(blocked == 1 ? "A product" : "Some products")} in this batch already {(blocked == 1 ? "has a batch" : "have batches")} in progress for {source.Channel} order {source.OrderNumber}. Finish or cancel that batch first.");
    }
}
