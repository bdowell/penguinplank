using PenguinPlank.Application.Abstractions;
using PenguinPlank.Domain.Common;

namespace PenguinPlank.Application.Fulfillment;

/// <summary>An active location available for fulfillment and its concurrency token.</summary>
public sealed record FulfillmentLocationSetting(Guid Id, string Name, string Code, string Type, bool Enabled, string ETag);

public interface IFulfillmentLocationSettings
{
    Task<IReadOnlyList<FulfillmentLocationSetting>> ListAsync(CancellationToken cancellationToken);
    Task<Result> SetAsync(Guid id, bool enabled, byte[] version, CancellationToken cancellationToken);
}

/// <summary>Owner-managed fulfillment location selections.</summary>
public sealed class FulfillmentLocationSettingsService(IFulfillmentLocationSettings store)
{
    public async Task<Result<IReadOnlyList<FulfillmentLocationSetting>>> ListAsync(ActorContext actor, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        if (actor.Role != Role.Owner)
        {
            return Result.Failure<IReadOnlyList<FulfillmentLocationSetting>>(ErrorCode.Forbidden, "Only the owner can manage fulfillment locations.");
        }

        return Result.Success(await store.ListAsync(cancellationToken).ConfigureAwait(false));
    }

    public Task<Result> SetAsync(Guid id, bool enabled, string? eTag, ActorContext actor, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        if (actor.Role != Role.Owner)
        {
            return Task.FromResult(Result.Failure(ErrorCode.Forbidden, "Only the owner can manage fulfillment locations."));
        }

        if (id == Guid.Empty)
        {
            return Task.FromResult(Result.Failure(ErrorCode.Validation, "A location is required."));
        }

        if (!ETag.TryParse(eTag, out byte[] version) || version.Length != 8)
        {
            return Task.FromResult(Result.Failure(ErrorCode.StaleVersion, "Reload locations before saving."));
        }

        return store.SetAsync(id, enabled, version, cancellationToken);
    }
}
