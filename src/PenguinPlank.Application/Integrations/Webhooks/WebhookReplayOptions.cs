namespace PenguinPlank.Application.Integrations.Webhooks;

/// <summary>
/// The replay window applied to signed provider callbacks (requirements 3.7, 9.2, 9.3).
/// </summary>
/// <remarks>
/// A callback carries a signed Unix-seconds timestamp. It is accepted only when the timestamp is no
/// older than <see cref="MaximumAge"/> and no further ahead of the server clock than
/// <see cref="MaximumFutureSkew"/> (clock drift allowance). Anything outside that window is
/// rejected as a possible replay. Bound from the <c>IntegrationWebhooks:Replay</c> section.
/// </remarks>
public sealed class WebhookReplayOptions
{
    /// <summary>The largest permitted <see cref="MaximumAge"/>.</summary>
    public static readonly System.TimeSpan AgeCeiling = System.TimeSpan.FromDays(1);

    /// <summary>The largest permitted <see cref="MaximumFutureSkew"/>.</summary>
    public static readonly System.TimeSpan FutureSkewCeiling = System.TimeSpan.FromHours(1);

    /// <summary>Gets how old a signed timestamp may be; positive and at most one day. Default five minutes.</summary>
    public System.TimeSpan MaximumAge { get; init; } = System.TimeSpan.FromMinutes(5);

    /// <summary>Gets how far ahead of the server clock a timestamp may be; zero to one hour. Default one minute.</summary>
    public System.TimeSpan MaximumFutureSkew { get; init; } = System.TimeSpan.FromMinutes(1);

    /// <summary>Checks that both limits are inside their permitted ranges.</summary>
    /// <returns><see langword="true"/> when the options are usable.</returns>
    public bool IsValid()
    {
        return MaximumAge > System.TimeSpan.Zero
            && MaximumAge <= AgeCeiling
            && MaximumFutureSkew >= System.TimeSpan.Zero
            && MaximumFutureSkew <= FutureSkewCeiling;
    }
}
