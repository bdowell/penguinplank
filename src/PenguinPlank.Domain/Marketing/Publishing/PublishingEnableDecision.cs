namespace PenguinPlank.Domain.Marketing.Publishing;

/// <summary>The outcome of the publishing enabling gate.</summary>
/// <param name="UnmetConditions">Every condition that is not met, in a fixed order. Empty when enabling is permitted.</param>
public sealed record PublishingEnableDecision(IReadOnlyList<PublishingEnableCondition> UnmetConditions)
{
    /// <summary>Gets a value indicating whether the Owner may set publishing enabled. It never turns publishing on by itself.</summary>
    public bool CanEnable => UnmetConditions.Count == 0;
}
