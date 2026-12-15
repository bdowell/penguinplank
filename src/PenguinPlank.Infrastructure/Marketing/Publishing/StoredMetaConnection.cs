using PenguinPlank.Application.Marketing.Publishing;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Marketing.Publishing;
namespace PenguinPlank.Infrastructure.Marketing.Publishing;
/// <summary>
/// Persistence row of a Meta connection (table <c>MetaConnections</c>). The two ciphertext columns hold Data Protection
/// output only; plaintext tokens never reach this type.
/// </summary>
#pragma warning disable CA1819 // Properties should not return arrays: ciphertext and hash columns are opaque byte runs mapped to varbinary.
internal sealed class StoredMetaConnection : VersionedEntity
{
    public MetaRoute Route { get; set; }
    public bool IsCurrent { get; set; }
    public ConnectionState FacebookState { get; set; }
    public ConnectionState InstagramState { get; set; }
    public string GrantedScopes { get; set; } = string.Empty;
    public string? TokenType { get; set; }
    public DateTimeOffset IssuedAtUtc { get; set; }
    public DateTimeOffset? ExpiresAtUtc { get; set; }
    public DateTimeOffset? DataAccessExpiresAtUtc { get; set; }
    public DateTimeOffset? TokenInvalidatedAtUtc { get; set; }
    public string? TokenLastFour { get; set; }
    public byte[]? UserTokenCiphertext { get; set; }
    public byte[]? PageTokenCiphertext { get; set; }
    public string? PageId { get; set; }
    public string? InstagramAccountId { get; set; }
    public MetaInstagramAccountType InstagramAccountType { get; set; }
    public MetaVisibilityStatus VisibilityStatus { get; set; }
    public DateTimeOffset? InstagramAccountTypeConfirmedAtUtc { get; set; }
    public DateTimeOffset? PagePublishingAuthorizationConfirmedAtUtc { get; set; }
    public DateTimeOffset? PageTwoFactorConfirmedAtUtc { get; set; }
    public byte[]? ConnectStateHash { get; set; }
    public DateTimeOffset? ConnectStateExpiresAtUtc { get; set; }
}
#pragma warning restore CA1819
