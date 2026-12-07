using System.Globalization;
using PenguinPlank.Contracts.Inventory;
using PenguinPlank.Contracts.Sales;

namespace PenguinPlank.Web.Sales;

/// <summary>The values typed into the sale entry form, with validation and conversion to the API contract.</summary>
public sealed class SaleDraft
{
    /// <summary>The longest channel name the server accepts.</summary>
    public const int MaximumChannelLength = 64;

    /// <summary>The longest external reference the server accepts.</summary>
    public const int MaximumExternalReferenceLength = 128;

    /// <summary>The channel suggested for a new sale.</summary>
    public const string DefaultChannel = "Event";

    /// <summary>The payment method value for cash.</summary>
    public const string Cash = "Cash";

    /// <summary>The payment method value for card.</summary>
    public const string Card = "Card";

    /// <summary>Gets or sets the sale date.</summary>
    public DateOnly? SaleDate { get; set; }

    /// <summary>Gets or sets the channel.</summary>
    public string? Channel { get; set; } = DefaultChannel;

    /// <summary>Gets or sets the Event id text, optional.</summary>
    public string? EventId { get; set; }

    /// <summary>Gets or sets the sale Location id text, optional when an Event is named.</summary>
    public string? LocationId { get; set; }

    /// <summary>Gets or sets the external reference, optional.</summary>
    public string? ExternalReference { get; set; }

    /// <summary>Gets or sets the payment method: <see cref="Cash"/>, <see cref="Card"/>, or blank.</summary>
    public string? PaymentMethod { get; set; }

    /// <summary>Gets the lines entered so far.</summary>
    public List<SaleLineDraft> Lines { get; } = [];

    /// <summary>Adds an identified item as a sale line.</summary>
    /// <param name="item">A found, non-archived lookup result.</param>
    /// <returns><see langword="true"/> when a line was added or an existing line's quantity grew.</returns>
    /// <remarks>
    /// A quantity-tracked variant already on the sale gets one more unit. A serialized piece is added once, because a
    /// piece can be sold only once (requirement 9.6).
    /// </remarks>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="item"/> is <see langword="null"/>.</exception>
    public bool AddItem(ItemLookupResponse item)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (!item.Found || item.IsArchived || item.VariantId is not { } variantId)
        {
            return false;
        }

        if (item.PieceId is { } pieceId)
        {
            if (Lines.Any(line => line.PieceId == pieceId))
            {
                return false;
            }

            Lines.Add(new SaleLineDraft { VariantId = variantId, PieceId = pieceId, Label = LabelFor(item), Quantity = 1 });
            return true;
        }

        SaleLineDraft? existing = Lines.FirstOrDefault(line => line.VariantId == variantId && line.PieceId is null);
        if (existing is null)
        {
            Lines.Add(new SaleLineDraft { VariantId = variantId, Label = LabelFor(item), Quantity = 1 });
        }
        else
        {
            existing.Quantity = (existing.Quantity ?? 0) + 1;
        }

        return true;
    }

    /// <summary>Lists every problem that stops the sale from being sent.</summary>
    /// <returns>The problems; empty when the sale is valid.</returns>
    public IReadOnlyList<string> Validate()
    {
        List<string> problems = [];
        if (SaleDate is null)
        {
            problems.Add("Enter the sale date.");
        }

        if (string.IsNullOrWhiteSpace(Channel))
        {
            problems.Add("Enter the sales channel.");
        }
        else if (Channel.Trim().Length > MaximumChannelLength)
        {
            problems.Add($"The channel must be at most {MaximumChannelLength} characters.");
        }

        if (ExternalReference is { } reference && reference.Trim().Length > MaximumExternalReferenceLength)
        {
            problems.Add($"The external reference must be at most {MaximumExternalReferenceLength} characters.");
        }

        if (!IsBlankOrId(EventId))
        {
            problems.Add("The event id must be a valid id.");
        }

        if (!IsBlankOrId(LocationId))
        {
            problems.Add("The location id must be a valid id.");
        }

        if (string.IsNullOrWhiteSpace(EventId) && string.IsNullOrWhiteSpace(LocationId))
        {
            problems.Add("The workshop could not be found, so a sale without an event cannot be recorded. Reload the page and try again.");
        }

        if (!string.IsNullOrWhiteSpace(PaymentMethod) && !IsPaymentMethod(PaymentMethod))
        {
            problems.Add("Choose Cash or Card, or leave the payment method blank.");
        }

        if (Lines.Count == 0)
        {
            problems.Add("Add at least one item to the sale.");
        }

        for (int index = 0; index < Lines.Count; index++)
        {
            AddLineProblems(problems, Lines[index], index + 1);
        }

        return problems;
    }

    /// <summary>Gets text that is equal for equal sales, used to decide whether a retry may reuse its key.</summary>
    /// <returns>The signature.</returns>
    public string Signature() => string.Join(
        '|',
        SaleDate?.ToString("O", CultureInfo.InvariantCulture),
        Channel?.Trim(),
        EventId?.Trim(),
        LocationId?.Trim(),
        ExternalReference?.Trim(),
        PaymentMethod?.Trim(),
        string.Join(
            ';',
            Lines.Select(line => string.Join(
                ',',
                line.VariantId,
                line.PieceId,
                line.Quantity?.ToString(CultureInfo.InvariantCulture),
                line.UnitPrice?.ToString(CultureInfo.InvariantCulture),
                line.LineDiscount?.ToString(CultureInfo.InvariantCulture),
                line.Tax?.ToString(CultureInfo.InvariantCulture)))));

    /// <summary>Builds the API contract. Call only after <see cref="Validate"/> returns no problems.</summary>
    /// <returns>The contract.</returns>
    public SaleContract ToContract() => new()
    {
        SaleDate = SaleDate,
        Channel = Channel?.Trim(),
        EventId = ParseOptionalId(EventId),
        LocationId = ParseOptionalId(LocationId),
        ExternalReference = string.IsNullOrWhiteSpace(ExternalReference) ? null : ExternalReference.Trim(),
        PaymentMethod = string.IsNullOrWhiteSpace(PaymentMethod) ? null : PaymentMethod.Trim(),
        Lines = [.. Lines.Select(line => new SaleLineContract
        {
            VariantId = line.VariantId,
            PieceId = line.PieceId,
            Quantity = line.Quantity,
            UnitPrice = line.UnitPrice,
            LineDiscount = line.LineDiscount,
            Tax = line.Tax,
        })],
    };

    private static string LabelFor(ItemLookupResponse item)
    {
        string name = string.IsNullOrWhiteSpace(item.VariantName) ? item.Sku ?? "Item" : $"{item.Sku} ({item.VariantName})";
        return string.IsNullOrWhiteSpace(item.PieceCode) ? name : $"{name}, piece {item.PieceCode}";
    }

    private static void AddLineProblems(List<string> problems, SaleLineDraft line, int number)
    {
        string name = $"Line {number} ({line.Label})";
        if (line.Quantity is null or < 1)
        {
            problems.Add($"{name}: enter a whole quantity of at least 1.");
        }
        else if (line.IsPiece && line.Quantity != 1)
        {
            problems.Add($"{name}: a serialized piece is sold one at a time.");
        }

        if (line.UnitPrice is null or < 0)
        {
            problems.Add($"{name}: enter a unit price of 0 or more.");
        }

        if (line.LineDiscount is null or < 0)
        {
            problems.Add($"{name}: enter a discount of 0 or more.");
        }
        else if (line.UnitPrice is { } price && line.Quantity is { } quantity && line.LineDiscount > price * quantity)
        {
            problems.Add($"{name}: the discount cannot exceed the line price.");
        }

        if (line.Tax is null or < 0)
        {
            problems.Add($"{name}: enter a tax of 0 or more.");
        }
    }

    private static bool IsPaymentMethod(string value) =>
        string.Equals(value.Trim(), Cash, StringComparison.OrdinalIgnoreCase)
        || string.Equals(value.Trim(), Card, StringComparison.OrdinalIgnoreCase);

    private static bool IsBlankOrId(string? text) =>
        string.IsNullOrWhiteSpace(text) || (Guid.TryParse(text.Trim(), out Guid id) && id != Guid.Empty);

    private static Guid? ParseOptionalId(string? text) =>
        !string.IsNullOrWhiteSpace(text) && Guid.TryParse(text.Trim(), out Guid id) ? id : null;
}
