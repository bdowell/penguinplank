namespace PenguinPlank.Application.Dashboard;

/// <summary>Named bounds that keep each dashboard panel small and the on-request aggregation cheap.</summary>
public static class DashboardLimits
{
    /// <summary>The most upcoming Events shown. Packing attention panels cover exactly these Events.</summary>
    public const int MaximumUpcomingEvents = 10;

    /// <summary>The most open production batches shown on the deadline panel.</summary>
    public const int MaximumProductionDeadlines = 50;

    /// <summary>The most blocked lines shown.</summary>
    public const int MaximumBlockedStages = 50;
}
