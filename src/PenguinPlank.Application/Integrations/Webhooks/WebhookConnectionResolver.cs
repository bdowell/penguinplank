namespace PenguinPlank.Application.Integrations.Webhooks;

/// <summary>Pure selection of the connection a provider callback belongs to.</summary>
public static class WebhookConnectionResolver
{
    /// <summary>
    /// Selects the connection for a callback by platform and, when the verifier authenticated one,
    /// account. Without an account the match is accepted only when exactly one connection exists
    /// for the platform, so an ambiguous callback is never attributed to an arbitrary account.
    /// </summary>
    /// <param name="connections">All recorded connections.</param>
    /// <param name="provider">The provider route segment, matched to the platform case-insensitively.</param>
    /// <param name="account">The authenticated account, or null.</param>
    /// <returns>The connection, or <see langword="null"/> when none or several match.</returns>
    public static IntegrationConnectionSummary? Resolve(
        IEnumerable<IntegrationConnectionSummary> connections,
        string provider,
        string? account)
    {
        System.ArgumentNullException.ThrowIfNull(connections);
        System.ArgumentNullException.ThrowIfNull(provider);

        IntegrationConnectionSummary[] candidates = connections
            .Where(item => string.Equals(item.Platform, provider, System.StringComparison.OrdinalIgnoreCase))
            .ToArray();

        if (!string.IsNullOrWhiteSpace(account))
        {
            candidates = candidates
                .Where(item => string.Equals(item.Account, account, System.StringComparison.OrdinalIgnoreCase))
                .ToArray();
        }

        return candidates.Length == 1 ? candidates[0] : null;
    }
}
