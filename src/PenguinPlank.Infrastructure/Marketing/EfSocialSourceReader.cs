using Microsoft.EntityFrameworkCore;
using PenguinPlank.Application.Marketing;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Marketing;
using PenguinPlank.Domain.Production;
using PenguinPlank.Infrastructure.Persistence;

namespace PenguinPlank.Infrastructure.Marketing;

/// <summary>
/// Reads the public facts of an event, product, variant or workshop batch. Every query projects only the
/// allowlisted columns; no entity is loaded, so cost, fee, note, order, buyer and attachment columns never leave
/// the database.
/// </summary>
public sealed class EfSocialSourceReader : ISocialSourceReader
{
    private readonly PenguinPlankDbContext _db;

    /// <summary>Initializes the reader.</summary>
    /// <param name="db">The context.</param>
    public EfSocialSourceReader(PenguinPlankDbContext db)
    {
        ArgumentNullException.ThrowIfNull(db);
        _db = db;
    }

    /// <inheritdoc />
    public Task<Result<SocialSourceInfo>> ReadAsync(
        SocialSourceType sourceType,
        Guid sourceId,
        Guid? variantId,
        CancellationToken cancellationToken)
    {
        return sourceType switch
        {
            SocialSourceType.Event => ReadEventAsync(sourceId, cancellationToken),
            SocialSourceType.Product => ReadProductAsync(sourceId, variantId, cancellationToken),
            SocialSourceType.Variant => ReadVariantAsync(sourceId, cancellationToken),
            SocialSourceType.Batch => ReadBatchAsync(sourceId, cancellationToken),
            _ => Task.FromResult(Result.Failure<SocialSourceInfo>(ErrorCode.Validation, "The source type is not supported.")),
        };
    }

    private async Task<Result<SocialSourceInfo>> ReadEventAsync(Guid eventId, CancellationToken cancellationToken)
    {
        EventRow? row = await _db.Events
            .AsNoTracking()
            .Where(marketEvent => marketEvent.Id == eventId)
            .Select(marketEvent => new EventRow(
                marketEvent.Name,
                marketEvent.StartDate,
                marketEvent.EndDate,
                marketEvent.Timezone,
                marketEvent.Venue,
                marketEvent.Address))
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        if (row is null)
        {
            return NotFound("The event was not found.");
        }

        TimeZoneInfo zone = SocialEventZone.Resolve(row.Timezone, out string zoneId);
        DateTime startLocal = LocalDateConverter.ToLocalDateTime(row.StartDate, zone);
        DateTime endLocal = LocalDateConverter.ToLocalDateTime(row.EndDate, zone);

        var facts = new SocialPublicFacts(
            EventName: row.Name,
            EventStartLocal: startLocal,
            EventEndLocal: endLocal,
            EventTimezone: zoneId,
            EventVenue: NullIfBlank(row.Venue),
            EventAddress: NullIfBlank(row.Address));
        return Result.Success(new SocialSourceInfo(facts, row.Name, DateOnly.FromDateTime(startLocal), null));
    }

    private async Task<Result<SocialSourceInfo>> ReadProductAsync(Guid productId, Guid? variantId, CancellationToken cancellationToken)
    {
        string? name = await _db.Products
            .AsNoTracking()
            .Where(product => product.Id == productId)
            .Select(product => product.Name)
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        if (name is null)
        {
            return NotFound("The product was not found.");
        }

        if (variantId is { } chosen)
        {
            bool isActiveVariantOfProduct = await _db.ProductVariants
                .AsNoTracking()
                .AnyAsync(variant => variant.Id == chosen && variant.ProductId == productId && variant.ActiveFlag, cancellationToken)
                .ConfigureAwait(false);
            if (!isActiveVariantOfProduct)
            {
                return Result.Failure<SocialSourceInfo>(ErrorCode.Validation, "The variant is not an active variant of this product.");
            }
        }

        string? url = await ReadStorefrontUrlAsync(productId, variantId, cancellationToken).ConfigureAwait(false);
        var facts = new SocialPublicFacts(ProductName: name, StorefrontUrl: url);
        return Result.Success(new SocialSourceInfo(facts, name, null, variantId));
    }

    private async Task<Result<SocialSourceInfo>> ReadVariantAsync(Guid variantId, CancellationToken cancellationToken)
    {
        VariantRow? row = await ReadVariantRowAsync(variantId, cancellationToken).ConfigureAwait(false);
        if (row is null)
        {
            return NotFound("The variant was not found.");
        }

        string? url = await ReadStorefrontUrlAsync(row.ProductId, variantId, cancellationToken).ConfigureAwait(false);
        var facts = new SocialPublicFacts(ProductName: row.ProductName, StorefrontUrl: url);
        return Result.Success(new SocialSourceInfo(facts, row.ProductName, null, variantId));
    }

    private async Task<Result<SocialSourceInfo>> ReadBatchAsync(Guid batchId, CancellationToken cancellationToken)
    {
        BatchRow? batch = await _db.ProductionBatches
            .AsNoTracking()
            .Where(item => item.Id == batchId)
            .Select(item => new BatchRow(
                item.VariantId,
                item.ProductionWorkflowId,
                item.Status,
                item.CanceledAtUtc != null || item.Status == BatchRemovalPolicy.CanceledBatchStatus,
                item.WorkflowSnapshot))
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        if (batch is null || batch.IsCanceled)
        {
            return NotFound("The workshop batch was not found.");
        }

        VariantRow? variant = await ReadVariantRowAsync(batch.VariantId, cancellationToken).ConfigureAwait(false);
        if (variant is null)
        {
            return NotFound("The workshop batch was not found.");
        }

        string? stageLabel = await ReadStageLabelAsync(batchId, batch, cancellationToken).ConfigureAwait(false);
        string? url = await ReadStorefrontUrlAsync(variant.ProductId, batch.VariantId, cancellationToken).ConfigureAwait(false);
        var facts = new SocialPublicFacts(ProductName: variant.ProductName, StorefrontUrl: url, StageLabel: stageLabel);
        return Result.Success(new SocialSourceInfo(facts, variant.ProductName, null, batch.VariantId));
    }

    private async Task<string?> ReadStageLabelAsync(Guid batchId, BatchRow batch, CancellationToken cancellationToken)
    {
        if (string.Equals(batch.Status, BatchCompletionPolicy.CompletedBatchStatus, StringComparison.Ordinal))
        {
            return null;
        }

        List<StageLine> lines = await _db.ProductionBatchLines
            .AsNoTracking()
            .Where(line => line.ProductionBatchId == batchId)
            .Select(line => new StageLine(line.PlannedQuantity, line.CurrentStageId, line.Disposition))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        if (lines.Count == 0)
        {
            return null;
        }

        List<StageEntry> stages = ReadSnapshotStages(batch.WorkflowSnapshot);
        if (stages.Count == 0)
        {
            // A batch without a readable copy follows the workflow's current stages (retired stages are not shown).
            stages = await _db.WorkflowStages
                .AsNoTracking()
                .Where(stage => stage.ProductionWorkflowId == batch.ProductionWorkflowId
                    && stage.SequenceOrder != WorkflowStage.RetiredSequenceOrder)
                .Select(stage => new StageEntry(stage.Id, stage.Name, stage.SequenceOrder))
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
        }

        return SocialBatchStageSelector.Select(lines, stages);
    }

    private static List<StageEntry> ReadSnapshotStages(string? snapshotJson)
    {
        if (string.IsNullOrWhiteSpace(snapshotJson))
        {
            return [];
        }

        try
        {
            WorkflowSnapshot snapshot = WorkflowSnapshotJson.Deserialize(snapshotJson);
            return [.. snapshot.Stages.Select(stage => new StageEntry(stage.StageId, stage.Name, stage.SequenceOrder))];
        }
        catch (ArgumentException)
        {
            // An unreadable copy is treated as missing; the workflow's current stages are used instead.
            return [];
        }
    }

    private Task<VariantRow?> ReadVariantRowAsync(Guid variantId, CancellationToken cancellationToken)
    {
        return (
            from variant in _db.ProductVariants.AsNoTracking()
            join product in _db.Products.AsNoTracking() on variant.ProductId equals product.Id
            where variant.Id == variantId
            select new VariantRow(variant.ProductId, product.Name))
            .SingleOrDefaultAsync(cancellationToken);
    }

    private async Task<string?> ReadStorefrontUrlAsync(Guid productId, Guid? preferredVariantId, CancellationToken cancellationToken)
    {
        List<StorefrontListing> listings = await (
            from listing in _db.ChannelListings.AsNoTracking()
            join variant in _db.ProductVariants.AsNoTracking() on listing.VariantId equals variant.Id
            where variant.ProductId == productId && listing.Url != null
            select new StorefrontListing(listing.VariantId, variant.Sku, listing.Channel, listing.Url))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return SocialStorefrontUrlSelector.Select(listings, preferredVariantId);
    }

    private static Result<SocialSourceInfo> NotFound(string message) =>
        Result.Failure<SocialSourceInfo>(ErrorCode.NotFound, message);

    private static string? NullIfBlank(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private sealed record EventRow(
        string Name,
        DateTimeOffset StartDate,
        DateTimeOffset EndDate,
        string? Timezone,
        string? Venue,
        string? Address);

    private sealed record VariantRow(Guid ProductId, string ProductName);

    private sealed record BatchRow(
        Guid VariantId,
        Guid ProductionWorkflowId,
        string? Status,
        bool IsCanceled,
        string? WorkflowSnapshot);
}
