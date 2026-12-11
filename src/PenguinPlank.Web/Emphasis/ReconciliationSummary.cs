using PenguinPlank.Contracts.Sales;
using PenguinPlank.Web.Markets;

namespace PenguinPlank.Web.Emphasis;

/// <summary>The number of reconciliation lines in each summary bucket.</summary>
/// <param name="NotCounted">Lines that still need an ending count.</param>
/// <param name="ToResolve">Lines with a non-zero variance an Owner still has to resolve.</param>
/// <param name="Resolved">Lines with a resolved non-zero variance.</param>
/// <param name="Matches">Lines whose count matches.</param>
public sealed record ReconciliationCounts(int NotCounted, int ToResolve, int Resolved, int Matches);

/// <summary>Counts reconciliation lines for the summary strip (requirement 2.4).</summary>
public static class ReconciliationSummary
{
    /// <summary>Places each line in exactly one bucket and counts the buckets.</summary>
    /// <param name="lines">The reconciliation lines.</param>
    /// <returns>The counts, which add up to the number of lines.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="lines"/> is <see langword="null"/>.</exception>
    public static ReconciliationCounts Count(IEnumerable<EventReconciliationLineResponse> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);

        int notCounted = 0;
        int toResolve = 0;
        int resolved = 0;
        int matches = 0;
        foreach (EventReconciliationLineResponse line in lines)
        {
            if (line.RequiresCount || line.Variance is null)
            {
                notCounted++;
            }
            else if (ReconciliationView.NeedsResolution(line))
            {
                toResolve++;
            }
            else if (line.IsResolved && line.Variance != 0)
            {
                resolved++;
            }
            else
            {
                matches++;
            }
        }

        return new ReconciliationCounts(notCounted, toResolve, resolved, matches);
    }
}
