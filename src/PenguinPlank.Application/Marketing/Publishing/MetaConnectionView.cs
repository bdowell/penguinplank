using PenguinPlank.Domain.Marketing.Publishing;

namespace PenguinPlank.Application.Marketing.Publishing;

/// <summary>
/// A ciphertext-free view of the current Meta connection. It carries states, scopes, expiry facts and identifiers
/// only. Whether a token is stored is a flag; no token, ciphertext or last-four value beyond
/// <paramref name="TokenLastFour"/> is exposed.
/// </summary>
/// <param name="ConnectionId">The connection id.</param>
/// <param name="Route">The login route.</param>
/// <param name="FacebookState">The Facebook connection state.</param>
/// <param name="InstagramState">The Instagram connection state.</param>
/// <param name="GrantedScopes">The granted permission names. Names only.</param>
/// <param name="TokenType">The token type Meta reported, or <see langword="null"/>.</param>
/// <param name="IssuedAtUtc">When the token was issued.</param>
/// <param name="ExpiresAtUtc">When the token expires, or <see langword="null"/> when Meta reported no expiry.</param>
/// <param name="DataAccessExpiresAtUtc">When data access expires, or <see langword="null"/>.</param>
/// <param name="TokenInvalidatedAtUtc">When Meta reported the token invalid, or <see langword="null"/>.</param>
/// <param name="TokenLastFour">The last four characters of the user token, or <see langword="null"/>.</param>
/// <param name="HasUserToken">Whether a user token ciphertext is stored.</param>
/// <param name="HasPageToken">Whether a Page token ciphertext is stored.</param>
/// <param name="PageId">The Facebook Page id, or <see langword="null"/>.</param>
/// <param name="InstagramAccountId">The Instagram account id, or <see langword="null"/>.</param>
/// <param name="InstagramAccountType">The confirmed Instagram account type.</param>
/// <param name="VisibilityStatus">The visibility status.</param>
/// <param name="Confirmations">The Owner confirmations.</param>
/// <param name="Version">The optimistic-concurrency version.</param>
public sealed record MetaConnectionView(
    Guid ConnectionId,
    MetaRoute Route,
    ConnectionState FacebookState,
    ConnectionState InstagramState,
    IReadOnlyList<string> GrantedScopes,
    string? TokenType,
    DateTimeOffset IssuedAtUtc,
    DateTimeOffset? ExpiresAtUtc,
    DateTimeOffset? DataAccessExpiresAtUtc,
    DateTimeOffset? TokenInvalidatedAtUtc,
    string? TokenLastFour,
    bool HasUserToken,
    bool HasPageToken,
    string? PageId,
    string? InstagramAccountId,
    MetaInstagramAccountType InstagramAccountType,
    MetaVisibilityStatus VisibilityStatus,
    OwnerConfirmations Confirmations,
    StoreVersion Version);
