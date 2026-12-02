using PenguinPlank.Web.Api;

namespace PenguinPlank.Web.Stock;

/// <summary>The filters of the balances and movements lists, with validation and conversion to API queries.</summary>
public sealed class StockFilterDraft
{
    /// <summary>The movement types the movements list can filter on.</summary>
    public static IReadOnlyList<string> MovementTypes { get; } =
        ["Receipt", "Transfer", "Sale", "Return", "Damage", "Donation", "Correction"];

    /// <summary>Gets or sets the variant filter.</summary>
    public Guid? VariantId { get; set; }

    /// <summary>Gets or sets the Location id text.</summary>
    public string? LocationId { get; set; }

    /// <summary>Gets or sets the movement type filter.</summary>
    public string? MovementType { get; set; }

    /// <summary>Gets or sets the first day to include.</summary>
    public DateTime? FromDate { get; set; }

    /// <summary>Gets or sets the last day to include.</summary>
    public DateTime? ToDate { get; set; }

    /// <summary>Copies the filters so later edits do not change an applied search.</summary>
    /// <returns>The copy.</returns>
    public StockFilterDraft Snapshot() => (StockFilterDraft)MemberwiseClone();

    /// <summary>Lists every problem with the filters.</summary>
    /// <returns>The problems; empty when the filters are valid.</returns>
    public IReadOnlyList<string> Validate()
    {
        List<string> problems = [];
        if (!string.IsNullOrWhiteSpace(LocationId) && !Guid.TryParse(LocationId.Trim(), out _))
        {
            problems.Add("The location id must be a valid id.");
        }

        if (FromDate is { } from && ToDate is { } to && to.Date < from.Date)
        {
            problems.Add("The to date must not be before the from date.");
        }

        return problems;
    }

    /// <summary>Builds the balances query. Call only after <see cref="Validate"/> returns no problems.</summary>
    /// <param name="paging">The paging.</param>
    /// <returns>The query.</returns>
    public InventoryBalanceQuery ToBalanceQuery(PagingOptions paging) => new()
    {
        VariantId = VariantId,
        LocationId = ParseLocation(),
        Paging = paging,
    };

    /// <summary>Builds the movements query. Call only after <see cref="Validate"/> returns no problems.</summary>
    /// <param name="paging">The paging.</param>
    /// <returns>The query; the to date is inclusive here and exclusive on the wire.</returns>
    public InventoryMovementQuery ToMovementQuery(PagingOptions paging) => new()
    {
        VariantId = VariantId,
        LocationId = ParseLocation(),
        MovementType = string.IsNullOrWhiteSpace(MovementType) ? null : MovementType,
        FromDate = FromDate is { } from ? StartOfDayUtc(from) : null,
        ToDate = ToDate is { } to ? StartOfDayUtc(to).AddDays(1) : null,
        Paging = paging,
    };

    private static DateTimeOffset StartOfDayUtc(DateTime day) => new(day.Year, day.Month, day.Day, 0, 0, 0, TimeSpan.Zero);

    private Guid? ParseLocation() => Guid.TryParse(LocationId?.Trim(), out Guid id) ? id : null;
}
