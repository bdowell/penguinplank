using PenguinPlank.Contracts.Markets;
using PenguinPlank.Web.Api;

namespace PenguinPlank.Web.Operations;

/// <summary>An Event a stock batch can be prepared for.</summary>
/// <param name="EventId">The Event.</param>
/// <param name="Name">The Event name.</param>
/// <param name="Date">The Event's start date in its own timezone.</param>
/// <param name="Status">The Event status.</param>
public sealed record EventChoice(Guid EventId, string Name, DateOnly Date, string Status)
{
    /// <summary>Gets the text shown in a picker, for example "Spring Market · Sat 14 Mar 2026".</summary>
    public string Label => $"{Name} · {Date.ToString("ddd d MMM yyyy", System.Globalization.CultureInfo.CurrentCulture)}";
}

/// <summary>Lists the Events a stock batch can be linked to.</summary>
public interface IEventChoicesSource
{
    /// <summary>Lists Events that have not ended long ago and are not closed or canceled, soonest first.</summary>
    /// <param name="today">Today's date.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The choices, or the failure.</returns>
    Task<ApiResult<IReadOnlyList<EventChoice>>> ListAsync(DateOnly today, CancellationToken cancellationToken = default);
}

/// <summary>Reads the Event choices from the markets API, every page.</summary>
public sealed class MarketsEventChoicesSource : IEventChoicesSource
{
    // Events that started in the last week may still be running, so they stay selectable.
    private const int RecentDays = 7;
    private static readonly string[] s_closedStatuses = ["Closed", "Canceled"];
    private readonly IMarketsApiClient _markets;

    /// <summary>Creates the source.</summary>
    /// <param name="markets">The markets client.</param>
    public MarketsEventChoicesSource(IMarketsApiClient markets)
    {
        ArgumentNullException.ThrowIfNull(markets);
        _markets = markets;
    }

    /// <inheritdoc />
    public async Task<ApiResult<IReadOnlyList<EventChoice>>> ListAsync(DateOnly today, CancellationToken cancellationToken = default)
    {
        ApiResult<IReadOnlyList<EventResponse>> events = await PageCollector
            .CollectAsync(paging => _markets.ListEventsAsync(new EventListQuery { StartFrom = today.AddDays(-RecentDays), Paging = paging }, cancellationToken))
            .ConfigureAwait(false);
        if (!events.IsSuccess || events.Value is null)
        {
            // PageCollector never returns a success without a value, so this branch is a failure with an error.
            return ApiResult.Failure<IReadOnlyList<EventChoice>>(events.Error!);
        }

        return ApiResult.Success<IReadOnlyList<EventChoice>>(
        [
            .. events.Value
                .Where(item => !s_closedStatuses.Contains(item.Status, StringComparer.OrdinalIgnoreCase))
                .OrderBy(item => item.Start)
                .Select(item => new EventChoice(item.EventId, item.Name, DateOnly.FromDateTime(item.Start), item.Status)),
        ]);
    }
}
