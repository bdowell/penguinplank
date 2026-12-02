using System.Globalization;
using System.Text;

namespace PenguinPlank.Application.Inventory;

/// <summary>
/// Builds the canonical text each stock command's idempotency payload hash is computed from
/// (requirements 2.8, 2.9). The same inputs always produce the same text, and any changed field
/// (location, line, quantity, piece, movement type, or reason) produces different text, so a reused key
/// with changed inputs is detected as a conflict.
/// </summary>
/// <remarks>
/// Pure functions with no I/O. The reason is written last so a reason that contains line breaks cannot be
/// confused with another field.
/// </remarks>
public static class StockCommandPayload
{
    /// <summary>Builds the canonical payload of a receipt.</summary>
    /// <param name="request">The receipt inputs.</param>
    /// <returns>The canonical payload text.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="request"/> is null.</exception>
    public static string Build(ReceiveStockRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var builder = new StringBuilder();
        AppendField(builder, "ReceiveStock");
        AppendField(builder, request.LocationId);
        AppendLines(builder, request.Lines);
        builder.Append(request.Reason ?? string.Empty);
        return builder.ToString();
    }

    /// <summary>Builds the canonical payload of a transfer.</summary>
    /// <param name="request">The transfer inputs.</param>
    /// <returns>The canonical payload text.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="request"/> is null.</exception>
    public static string Build(TransferStockRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var builder = new StringBuilder();
        AppendField(builder, "TransferStock");
        AppendField(builder, request.SourceLocationId);
        AppendField(builder, request.DestinationLocationId);
        AppendLines(builder, request.Lines);
        builder.Append(request.Reason ?? string.Empty);
        return builder.ToString();
    }

    /// <summary>Builds the canonical payload of an adjustment.</summary>
    /// <param name="request">The adjustment inputs.</param>
    /// <returns>The canonical payload text.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="request"/> is null.</exception>
    public static string Build(AdjustStockRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var builder = new StringBuilder();
        AppendField(builder, "AdjustStock");
        AppendField(builder, request.LocationId);
        AppendField(builder, request.VariantId);
        AppendField(builder, request.PieceId);
        AppendField(builder, request.SignedQuantity.ToString(CultureInfo.InvariantCulture));
        builder.Append(request.Reason);
        return builder.ToString();
    }

    /// <summary>Builds the canonical payload of a damage or donation.</summary>
    /// <param name="request">The removal inputs.</param>
    /// <returns>The canonical payload text.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="request"/> is null.</exception>
    public static string Build(DamageOrDonationRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var builder = new StringBuilder();
        AppendField(builder, request.MovementType.ToString());
        AppendField(builder, request.SourceLocationId);
        AppendLines(builder, request.Lines);
        builder.Append(request.Reason ?? string.Empty);
        return builder.ToString();
    }

    private static void AppendLines(StringBuilder builder, IReadOnlyList<StockLineRequest> lines)
    {
        foreach (StockLineRequest line in lines)
        {
            AppendField(builder, line.VariantId);
            AppendField(builder, line.PieceId);
            AppendField(builder, line.Quantity.ToString(CultureInfo.InvariantCulture));
        }
    }

    private static void AppendField(StringBuilder builder, Guid? value) =>
        AppendField(builder, value?.ToString("D", CultureInfo.InvariantCulture) ?? "-");

    private static void AppendField(StringBuilder builder, string value) =>
        builder.Append(value).Append('\n');
}
