using Microsoft.EntityFrameworkCore;
using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.Common;
using PenguinPlank.Application.IdentityAdministration.Authorization;
using PenguinPlank.Application.Markets;
using PenguinPlank.Application.Production;
using PenguinPlank.Domain.Catalog;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Inventory;
using PenguinPlank.Domain.Markets;
using PenguinPlank.Infrastructure.Persistence;

namespace PenguinPlank.Infrastructure.Markets;

/// <summary>
/// The EF Core implementation of <see cref="IEventReader"/>: parameterized, no-tracking queries that materialize
/// into Application read models, so no <c>IQueryable</c> or EF entity leaves the boundary.
/// </summary>
/// <remarks>
/// <para>
/// Lists filter by status and by the local start date in the business timezone, sort by the requested field and
/// always end with the Event identifier, so pages never overlap. Each Event's stored instants are shown as local
/// wall-clock times in the Event's own timezone.
/// </para>
/// <para>
/// The fee columns are projected only for an Owner. For Staff the query yields <see langword="null"/> in their place,
/// so the stored fees never reach a projection (requirement 6.12). It captures the scoped context, so it is registered scoped.
/// </para>
/// </remarks>
public sealed class EfEventReader : IEventReader
{
    private readonly PenguinPlankDbContext _dbContext;
    private readonly TimeZoneInfo _businessTimeZone;

    /// <summary>Creates the reader.</summary>
    /// <param name="dbContext">The scoped EF Core context.</param>
    /// <param name="businessTimeZone">The zone in which list date filters are local calendar dates.</param>
    /// <exception cref="ArgumentNullException">Thrown when a dependency is <see langword="null"/>.</exception>
    public EfEventReader(PenguinPlankDbContext dbContext, TimeZoneInfo businessTimeZone)
    {
        ArgumentNullException.ThrowIfNull(dbContext);
        ArgumentNullException.ThrowIfNull(businessTimeZone);

        _dbContext = dbContext;
        _businessTimeZone = businessTimeZone;
    }

    /// <inheritdoc />
    public async Task<Page<EventView>> ListAsync(EventQuery query, ActorContext actor, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        ArgumentNullException.ThrowIfNull(actor);

        PageRequest page = query.Page.Normalize();
        IQueryable<Event> filtered = ApplyFilters(_dbContext.Events.AsNoTracking(), query);

        long totalCount = await filtered.LongCountAsync(cancellationToken).ConfigureAwait(false);

        List<EventRow> rows = await Project(ApplySort(filtered, query).Skip(page.Skip).Take(page.Take), actor)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return Page.Create(ToViews(rows), totalCount, page);
    }

    /// <inheritdoc />
    public async Task<EventView?> GetAsync(Guid eventId, ActorContext actor, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);

        EventRow? row = await Project(_dbContext.Events.AsNoTracking().Where(candidate => candidate.Id == eventId), actor)
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

        return row is null ? null : ToViews([row])[0];
    }

    private IQueryable<Event> ApplyFilters(IQueryable<Event> events, EventQuery query)
    {
        StoredDateBounds bounds = query.StartDates.ToStoredBounds(_businessTimeZone);
        if (query.Status is EventStatus status)
        {
            string label = EventStatusNames.ToStored(status);
            events = events.Where(marketEvent => marketEvent.Status == label);
        }

        DateTimeOffset? start = bounds.InclusiveStart;
        DateTimeOffset? end = bounds.ExclusiveEnd;
        if (start is not null)
        {
            events = events.Where(marketEvent => marketEvent.StartDate >= start);
        }

        if (end is not null)
        {
            events = events.Where(marketEvent => marketEvent.StartDate < end);
        }

        return events;
    }

    private static IOrderedQueryable<Event> ApplySort(IQueryable<Event> events, EventQuery query)
    {
        bool descending = query.Descending;
        IOrderedQueryable<Event> ordered = query.SortField switch
        {
            EventSortField.End => descending
                ? events.OrderByDescending(marketEvent => marketEvent.EndDate)
                : events.OrderBy(marketEvent => marketEvent.EndDate),
            EventSortField.Name => descending
                ? events.OrderByDescending(marketEvent => marketEvent.Name)
                : events.OrderBy(marketEvent => marketEvent.Name),
            EventSortField.Status => descending
                ? events.OrderByDescending(marketEvent => marketEvent.Status)
                : events.OrderBy(marketEvent => marketEvent.Status),
            _ => descending
                ? events.OrderByDescending(marketEvent => marketEvent.StartDate)
                : events.OrderBy(marketEvent => marketEvent.StartDate),
        };

        return ordered.ThenBy(marketEvent => marketEvent.Id);
    }

    private IQueryable<EventRow> Project(IQueryable<Event> events, ActorContext actor)
    {
        bool includeFees = StaffFieldExclusionPolicy.CanViewOwnerFields(actor.Role);
        IQueryable<Location> locations = _dbContext.Locations.AsNoTracking().Where(location => location.Type == LocationType.Event);

        return events.Select(marketEvent => new EventRow
        {
            Id = marketEvent.Id,
            Name = marketEvent.Name,
            Venue = marketEvent.Venue,
            Address = marketEvent.Address,
            Timezone = marketEvent.Timezone,
            StartDate = marketEvent.StartDate,
            EndDate = marketEvent.EndDate,
            SetupTime = marketEvent.SetupTime,
            LoadOutTime = marketEvent.LoadOutTime,
            Status = marketEvent.Status,
            ApplicationStatus = marketEvent.ApplicationStatus,
            Notes = marketEvent.Notes,
            InternalDescription = marketEvent.InternalDescription,
            PublicDescription = marketEvent.PublicDescription,
            PublicationState = marketEvent.PublicationState,
            LocationId = locations
                .Where(location => location.EventId == marketEvent.Id)
                .Select(location => (Guid?)location.Id)
                .FirstOrDefault(),
            LocationCode = locations
                .Where(location => location.EventId == marketEvent.Id)
                .Select(location => location.LocationCode)
                .FirstOrDefault(),
            ApplicationFee = includeFees ? marketEvent.ApplicationFee : null,
            BoothFee = includeFees ? marketEvent.BoothFee : null,
            CreatedAtUtc = marketEvent.CreatedAtUtc,
            RowVersion = marketEvent.RowVersion,
        });
    }

    private static List<EventView> ToViews(IReadOnlyList<EventRow> rows)
    {
        var zones = new Dictionary<string, TimeZoneInfo>(StringComparer.Ordinal);
        var views = new List<EventView>(rows.Count);
        foreach (EventRow row in rows)
        {
            string timezoneId = row.Timezone ?? string.Empty;
            if (!zones.TryGetValue(timezoneId, out TimeZoneInfo? zone))
            {
                // An Event stored without a known zone is shown in UTC rather than failing the whole read.
                _ = EventDetailsPolicy.TryFindTimeZone(timezoneId, out zone);
                zones[timezoneId] = zone;
            }

            views.Add(new EventView
            {
                EventId = row.Id,
                Name = row.Name,
                Venue = row.Venue,
                Address = row.Address,
                Timezone = timezoneId,
                Start = LocalDateConverter.ToLocalDateTime(row.StartDate, zone),
                End = LocalDateConverter.ToLocalDateTime(row.EndDate, zone),
                Setup = row.SetupTime is { } setup ? LocalDateConverter.ToLocalDateTime(setup, zone) : null,
                LoadOut = row.LoadOutTime is { } loadOut ? LocalDateConverter.ToLocalDateTime(loadOut, zone) : null,
                Status = EventStatusNames.FromStored(row.Status),
                ApplicationStatus = row.ApplicationStatus,
                Notes = row.Notes,
                InternalDescription = row.InternalDescription,
                PublicDescription = row.PublicDescription,
                PublicationState = row.PublicationState.ToString(),
                LocationId = row.LocationId,
                LocationCode = row.LocationCode,
                ApplicationFee = row.ApplicationFee,
                BoothFee = row.BoothFee,
                CreatedAtUtc = row.CreatedAtUtc,
                ETagToken = ETag.Encode(row.RowVersion),
            });
        }

        return views;
    }

    private sealed class EventRow
    {
        public Guid Id { get; init; }

        public string Name { get; init; } = string.Empty;

        public string? Venue { get; init; }

        public string? Address { get; init; }

        public string? Timezone { get; init; }

        public DateTimeOffset StartDate { get; init; }

        public DateTimeOffset EndDate { get; init; }

        public DateTimeOffset? SetupTime { get; init; }

        public DateTimeOffset? LoadOutTime { get; init; }

        public string? Status { get; init; }

        public string? ApplicationStatus { get; init; }

        public string? Notes { get; init; }

        public string? InternalDescription { get; init; }

        public string? PublicDescription { get; init; }

        public PublicationState PublicationState { get; init; }

        public Guid? LocationId { get; init; }

        public string? LocationCode { get; init; }

        public decimal? ApplicationFee { get; init; }

        public decimal? BoothFee { get; init; }

        public DateTimeOffset CreatedAtUtc { get; init; }

        public byte[] RowVersion { get; init; } = [];
    }
}
