namespace PenguinPlank.Web.Operations;

/// <summary>Moves a production line to its next stage.</summary>
public interface ILineAdvanceService
{
    /// <summary>Advances a line to its next stage.</summary>
    /// <param name="request">The line, key and optional reason and note.</param>
    /// <param name="cancellationToken">A token that cancels the call.</param>
    /// <returns>The outcome, which carries the new progress or the failure category.</returns>
    Task<AdvanceOutcome> AdvanceAsync(AdvanceRequest request, CancellationToken cancellationToken);
}
