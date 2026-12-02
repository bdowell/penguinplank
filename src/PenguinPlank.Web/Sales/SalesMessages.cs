using System.Globalization;
using PenguinPlank.Web.Api;
using PenguinPlank.Web.Stock;

namespace PenguinPlank.Web.Sales;

/// <summary>Plain-language text for sale, return, reversal, and lookup outcomes.</summary>
public static class SalesMessages
{
    /// <summary>Describes a failed sales call, leading with a plain explanation for the common business rejections.</summary>
    /// <param name="error">The failure.</param>
    /// <returns>The text to show, including the server's own explanation and reference.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="error"/> is <see langword="null"/>.</exception>
    public static string Describe(ApiError error)
    {
        ArgumentNullException.ThrowIfNull(error);
        string text = StockMessages.Describe(error);
        string? lead = Lead(error.ErrorCode);
        return lead is null ? text : $"{lead} {text}";
    }

    /// <summary>Formats a USD amount.</summary>
    /// <param name="amount">The amount.</param>
    /// <returns>The amount with two decimals and the currency.</returns>
    public static string FormatMoney(decimal amount) =>
        string.Create(CultureInfo.InvariantCulture, $"{amount:0.00} USD");

    private static string? Lead(string? errorCode) => errorCode switch
    {
        "InsufficientStock" => "There is not enough stock at the sale location. Nothing was sold.",
        "EventClosed" => "That event is closed, so no more sales can be recorded for it. Nothing was sold.",
        "ArchivedRecord" => "An item on this sale is archived and cannot be sold.",
        "SerializedPieceUnavailable" => "A piece on this sale is already sold or not available.",
        "ReturnExceedsSoldQuantity" => "More was returned than was sold on that line.",
        "SaleAlreadyReversed" => "This sale was already reversed.",
        "IdempotencyConflict" => "This request was already sent with different details. Start a new entry.",
        _ => null,
    };
}
