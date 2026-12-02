using System.Globalization;
using PenguinPlank.Contracts.Inventory;

namespace PenguinPlank.Web.Stock;

/// <summary>The values typed into a stock entry form, with validation and conversion to API contracts.</summary>
public sealed class StockEntryDraft
{
    /// <summary>The maximum length of a reason.</summary>
    public const int MaximumReasonLength = 1000;

    /// <summary>Gets or sets the selected variant.</summary>
    public Guid? VariantId { get; set; }

    /// <summary>Gets or sets the piece id text, used for serialized variants.</summary>
    public string? PieceId { get; set; }

    /// <summary>Gets or sets the quantity for receipts, transfers, damage, and donations.</summary>
    public int? Quantity { get; set; }

    /// <summary>Gets or sets the signed quantity for an adjustment.</summary>
    public int? SignedQuantity { get; set; }

    /// <summary>Gets or sets the Location id text: the receiving, source, or adjusted Location.</summary>
    public string? LocationId { get; set; }

    /// <summary>Gets or sets the destination Location id text of a transfer.</summary>
    public string? DestinationLocationId { get; set; }

    /// <summary>Gets or sets the reason or note.</summary>
    public string? Reason { get; set; }

    /// <summary>Lists every problem that stops the entry from being sent.</summary>
    /// <param name="kind">The kind of entry.</param>
    /// <returns>The problems; empty when the entry is valid.</returns>
    public IReadOnlyList<string> Validate(StockEntryKind kind)
    {
        List<string> problems = [];
        if (VariantId is null)
        {
            problems.Add("Choose a variant.");
        }

        if (!string.IsNullOrWhiteSpace(PieceId) && !Guid.TryParse(PieceId.Trim(), out _))
        {
            problems.Add("The piece id must be a valid id.");
        }

        if (kind == StockEntryKind.Adjustment)
        {
            if (SignedQuantity is null or 0)
            {
                problems.Add("Enter a quantity change other than zero.");
            }

            if (string.IsNullOrWhiteSpace(Reason))
            {
                problems.Add("A reason is required for an adjustment.");
            }
        }
        else if (Quantity is null or < 1)
        {
            problems.Add("Enter a quantity of at least 1.");
        }

        if (Reason is { } reason && reason.Trim().Length > MaximumReasonLength)
        {
            problems.Add($"The reason must be at most {MaximumReasonLength} characters.");
        }

        bool hasLocation = TryParseId(LocationId, out Guid location);
        if (!hasLocation)
        {
            problems.Add(LocationProblem(kind));
        }

        if (kind == StockEntryKind.Transfer)
        {
            bool hasDestination = TryParseId(DestinationLocationId, out Guid destination);
            if (!hasDestination)
            {
                problems.Add("Enter the destination location id.");
            }
            else if (hasLocation && location == destination)
            {
                problems.Add("The destination must differ from the source.");
            }
        }

        return problems;
    }

    /// <summary>Gets text that is equal for equal commands, used to decide whether a retry may reuse a key.</summary>
    /// <param name="kind">The kind of entry.</param>
    /// <returns>The signature.</returns>
    public string Signature(StockEntryKind kind) => string.Join(
        '|',
        kind,
        VariantId,
        PieceId?.Trim(),
        Quantity?.ToString(CultureInfo.InvariantCulture),
        SignedQuantity?.ToString(CultureInfo.InvariantCulture),
        LocationId?.Trim(),
        DestinationLocationId?.Trim(),
        Reason?.Trim());

    /// <summary>Builds a receipt. Call only after <see cref="Validate"/> returns no problems.</summary>
    /// <returns>The contract.</returns>
    public ReceiveStockContract ToReceipt() => new()
    {
        LocationId = ParseId(LocationId),
        Lines = [ToLine()],
        Reason = TrimmedReason(),
    };

    /// <summary>Builds a transfer. Call only after <see cref="Validate"/> returns no problems.</summary>
    /// <returns>The contract.</returns>
    public TransferStockContract ToTransfer() => new()
    {
        SourceLocationId = ParseId(LocationId),
        DestinationLocationId = ParseId(DestinationLocationId),
        Lines = [ToLine()],
        Reason = TrimmedReason(),
    };

    /// <summary>Builds a damage or donation. Call only after <see cref="Validate"/> returns no problems.</summary>
    /// <param name="kind">Damage or Donation.</param>
    /// <returns>The contract.</returns>
    public DamageOrDonationContract ToRemoval(StockEntryKind kind) => new()
    {
        MovementType = kind == StockEntryKind.Donation ? "Donation" : "Damage",
        SourceLocationId = ParseId(LocationId),
        Lines = [ToLine()],
        Reason = TrimmedReason(),
    };

    /// <summary>Builds an adjustment. Call only after <see cref="Validate"/> returns no problems.</summary>
    /// <returns>The contract.</returns>
    public AdjustStockContract ToAdjustment() => new()
    {
        LocationId = ParseId(LocationId),
        VariantId = VariantId ?? Guid.Empty,
        PieceId = PieceGuid(),
        SignedQuantity = SignedQuantity ?? 0,
        Reason = TrimmedReason() ?? string.Empty,
    };

    private static string LocationProblem(StockEntryKind kind) => kind switch
    {
        StockEntryKind.Transfer or StockEntryKind.Damage or StockEntryKind.Donation => "Enter the source location id.",
        _ => "Enter the location id.",
    };

    private static bool TryParseId(string? text, out Guid id)
    {
        id = Guid.Empty;
        return !string.IsNullOrWhiteSpace(text) && Guid.TryParse(text.Trim(), out id) && id != Guid.Empty;
    }

    private static Guid ParseId(string? text) => TryParseId(text, out Guid id) ? id : Guid.Empty;

    private Guid? PieceGuid() => Guid.TryParse(PieceId?.Trim(), out Guid piece) ? piece : null;

    private string? TrimmedReason() => string.IsNullOrWhiteSpace(Reason) ? null : Reason.Trim();

    private StockLineContract ToLine() => new()
    {
        VariantId = VariantId ?? Guid.Empty,
        PieceId = PieceGuid(),
        Quantity = Quantity ?? 0,
    };
}
