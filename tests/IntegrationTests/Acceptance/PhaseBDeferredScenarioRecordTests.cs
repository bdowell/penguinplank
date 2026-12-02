namespace IntegrationTests.Acceptance;

/// <summary>One master acceptance scenario that Phase B does not verify, and where it is verified instead.</summary>
/// <param name="Scenario">The master scenario number.</param>
/// <param name="VerifiedIn">The phase or task that verifies it.</param>
/// <param name="Note">Why Phase B excludes it.</param>
public sealed record DeferredScenario(int Scenario, string VerifiedIn, string Note);

/// <summary>
/// The record of master scenarios outside Phase B (task 17.4; requirement 18.12). Phase B covers master
/// scenarios 1 to 7, 10, 11, 13 and 15. The scenarios below are deferred; the test keeps the record complete,
/// unambiguous and disjoint from the covered set, so a change to the scope must change this note too.
/// </summary>
public static class PhaseBDeferredScenarios
{
    /// <summary>The master scenarios Phase B verifies.</summary>
    public static IReadOnlyList<int> Covered { get; } = [1, 2, 3, 4, 5, 6, 7, 10, 11, 13, 15];

    /// <summary>The master scenarios Phase B does not verify.</summary>
    public static IReadOnlyList<DeferredScenario> Deferred { get; } =
    [
        new(8, "Phase C", "Costing and cost assignment are not calculated in Phase B."),
        new(9, "Phase C", "Event contribution and profitability reports are not built in Phase B."),
        new(12, "Phase A", "Already verified in Phase A."),
        new(14, "Phase A baseline", "Re-run for the Phase B schema by RestoreToFreshEnvironmentAcceptanceTests (task 17.3)."),
        new(16, "Phases E to G", "Outside the Phase B scope."),
        new(17, "Phases E to G", "Outside the Phase B scope."),
        new(18, "Phases E to G", "Outside the Phase B scope."),
        new(19, "Phases E to G", "Outside the Phase B scope."),
        new(20, "Phases E to G", "Outside the Phase B scope."),
        new(21, "Phases E to G", "Outside the Phase B scope."),
    ];
}

public sealed class PhaseBDeferredScenarioRecordTests
{
    private const int FirstScenario = 1;
    private const int LastScenario = 21;

    [Fact]
    public void DeferredScenarios_TogetherWithCovered_AccountForEveryMasterScenarioOnceAsync()
    {
        int[] deferred = [.. PhaseBDeferredScenarios.Deferred.Select(scenario => scenario.Scenario)];

        int[] all = [.. PhaseBDeferredScenarios.Covered.Concat(deferred).Order()];

        Assert.Equal(Enumerable.Range(FirstScenario, LastScenario - FirstScenario + 1), all);
    }

    [Fact]
    public void DeferredScenarios_NamePhaseCScenariosEightAndNine()
    {
        string[] phaseC = [.. PhaseBDeferredScenarios.Deferred
            .Where(scenario => scenario.VerifiedIn == "Phase C")
            .Select(scenario => scenario.Scenario.ToString(System.Globalization.CultureInfo.InvariantCulture))];

        Assert.Equal(["8", "9"], phaseC);
    }
}
