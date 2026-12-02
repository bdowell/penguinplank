using PenguinPlank.Domain.Common;

namespace PenguinPlank.Application.Production;

/// <summary>
/// An inclusive range of local target dates used to filter production batches (requirement 3.9). Either end may
/// be open.
/// </summary>
/// <remarks>
/// Pure and free of I/O. A target date is stored anchored at the start of its local day, so the range is turned
/// into stored bounds in the business timezone rather than compared as calendar dates in SQL.
/// </remarks>
/// <param name="From">The first local date included, or <see langword="null"/> for no lower bound.</param>
/// <param name="To">The last local date included, or <see langword="null"/> for no upper bound.</param>
public sealed record TargetDateRange(DateOnly? From, DateOnly? To)
{
    /// <summary>A range with no bounds.</summary>
    public static TargetDateRange Unbounded { get; } = new(null, null);

    /// <summary>Whether the range is empty of contradiction: the start is not after the end.</summary>
    public bool IsOrdered => From is null || To is null || From <= To;

    /// <summary>Converts the range to the stored values a query compares against.</summary>
    /// <param name="zone">The business timezone the local dates are interpreted in.</param>
    /// <returns>An inclusive lower bound and an exclusive upper bound, each <see langword="null"/> when open.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="zone"/> is <see langword="null"/>.</exception>
    public StoredDateBounds ToStoredBounds(TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(zone);

        DateTimeOffset? inclusiveStart = From is DateOnly from ? LocalDateConverter.ToStoredValue(from, zone) : null;

        // The day after the last included date starts the excluded part. The last representable date has no day
        // after it, so it leaves the upper end open.
        DateTimeOffset? exclusiveEnd = To is DateOnly to && to < DateOnly.MaxValue
            ? LocalDateConverter.ToStoredValue(to.AddDays(1), zone)
            : null;

        return new StoredDateBounds(inclusiveStart, exclusiveEnd);
    }
}

/// <summary>Stored-value bounds of a <see cref="TargetDateRange"/>.</summary>
/// <param name="InclusiveStart">Values at or after this instant match, or <see langword="null"/> when open.</param>
/// <param name="ExclusiveEnd">Values before this instant match, or <see langword="null"/> when open.</param>
public sealed record StoredDateBounds(DateTimeOffset? InclusiveStart, DateTimeOffset? ExclusiveEnd);
