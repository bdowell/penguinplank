namespace PenguinPlank.Application.Dashboard;

/// <summary>Builds the Phase B dashboard on request from current data, with no background worker.</summary>
public interface IDashboardReader
{
    /// <summary>Builds the dashboard as of an instant.</summary>
    /// <param name="nowUtc">The current instant, from an injected <see cref="TimeProvider"/>.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The dashboard view.</returns>
    Task<DashboardView> BuildAsync(DateTimeOffset nowUtc, CancellationToken cancellationToken);
}
