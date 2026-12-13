namespace PenguinPlank.Domain.Marketing.Publishing;

/// <summary>The outcome of the publishing gate.</summary>
/// <param name="IsAllowed">Whether publishing may proceed.</param>
/// <param name="DisabledOption">The name of the option that blocks publishing, or <see langword="null"/> when allowed.</param>
/// <param name="Message">A message for the Owner that names the option, or <see langword="null"/> when allowed.</param>
public sealed record PublishingGateDecision(bool IsAllowed, string? DisabledOption, string? Message)
{
    /// <summary>Gets the decision that allows publishing.</summary>
    public static PublishingGateDecision Allowed { get; } = new(true, null, null);

    /// <summary>Creates a denial that names the option that is off.</summary>
    /// <param name="optionName">The configuration key that must be enabled.</param>
    /// <returns>A denial carrying the option name and a message.</returns>
    public static PublishingGateDecision Denied(string optionName) =>
        new(false, optionName, $"Publishing is disabled. Set {optionName} to true to enable it.");
}
