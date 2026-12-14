namespace PenguinPlank.Domain.Marketing.Publishing;

/// <summary>A post read back from the platform for reconciliation.</summary>
/// <param name="RemoteId">The platform's post or media id.</param>
/// <param name="Url">The post URL, or <see langword="null"/> when the platform did not return one.</param>
/// <param name="Caption">The caption text as the platform returned it, or <see langword="null"/> when absent.</param>
/// <param name="CreatedAtUtc">When the platform created the post.</param>
public sealed record RemotePost(string RemoteId, string? Url, string? Caption, DateTimeOffset CreatedAtUtc);
