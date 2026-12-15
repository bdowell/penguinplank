using PenguinPlank.Domain.Common;
namespace PenguinPlank.Infrastructure.Marketing.Publishing;
/// <summary>Persistence row of a delivery link (table <c>DeliveryLinks</c>). Only the token hash is stored.</summary>
#pragma warning disable CA1819 // Properties should not return arrays: the token hash is an opaque 32-byte value mapped to binary(32).
internal sealed class StoredDeliveryLink : Entity
{
    public Guid PreparedImageId { get; set; }
    public Guid ApprovalId { get; set; }
    public byte[] TokenHash { get; set; } = [];
    public DateTimeOffset IssuedAtUtc { get; set; }
    public DateTimeOffset ExpiresAtUtc { get; set; }
    public DateTimeOffset? RevokedAtUtc { get; set; }
    public int ServeCount { get; set; }
}
#pragma warning restore CA1819
