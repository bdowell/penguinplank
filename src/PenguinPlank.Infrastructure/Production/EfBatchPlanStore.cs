using Microsoft.EntityFrameworkCore;
using PenguinPlank.Application.Abstractions.Concurrency;
using PenguinPlank.Application.Production;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Production;
using PenguinPlank.Infrastructure.Persistence;

namespace PenguinPlank.Infrastructure.Production;

/// <summary>The EF Core implementation of <see cref="IBatchPlanStore"/>; it saves under the batch's row version.</summary>
public sealed class EfBatchPlanStore : IBatchPlanStore
{
    private readonly PenguinPlankDbContext _dbContext;
    private readonly IConcurrentUpdateExecutor _concurrency;
    private readonly TimeProvider _clock;
    private readonly TimeZoneInfo _businessTimeZone;

    /// <summary>Creates the store.</summary>
    /// <param name="dbContext">The scoped context.</param>
    /// <param name="concurrency">Saves under the version the caller read.</param>
    /// <param name="clock">The clock.</param>
    /// <param name="businessTimeZone">The zone in which target dates are local calendar dates.</param>
    public EfBatchPlanStore(PenguinPlankDbContext dbContext, IConcurrentUpdateExecutor concurrency, TimeProvider clock, TimeZoneInfo businessTimeZone)
    {
        ArgumentNullException.ThrowIfNull(dbContext);
        ArgumentNullException.ThrowIfNull(concurrency);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(businessTimeZone);
        _dbContext = dbContext;
        _concurrency = concurrency;
        _clock = clock;
        _businessTimeZone = businessTimeZone;
    }

    /// <inheritdoc />
    public Task<BatchPlanFacts?> GetAsync(Guid batchId, CancellationToken cancellationToken) =>
        _dbContext.ProductionBatches
            .AsNoTracking()
            .Where(batch => batch.Id == batchId)
            .Select(batch => new BatchPlanFacts(batch.Id, batch.Status, batch.SourceOrderNumber != null))
            .SingleOrDefaultAsync(cancellationToken);

    /// <inheritdoc />
    public async Task<BatchEventFacts?> GetEventAsync(Guid eventId, CancellationToken cancellationToken) =>
        (await BatchEventFactsQuery.ReadAsync(_dbContext, [eventId], _businessTimeZone, cancellationToken).ConfigureAwait(false)).GetValueOrDefault(eventId);

    /// <inheritdoc />
    public async Task<Result> SaveAsync(Guid batchId, string eTag, Guid? eventId, DateOnly targetDate, bool targetDateFromEvent, CancellationToken cancellationToken)
    {
        if (!ETag.TryParse(eTag, out byte[] version) || version.Length != 8)
        {
            return Result.Failure(ErrorCode.StaleVersion, "Reload the batch before changing it.");
        }

        ProductionBatch? batch = await _dbContext.ProductionBatches.SingleOrDefaultAsync(item => item.Id == batchId, cancellationToken).ConfigureAwait(false);
        if (batch is null)
        {
            return Result.Failure(ErrorCode.NotFound, "The batch does not exist.");
        }

        batch.EventId = eventId;
        batch.TargetDate = LocalDateConverter.ToStoredValue(targetDate, _businessTimeZone);
        batch.TargetDateFromEvent = targetDateFromEvent;
        batch.UpdatedAtUtc = _clock.GetUtcNow();
        return await _concurrency.ExecuteAsync(batch, version, cancellationToken).ConfigureAwait(false);
    }
}
