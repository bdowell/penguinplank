using PenguinPlank.Domain.Marketing.Publishing;

namespace PenguinPlank.Application.Marketing.Publishing;

/// <summary>
/// A connection to store as the current one. It carries ciphertext produced by <see cref="ITokenVault"/>, never a
/// plaintext token.
/// </summary>
/// <param name="ConnectionId">The new connection id.</param>
/// <param name="Route">The login route.</param>
/// <param name="FacebookState">The initial Facebook state.</param>
/// <param name="InstagramState">The initial Instagram state.</param>
/// <param name="GrantedScopes">The granted permission names.</param>
/// <param name="TokenType">The token type, or <see langword="null"/>.</param>
/// <param name="IssuedAtUtc">When the token was issued.</param>
/// <param name="ExpiresAtUtc">When the token expires, or <see langword="null"/>.</param>
/// <param name="DataAccessExpiresAtUtc">When data access expires, or <see langword="null"/>.</param>
/// <param name="UserToken">The protected user token, or <see langword="null"/>.</param>
/// <param name="PageToken">The protected Page token, or <see langword="null"/>.</param>
/// <param name="TokenLastFour">The last four characters of the user token, or <see langword="null"/>.</param>
/// <param name="PageId">The Facebook Page id, or <see langword="null"/>.</param>
/// <param name="InstagramAccountId">The Instagram account id, or <see langword="null"/>.</param>
public sealed record NewMetaConnection(
    Guid ConnectionId,
    MetaRoute Route,
    ConnectionState FacebookState,
    ConnectionState InstagramState,
    IReadOnlyList<string> GrantedScopes,
    string? TokenType,
    DateTimeOffset IssuedAtUtc,
    DateTimeOffset? ExpiresAtUtc,
    DateTimeOffset? DataAccessExpiresAtUtc,
    ProtectedToken? UserToken,
    ProtectedToken? PageToken,
    string? TokenLastFour,
    string? PageId,
    string? InstagramAccountId)
{
    /// <summary>The exact length of <see cref="TokenLastFour"/> when present.</summary>
    public const int TokenLastFourLength = 4;

    /// <summary>
    /// Gets the last four characters of the user token, or <see langword="null"/>. Validated at construction so a
    /// longer slice of a token can never be stored in the clear.
    /// </summary>
    /// <exception cref="ArgumentException">The value is present and is not exactly four characters.</exception>
    public string? TokenLastFour { get; } = RequireLastFour(TokenLastFour);

    private static string? RequireLastFour(string? value) =>
        value is null || value.Length == TokenLastFourLength
            ? value
            : throw new ArgumentException("The token suffix must be exactly four characters or null.", nameof(value));
}
