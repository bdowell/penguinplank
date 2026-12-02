using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.IdentityAdministration.Authorization;
using PenguinPlank.Application.Markets;
using PenguinPlank.Application.Production;
using PenguinPlank.Contracts.Markets;
using PenguinPlank.Domain.Markets;

namespace PenguinPlank.Api.Endpoints;

/// <summary>
/// Maps Event Contracts DTOs to Application requests, and Application views to responses, through explicit field
/// allowlists. The mapper is pure and performs no I/O (coding-standards Â§1).
/// </summary>
public static class EventContractMapper
{
    /// <summary>Maps a create or edit body to the raw Event inputs.</summary>
    /// <param name="contract">The request body.</param>
    /// <returns>The draft handed to the Event policy.</returns>
    /// <exception cref="System.ArgumentNullException">Thrown when <paramref name="contract"/> is <see langword="null"/>.</exception>
    /// <exception cref="CatalogContractFormatException">Thrown when a time carries a UTC marker or an offset.</exception>
    public static EventDetailsDraft ToDraft(EventContract contract)
    {
        System.ArgumentNullException.ThrowIfNull(contract);

        return new EventDetailsDraft(
            contract.Name,
            contract.Venue,
            contract.Address,
            contract.Timezone,
            RequireLocalTime(contract.Start, "start"),
            RequireLocalTime(contract.End, "end"),
            RequireLocalTime(contract.Setup, "setup"),
            RequireLocalTime(contract.LoadOut, "loadOut"),
            contract.ApplicationStatus,
            contract.ApplicationFee,
            contract.BoothFee,
            contract.Notes,
            contract.InternalDescription,
            contract.PublicDescription);
    }

    /// <summary>Builds the Event list query from the raw query-string values (requirement 6.11).</summary>
    /// <param name="status">An optional status name filter.</param>
    /// <param name="startFrom">An optional first local start date included.</param>
    /// <param name="startTo">An optional last local start date included.</param>
    /// <param name="page">The requested one-based page number, or <see langword="null"/> for the first page.</param>
    /// <param name="pageSize">The requested page size, or <see langword="null"/> for the default.</param>
    /// <param name="sort">The optional sort field name.</param>
    /// <param name="desc">Whether to sort descending.</param>
    /// <returns>The typed query. Paging is clamped later by the reader.</returns>
    /// <exception cref="CatalogContractFormatException">
    /// Thrown when the status or sort field is not recognized or <paramref name="startFrom"/> is after <paramref name="startTo"/>.
    /// </exception>
    public static EventQuery ToQuery(
        string? status,
        System.DateOnly? startFrom,
        System.DateOnly? startTo,
        int? page,
        int? pageSize,
        string? sort,
        bool desc)
    {
        EventStatus? statusFilter = null;
        if (!string.IsNullOrWhiteSpace(status))
        {
            if (!EventStatusNames.TryParse(status, out EventStatus parsedStatus))
            {
                throw new CatalogContractFormatException(
                    $"'{status}' is not a recognized event status. Expected one of: "
                        + string.Join(", ", System.Enum.GetNames<EventStatus>()) + ".");
            }

            statusFilter = parsedStatus;
        }

        if (!EventSorting.TryParse(sort, out EventSortField sortField))
        {
            throw new CatalogContractFormatException(
                $"'{sort}' is not a recognized sort field. Expected 'start', 'end', 'name' or 'status'.");
        }

        var startDates = new TargetDateRange(startFrom, startTo);
        if (!startDates.IsOrdered)
        {
            throw new CatalogContractFormatException("'startFrom' must not be later than 'startTo'.");
        }

        return new EventQuery
        {
            Status = statusFilter,
            StartDates = startDates,
            SortField = sortField,
            Descending = desc,
            Page = CatalogQueryBinder.BuildPageRequest(page, pageSize, sort: null, desc: false),
        };
    }

    /// <summary>
    /// Maps an Event read model to its response for the actor's role. The fee fields are copied only for an Owner,
    /// so a Staff response never carries them even if the view did (requirement 6.12).
    /// </summary>
    /// <param name="view">The read model.</param>
    /// <param name="role">The role of the requesting actor.</param>
    /// <returns>The response.</returns>
    /// <exception cref="System.ArgumentNullException">Thrown when <paramref name="view"/> is <see langword="null"/>.</exception>
    public static EventResponse ToResponse(EventView view, Role role)
    {
        System.ArgumentNullException.ThrowIfNull(view);

        bool includeFees = StaffFieldExclusionPolicy.CanViewOwnerFields(role);
        return new EventResponse
        {
            EventId = view.EventId,
            Name = view.Name,
            Venue = view.Venue,
            Address = view.Address,
            Timezone = view.Timezone,
            Start = view.Start,
            End = view.End,
            Setup = view.Setup,
            LoadOut = view.LoadOut,
            Status = EventStatusNames.ToStored(view.Status),
            ApplicationStatus = view.ApplicationStatus,
            Notes = view.Notes,
            InternalDescription = view.InternalDescription,
            PublicDescription = view.PublicDescription,
            PublicationState = view.PublicationState,
            LocationId = view.LocationId,
            LocationCode = view.LocationCode,
            ApplicationFee = includeFees ? view.ApplicationFee : null,
            BoothFee = includeFees ? view.BoothFee : null,
            CreatedAtUtc = view.CreatedAtUtc,
            ETag = view.ETagToken,
        };
    }

    private static System.DateTime? RequireLocalTime(System.DateTime? value, string field)
    {
        // A time with a Z or an offset is parsed as UTC or machine-local, which would silently shift the wall
        // clock the caller meant, so it is refused.
        if (value is { Kind: not System.DateTimeKind.Unspecified })
        {
            throw new CatalogContractFormatException(
                $"'{field}' must be a local date and time without an offset or 'Z', for example 2026-05-02T09:00:00.");
        }

        return value;
    }
}
