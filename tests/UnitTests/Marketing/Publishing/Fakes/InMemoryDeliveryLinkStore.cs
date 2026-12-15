using PenguinPlank.Application.Marketing.Publishing;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Marketing.Publishing;

namespace UnitTests.Marketing.Publishing.Fakes;

/// <summary>An in-memory <see cref="IDeliveryLinkStore"/> that keeps only token hashes.</summary>
internal sealed class InMemoryDeliveryLinkStore : IDeliveryLinkStore
{
    private readonly InMemoryPublishingDatabase _database;

    public InMemoryDeliveryLinkStore(InMemoryPublishingDatabase database)
    {
        _database = database;
    }

    /// <inheritdoc />
    public Task<Result<DeliveryLinkRecord>> CreateAsync(NewDeliveryLink link, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(link);
        return _database.TransactAsync(
            () =>
            {
                if (link.ExpiresAtUtc <= link.IssuedAtUtc)
                {
                    return Result.Failure<DeliveryLinkRecord>(ErrorCode.Validation, "The expiry must be after the issue time.");
                }

                if (!_database.Images.TryGetValue(link.PreparedImageId, out PreparedImageRecord? image)
                    || !_database.Approvals.ContainsKey(link.ApprovalId))
                {
                    return Result.Failure<DeliveryLinkRecord>(ErrorCode.NotFound, "The image or approval does not exist.");
                }

                if (image.IsPurged || _database.Links.Values.Any(existing => existing.TokenHash == link.TokenHash || existing.LinkId == link.LinkId))
                {
                    return Result.Failure<DeliveryLinkRecord>(ErrorCode.Validation, "The image is purged or the token hash is already in use.");
                }

                var stored = new StoredDeliveryLink(link.LinkId, link.PreparedImageId, link.ApprovalId, link.TokenHash, link.IssuedAtUtc, link.ExpiresAtUtc, null, 0);
                _database.Faults.Step("link.insert");
                _database.Links[stored.LinkId] = stored;
                return Result.Success(ToRecord(stored));
            },
            result => result.IsSuccess,
            cancellationToken);
    }

    /// <inheritdoc />
    public Task<DeliveryLinkRecord?> FindByTokenHashAsync(DeliveryTokenHash tokenHash, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(tokenHash);
        return _database.ReadAsync(
            () => _database.Links.Values.FirstOrDefault(link => link.TokenHash == tokenHash) is { } stored ? ToRecord(stored) : null,
            cancellationToken);
    }

    /// <inheritdoc />
    public Task<bool> TryRecordServeAsync(Guid linkId, DateTimeOffset nowUtc, CancellationToken cancellationToken) =>
        _database.TransactAsync(
            () =>
            {
                if (!_database.Links.TryGetValue(linkId, out StoredDeliveryLink? stored) || !DeliveryUrlPolicy.IsServable(ToRecord(stored).State, nowUtc))
                {
                    return false;
                }

                _database.Faults.Step("link.serve");
                _database.Links[linkId] = stored with { ServeCount = stored.ServeCount + 1 };
                return true;
            },
            served => served,
            cancellationToken);

    /// <inheritdoc />
    public Task<bool> RevokeAsync(Guid linkId, DateTimeOffset nowUtc, CancellationToken cancellationToken) =>
        _database.TransactAsync(
            () =>
            {
                if (!_database.Links.TryGetValue(linkId, out StoredDeliveryLink? stored))
                {
                    return false;
                }

                if (stored.RevokedAtUtc is null)
                {
                    _database.Faults.Step("link.revoke");
                    _database.Links[linkId] = stored with { RevokedAtUtc = nowUtc };
                }

                return true;
            },
            exists => exists,
            cancellationToken);

    /// <inheritdoc />
    public Task<int> RevokeForApprovalAsync(Guid approvalId, DateTimeOffset nowUtc, CancellationToken cancellationToken) =>
        _database.TransactAsync(
            () =>
            {
                int revoked = 0;
                foreach (StoredDeliveryLink stored in _database.Links.Values.Where(link => link.ApprovalId == approvalId && link.RevokedAtUtc is null).ToList())
                {
                    _database.Faults.Step("link.revoke");
                    _database.Links[stored.LinkId] = stored with { RevokedAtUtc = nowUtc };
                    revoked++;
                }

                return revoked;
            },
            _ => true,
            cancellationToken);

    private DeliveryLinkRecord ToRecord(StoredDeliveryLink stored)
    {
        bool purged = _database.Images.TryGetValue(stored.PreparedImageId, out PreparedImageRecord? image) && image.IsPurged;
        return new DeliveryLinkRecord(
            stored.LinkId,
            stored.PreparedImageId,
            stored.ApprovalId,
            stored.IssuedAtUtc,
            stored.RevokedAtUtc,
            stored.ServeCount,
            new DeliveryLink(stored.ExpiresAtUtc, stored.RevokedAtUtc.HasValue, purged));
    }
}
