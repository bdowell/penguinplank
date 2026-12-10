using Microsoft.EntityFrameworkCore;
using PenguinPlank.Domain.Production;
using PenguinPlank.Infrastructure.Persistence;

namespace PenguinPlank.Infrastructure.Production;

/// <summary>Reads the Events batches are prepared for, with each Event's start date in its own timezone.</summary>
internal static class BatchEventFactsQuery
{
    /// <summary>Reads Events by id.</summary>
    /// <param name="dbContext">The context.</param>
    /// <param name="eventIds">The Events.</param>
    /// <param name="fallbackZone">The zone used when an Event's timezone is missing or unknown.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The Events that exist, by id.</returns>
    public static async Task<Dictionary<Guid, BatchEventFacts>> ReadAsync(
        PenguinPlankDbContext dbContext,
        IReadOnlyCollection<Guid> eventIds,
        TimeZoneInfo fallbackZone,
        CancellationToken cancellationToken)
    {
        if (eventIds.Count == 0)
        {
            return [];
        }

        Guid[] ids = [.. eventIds.Distinct()];
        var rows = await dbContext.Events
            .AsNoTracking()
            .Where(item => ids.Contains(item.Id))
            .Select(item => new { item.Id, item.Name, item.StartDate, item.Timezone, item.Status })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return rows.ToDictionary(
            row => row.Id,
            row => new BatchEventFacts(row.Id, row.Name, LocalDate(row.StartDate, row.Timezone, fallbackZone), row.Status));
    }

    private static DateOnly LocalDate(DateTimeOffset start, string? timezoneId, TimeZoneInfo fallbackZone)
    {
        TimeZoneInfo zone = fallbackZone;
        if (!string.IsNullOrWhiteSpace(timezoneId))
        {
            try
            {
                zone = TimeZoneInfo.FindSystemTimeZoneById(timezoneId);
            }
            catch (TimeZoneNotFoundException)
            {
                zone = fallbackZone;
            }
            catch (InvalidTimeZoneException)
            {
                zone = fallbackZone;
            }
        }

        return DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(start, zone).DateTime);
    }
}
