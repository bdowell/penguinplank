using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.Common;
using PenguinPlank.Application.Production;
using PenguinPlank.Domain.Markets;

namespace PenguinPlank.Application.Markets;

/// <summary>Reads Events as Application read models. No <c>IQueryable</c> or entity crosses this boundary.</summary>
public interface IEventReader
{
    /// <summary>Lists Events matching a query with a stable sort, a page of results, and a total count.</summary>
    /// <param name="query">The filter, sort and paging intent.</param>
    /// <param name="actor">The authenticated actor. Owner-only fee fields are read only for an Owner.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The page.</returns>
    Task<Page<EventView>> ListAsync(EventQuery query, ActorContext actor, CancellationToken cancellationToken);

    /// <summary>Gets one Event.</summary>
    /// <param name="eventId">The Event identifier.</param>
    /// <param name="actor">The authenticated actor. Owner-only fee fields are read only for an Owner.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The Event, or <see langword="null"/> when it does not exist.</returns>
    Task<EventView?> GetAsync(Guid eventId, ActorContext actor, CancellationToken cancellationToken);
}

/// <summary>The fields an Event list can be sorted by (requirement 6.11).</summary>
public enum EventSortField
{
    /// <summary>The event start. This is the default.</summary>
    Start,

    /// <summary>The event end.</summary>
    End,

    /// <summary>The event name.</summary>
    Name,

    /// <summary>The event status label.</summary>
    Status,
}

/// <summary>Resolves a caller's sort field name to an <see cref="EventSortField"/>.</summary>
public static class EventSorting
{
    /// <summary>The field used when the caller names none.</summary>
    public const EventSortField DefaultField = EventSortField.Start;

    /// <summary>Parses a sort field name, ignoring case and surrounding whitespace.</summary>
    /// <param name="value">The requested field name, or <see langword="null"/> or blank for the default.</param>
    /// <param name="field">The resolved field; <see cref="DefaultField"/> when the name is blank or unknown.</param>
    /// <returns><see langword="true"/> when the name is blank or names a defined field.</returns>
    public static bool TryParse(string? value, out EventSortField field)
    {
        field = DefaultField;
        if (string.IsNullOrWhiteSpace(value))
        {
            return true;
        }

        string name = value.Trim();
        if (!char.IsAsciiDigit(name[0])
            && Enum.TryParse(name, ignoreCase: true, out EventSortField parsed)
            && Enum.IsDefined(parsed))
        {
            field = parsed;
            return true;
        }

        return false;
    }
}

/// <summary>The filter, sort and paging intent for listing Events (requirement 6.11).</summary>
public sealed record EventQuery
{
    /// <summary>Only Events with this status, or <see langword="null"/> for any status.</summary>
    public EventStatus? Status { get; init; }

    /// <summary>Only Events whose start falls on a local date in this range (business timezone).</summary>
    public TargetDateRange StartDates { get; init; } = TargetDateRange.Unbounded;

    /// <summary>The field to sort by. The Event identifier always breaks ties.</summary>
    public EventSortField SortField { get; init; } = EventSorting.DefaultField;

    /// <summary>Whether to sort in descending order.</summary>
    public bool Descending { get; init; }

    /// <summary>The paging intent. Defaults to the first page at the default size.</summary>
    public PageRequest Page { get; init; } = PageRequest.Default;
}

/// <summary>An Event as read by a client. Fee fields are <see langword="null"/> unless the reader acted for an Owner.</summary>
public sealed record EventView
{
    /// <summary>The Event identifier.</summary>
    public required Guid EventId { get; init; }

    /// <summary>The event name.</summary>
    public required string Name { get; init; }

    /// <summary>The venue name.</summary>
    public string? Venue { get; init; }

    /// <summary>The venue address.</summary>
    public string? Address { get; init; }

    /// <summary>The IANA timezone the local times are expressed in.</summary>
    public required string Timezone { get; init; }

    /// <summary>The local start wall-clock time.</summary>
    public required DateTime Start { get; init; }

    /// <summary>The local end wall-clock time.</summary>
    public required DateTime End { get; init; }

    /// <summary>The local setup wall-clock time.</summary>
    public DateTime? Setup { get; init; }

    /// <summary>The local load-out wall-clock time.</summary>
    public DateTime? LoadOut { get; init; }

    /// <summary>The lifecycle status.</summary>
    public required EventStatus Status { get; init; }

    /// <summary>The vendor application status.</summary>
    public string? ApplicationStatus { get; init; }

    /// <summary>The internal notes.</summary>
    public string? Notes { get; init; }

    /// <summary>The internal-only description.</summary>
    public string? InternalDescription { get; init; }

    /// <summary>The public description.</summary>
    public string? PublicDescription { get; init; }

    /// <summary>The publication state label of the public description.</summary>
    public required string PublicationState { get; init; }

    /// <summary>The Event Location identifier, or <see langword="null"/> when the Event has none.</summary>
    public Guid? LocationId { get; init; }

    /// <summary>The Event Location code, or <see langword="null"/> when the Event has none.</summary>
    public string? LocationCode { get; init; }

    /// <summary>The application fee. Owner only.</summary>
    public decimal? ApplicationFee { get; init; }

    /// <summary>The booth fee. Owner only.</summary>
    public decimal? BoothFee { get; init; }

    /// <summary>The creation instant.</summary>
    public required DateTimeOffset CreatedAtUtc { get; init; }

    /// <summary>The quoted strong ETag of the row version.</summary>
    public required string ETagToken { get; init; }
}
