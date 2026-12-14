namespace PenguinPlank.Domain.Marketing.Publishing;

/// <summary>The result of matching remote posts to an attempt.</summary>
/// <param name="Kind">The result class.</param>
/// <param name="RemoteId">The matched post id for <see cref="ReconciliationKind.Matched"/>; otherwise <see langword="null"/>.</param>
/// <param name="Url">The matched post URL when known; otherwise <see langword="null"/>.</param>
public sealed record ReconciliationResult(ReconciliationKind Kind, string? RemoteId, string? Url)
{
    /// <summary>Gets the no-match result.</summary>
    public static ReconciliationResult NoMatch { get; } = new(ReconciliationKind.NoMatch, null, null);

    /// <summary>Gets the ambiguous result.</summary>
    public static ReconciliationResult Ambiguous { get; } = new(ReconciliationKind.Ambiguous, null, null);

    /// <summary>Creates a matched result.</summary>
    /// <param name="remoteId">The matched post id.</param>
    /// <param name="url">The matched post URL, or <see langword="null"/>.</param>
    /// <returns>The result.</returns>
    public static ReconciliationResult Matched(string remoteId, string? url) =>
        new(ReconciliationKind.Matched, remoteId, url);
}
