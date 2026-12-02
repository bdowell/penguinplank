namespace PenguinPlank.Application.Dashboard;

/// <summary>
/// Builds the operational dashboard for the current instant (requirements 13.1 to 13.5, 13.11).
/// </summary>
/// <remarks>
/// The use case supplies the instant from the injected <see cref="TimeProvider"/> so overdue and proximity decisions
/// are testable. The dashboard has no Owner-only field, so it takes no actor.
/// </remarks>
public sealed class BuildDashboardUseCase
{
    private readonly IDashboardReader _reader;
    private readonly TimeProvider _timeProvider;

    /// <summary>Creates the use case with its injected boundaries.</summary>
    /// <param name="reader">Reads the dashboard data.</param>
    /// <param name="timeProvider">Supplies the current instant.</param>
    /// <exception cref="ArgumentNullException">Thrown when any dependency is <see langword="null"/>.</exception>
    public BuildDashboardUseCase(IDashboardReader reader, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(timeProvider);

        _reader = reader;
        _timeProvider = timeProvider;
    }

    /// <summary>Builds the dashboard as of the current instant.</summary>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The dashboard view.</returns>
    public Task<DashboardView> BuildAsync(CancellationToken cancellationToken) =>
        _reader.BuildAsync(_timeProvider.GetUtcNow(), cancellationToken);
}
