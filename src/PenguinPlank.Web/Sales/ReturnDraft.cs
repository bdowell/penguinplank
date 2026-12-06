using System.Globalization;
using PenguinPlank.Contracts.Sales;

namespace PenguinPlank.Web.Sales;

/// <summary>The values typed into the return form, with validation and conversion to the API contract.</summary>
public sealed class ReturnDraft
{
    /// <summary>The disposition that puts the stock back on a shelf.</summary>
    public const string Restock = "Restock";

    /// <summary>The disposition that holds the stock out of Available_Stock.</summary>
    public const string Quarantine = "Quarantine";

    /// <summary>The disposition that records the stock as destroyed.</summary>
    public const string Scrap = "Scrap";

    /// <summary>The longest reason the server accepts.</summary>
    public const int MaximumReasonLength = 1000;

    /// <summary>Gets the dispositions in display order.</summary>
    public static IReadOnlyList<string> Dispositions { get; } = [Restock, Quarantine, Scrap];

    /// <summary>Gets or sets the sale line being returned.</summary>
    public Guid? SaleLineId { get; set; }

    /// <summary>Gets or sets the returned quantity.</summary>
    public int? Quantity { get; set; } = 1;

    /// <summary>Gets or sets the refund in USD.</summary>
    public decimal? RefundAmount { get; set; }

    /// <summary>Gets or sets the disposition.</summary>
    public string? Disposition { get; set; } = Restock;

    /// <summary>Gets or sets the Location id text that receives a restocked return.</summary>
    public string? LocationId { get; set; }

    /// <summary>Gets or sets the reason.</summary>
    public string? Reason { get; set; }

    /// <summary>Gets a value indicating whether the chosen disposition needs a destination Location.</summary>
    public bool NeedsLocation => string.Equals(Disposition, Restock, StringComparison.Ordinal);

    /// <summary>Gets a value indicating whether the chosen disposition needs a reason.</summary>
    public bool NeedsReason => string.Equals(Disposition, Scrap, StringComparison.Ordinal);

    /// <summary>Lists every problem that stops the return from being sent.</summary>
    /// <returns>The problems; empty when the return is valid.</returns>
    public IReadOnlyList<string> Validate()
    {
        List<string> problems = [];
        if (SaleLineId is null)
        {
            problems.Add("Choose the sale line being returned.");
        }

        if (Quantity is null or < 1)
        {
            problems.Add("Enter a returned quantity of at least 1.");
        }

        if (RefundAmount is null or < 0)
        {
            problems.Add("Enter a refund of 0 or more.");
        }

        if (!Dispositions.Contains(Disposition ?? string.Empty, StringComparer.Ordinal))
        {
            problems.Add("Choose Restock, Quarantine, or Scrap.");
        }

        if (NeedsLocation && (!Guid.TryParse(LocationId?.Trim(), out Guid location) || location == Guid.Empty))
        {
            problems.Add("The workshop could not be found, so the item cannot be restocked. Reload the page and try again.");
        }

        if (NeedsReason && string.IsNullOrWhiteSpace(Reason))
        {
            problems.Add("A reason is required to scrap a returned item.");
        }

        if (Reason is { } reason && reason.Trim().Length > MaximumReasonLength)
        {
            problems.Add($"The reason must be at most {MaximumReasonLength} characters.");
        }

        return problems;
    }

    /// <summary>Gets text that is equal for equal returns, used to decide whether a retry may reuse its key.</summary>
    /// <param name="saleId">The sale being returned against.</param>
    /// <returns>The signature.</returns>
    public string Signature(Guid saleId) => string.Join(
        '|',
        saleId,
        SaleLineId,
        Quantity?.ToString(CultureInfo.InvariantCulture),
        RefundAmount?.ToString(CultureInfo.InvariantCulture),
        Disposition,
        NeedsLocation ? LocationId?.Trim() : null,
        Reason?.Trim());

    /// <summary>Builds the API contract. Call only after <see cref="Validate"/> returns no problems.</summary>
    /// <returns>The contract.</returns>
    /// <remarks>The Location is sent only for Restock because the server refuses it for the other dispositions.</remarks>
    public SaleReturnContract ToContract() => new()
    {
        SaleLineId = SaleLineId,
        Quantity = Quantity,
        RefundAmount = RefundAmount,
        Disposition = Disposition,
        LocationId = NeedsLocation && Guid.TryParse(LocationId?.Trim(), out Guid location) ? location : null,
        Reason = string.IsNullOrWhiteSpace(Reason) ? null : Reason.Trim(),
    };
}
