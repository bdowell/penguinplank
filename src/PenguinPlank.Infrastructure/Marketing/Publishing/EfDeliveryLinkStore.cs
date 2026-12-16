using Microsoft.EntityFrameworkCore;
using PenguinPlank.Application.Marketing.Publishing;
using PenguinPlank.Domain.Common;
using PenguinPlank.Infrastructure.Persistence;

namespace PenguinPlank.Infrastructure.Marketing.Publishing;

/// <summary>
/// The SQL Server implementation of <see cref="IDeliveryLinkStore"/>. Only the SHA-256 of a token is stored. Issuing a link takes
/// <c>UPDLOCK</c> on the prepared image row first, so it serialises with a purge of that image and refuses a purged image.
/// Serving is one conditional <c>UPDATE</c> that counts only a link that is unrevoked, unexpired and whose image is not purged.
/// </summary>
public sealed class EfDeliveryLinkStore : IDeliveryLinkStore
{
    private readonly IDbContextFactory<PenguinPlankDbContext> _factory;

    /// <summary>Initializes the store.</summary>
    /// <param name="factory">Creates one context per operation.</param>
    public EfDeliveryLinkStore(IDbContextFactory<PenguinPlankDbContext> factory)
    {
        ArgumentNullException.ThrowIfNull(factory);
        _factory = factory;
    }

    /// <inheritdoc />
    public Task<Result<DeliveryLinkRecord>> CreateAsync(NewDeliveryLink link, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(link);
        return PublishingStoreSupport.RunAsync(_factory, (db, token) => CreateAsync(db, link, token), cancellationToken);
    }

    /// <inheritdoc />
    public async Task<DeliveryLinkRecord?> FindByTokenHashAsync(DeliveryTokenHash tokenHash, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(tokenHash);
        byte[] hash = tokenHash.ToBytes();
        await using PenguinPlankDbContext db = await _factory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        var row = await db.Set<StoredDeliveryLink>()
            .AsNoTracking()
            .Where(link => link.TokenHash == hash)
            .Select(link => new
            {
                Link = link,
                Purged = db.Set<StoredPreparedImage>().Any(image => image.Id == link.PreparedImageId && image.PurgedAtUtc != null),
            })
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        return row is null ? null : PublishingRowMapper.ToRecord(row.Link, row.Purged);
    }

    /// <inheritdoc />
    public async Task<bool> TryRecordServeAsync(Guid linkId, DateTimeOffset nowUtc, CancellationToken cancellationToken)
    {
        await using PenguinPlankDbContext db = await _factory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        int rows = await db.Set<StoredDeliveryLink>()
            .Where(link => link.Id == linkId
                && link.RevokedAtUtc == null
                && link.ExpiresAtUtc > nowUtc
                && !db.Set<StoredPreparedImage>().Any(image => image.Id == link.PreparedImageId && image.PurgedAtUtc != null))
            .ExecuteUpdateAsync(
                setters => setters.SetProperty(link => link.ServeCount, link => link.ServeCount + 1).SetProperty(link => link.UpdatedAtUtc, nowUtc),
                cancellationToken)
            .ConfigureAwait(false);
        return rows == 1;
    }

    /// <inheritdoc />
    public async Task<bool> RevokeAsync(Guid linkId, DateTimeOffset nowUtc, CancellationToken cancellationToken)
    {
        await using PenguinPlankDbContext db = await _factory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        int rows = await db.Set<StoredDeliveryLink>()
            .Where(link => link.Id == linkId && link.RevokedAtUtc == null)
            .ExecuteUpdateAsync(
                setters => setters.SetProperty(link => link.RevokedAtUtc, (DateTimeOffset?)nowUtc).SetProperty(link => link.UpdatedAtUtc, nowUtc),
                cancellationToken)
            .ConfigureAwait(false);
        return rows == 1 || await db.Set<StoredDeliveryLink>().AnyAsync(link => link.Id == linkId, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<int> RevokeForApprovalAsync(Guid approvalId, DateTimeOffset nowUtc, CancellationToken cancellationToken)
    {
        await using PenguinPlankDbContext db = await _factory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        return await db.Set<StoredDeliveryLink>()
            .Where(link => link.ApprovalId == approvalId && link.RevokedAtUtc == null)
            .ExecuteUpdateAsync(
                setters => setters.SetProperty(link => link.RevokedAtUtc, (DateTimeOffset?)nowUtc).SetProperty(link => link.UpdatedAtUtc, nowUtc),
                cancellationToken)
            .ConfigureAwait(false);
    }

    private static async Task<TransactionOutcome<Result<DeliveryLinkRecord>>> CreateAsync(PenguinPlankDbContext db, NewDeliveryLink link, CancellationToken cancellationToken)
    {
        if (link.ExpiresAtUtc <= link.IssuedAtUtc)
        {
            return TransactionOutcome<Result<DeliveryLinkRecord>>.RolledBack(Result.Failure<DeliveryLinkRecord>(ErrorCode.Validation, "The expiry must be after the issue time."));
        }

        // The image row lock first (UPDLOCK), so the link serialises with a purge of the same image.
        StoredPreparedImage? image = await db.Set<StoredPreparedImage>()
            .FromSql($"SELECT * FROM [PreparedImages] WITH (UPDLOCK, ROWLOCK) WHERE [Id] = {link.PreparedImageId}")
            .AsNoTracking()
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        Guid approvalId = link.ApprovalId;
        if (image is null || !await db.Set<StoredPublishApproval>().AnyAsync(approval => approval.Id == approvalId, cancellationToken).ConfigureAwait(false))
        {
            return TransactionOutcome<Result<DeliveryLinkRecord>>.RolledBack(Result.Failure<DeliveryLinkRecord>(ErrorCode.NotFound, "The image or approval does not exist."));
        }

        if (image.PurgedAtUtc.HasValue)
        {
            return TransactionOutcome<Result<DeliveryLinkRecord>>.RolledBack(Result.Failure<DeliveryLinkRecord>(ErrorCode.Validation, "The image is purged or the token hash is already in use."));
        }

        var row = new StoredDeliveryLink
        {
            Id = link.LinkId,
            CreatedAtUtc = link.IssuedAtUtc,
            UpdatedAtUtc = link.IssuedAtUtc,
            PreparedImageId = link.PreparedImageId,
            ApprovalId = link.ApprovalId,
            TokenHash = link.TokenHash.ToBytes(),
            IssuedAtUtc = link.IssuedAtUtc,
            ExpiresAtUtc = link.ExpiresAtUtc,
            ServeCount = 0,
        };
        db.Add(row);
        try
        {
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateException exception) when (PublishingStoreSupport.IsUniqueViolation(exception))
        {
            return TransactionOutcome<Result<DeliveryLinkRecord>>.RolledBack(Result.Failure<DeliveryLinkRecord>(ErrorCode.Validation, "The image is purged or the token hash is already in use."));
        }

        return TransactionOutcome<Result<DeliveryLinkRecord>>.Committed(Result.Success(PublishingRowMapper.ToRecord(row, imagePurged: false)));
    }
}
