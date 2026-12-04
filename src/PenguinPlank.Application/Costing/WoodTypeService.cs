using System.Text.Json;
using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.Idempotency;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Costing;

namespace PenguinPlank.Application.Costing;

/// <summary>The editable values of a wood type.</summary>
/// <param name="Name">The wood type name.</param>
/// <param name="PricePerBoardFoot">The price in USD per board foot.</param>
/// <param name="IsActive">Whether the wood type is offered for new recipes.</param>
public sealed record WoodTypeDraft(string Name, decimal? PricePerBoardFoot, bool IsActive);

/// <summary>A saved wood type, including its concurrency token.</summary>
/// <param name="Id">The wood type identifier.</param>
/// <param name="Name">The wood type name.</param>
/// <param name="PricePerBoardFoot">The price in USD per board foot; null when the wood has not been priced.</param>
/// <param name="IsActive">Whether the wood type is offered for new recipes.</param>
/// <param name="ETag">The opaque concurrency token.</param>
public sealed record WoodTypeRecord(Guid Id, string Name, decimal? PricePerBoardFoot, bool IsActive, string ETag);

/// <summary>Persistence boundary for the wood type list.</summary>
public interface IWoodTypeStore
{
    /// <summary>Lists wood types ordered by name.</summary>
    /// <param name="includeArchived">Whether archived wood types are included.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    Task<IReadOnlyList<WoodTypeRecord>> ListAsync(bool includeArchived, CancellationToken cancellationToken);

    /// <summary>Creates an active wood type; fails when the name is already used.</summary>
    /// <param name="draft">The validated values.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    Task<Result> CreateAsync(WoodTypeDraft draft, CancellationToken cancellationToken);

    /// <summary>Replaces a wood type's values under the supplied row version.</summary>
    /// <param name="id">The wood type identifier.</param>
    /// <param name="draft">The validated values.</param>
    /// <param name="expectedVersion">The row version the caller last read.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    Task<Result> UpdateAsync(Guid id, WoodTypeDraft draft, byte[] expectedVersion, CancellationToken cancellationToken);
}

/// <summary>Validates and saves the Owner's list of wood types and their prices.</summary>
public sealed class WoodTypeService
{
    private const string RejectedPrefix = "rejected:";

    private readonly IWoodTypeStore _store;
    private readonly IdempotencyPipeline _idempotency;

    /// <summary>Initializes the service.</summary>
    public WoodTypeService(IWoodTypeStore store, IdempotencyPipeline idempotency)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(idempotency);
        _store = store;
        _idempotency = idempotency;
    }

    /// <summary>Lists wood types for the Owner.</summary>
    /// <param name="includeArchived">Whether archived wood types are included.</param>
    /// <param name="actor">The authenticated actor.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    public async Task<Result<IReadOnlyList<WoodTypeRecord>>> ListAsync(
        bool includeArchived, ActorContext actor, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        if (actor.Role != Role.Owner)
        {
            return Result.Failure<IReadOnlyList<WoodTypeRecord>>(ErrorCode.Forbidden, "Only the owner can view wood types and prices.");
        }

        return Result.Success(await _store.ListAsync(includeArchived, cancellationToken).ConfigureAwait(false));
    }

    /// <summary>Creates a wood type idempotently.</summary>
    /// <param name="draft">The values to save; the new wood type is always active.</param>
    /// <param name="key">The caller's idempotency key.</param>
    /// <param name="actor">The authenticated actor.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    public async Task<Result> CreateAsync(WoodTypeDraft draft, string? key, ActorContext actor, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(draft);
        ArgumentNullException.ThrowIfNull(actor);
        if (actor.Role != Role.Owner)
        {
            return Result.Failure(ErrorCode.Forbidden, "Only the owner can add a wood type.");
        }

        Result validation = WoodTypePolicy.Validate(draft.Name, draft.PricePerBoardFoot);
        if (validation.IsFailure)
        {
            return validation;
        }

        if (string.IsNullOrWhiteSpace(key) || key.Length > IdempotencyKey.MaxLength)
        {
            return Result.Failure(ErrorCode.Validation, "A valid idempotency key is required.");
        }

        WoodTypeDraft normalized = draft with { Name = WoodTypePolicy.NormalizeName(draft.Name), IsActive = true };
        IdempotencyPipelineResult<Result> outcome = await _idempotency.ExecuteAsync(
            new IdempotencyKey(key),
            Caller.FromActor(actor),
            new Operation("CreateWoodType"),
            PayloadHasher.Compute(JsonSerializer.Serialize(normalized)),
            async token =>
            {
                Result result = await _store.CreateAsync(normalized, token).ConfigureAwait(false);
                return new CommandExecution<Result>(
                    result,
                    new ResultRef(result.IsSuccess ? "success" : $"{RejectedPrefix}{result.Error.Code}"));
            },
            cancellationToken).ConfigureAwait(false);

        if (outcome.Conflict is BusinessError conflict)
        {
            return Result.Failure(conflict);
        }

        if (outcome.WasExecuted)
        {
            return outcome.Value;
        }

        return ReplayResult(outcome.StoredResult?.Value);
    }

    /// <summary>Replaces a wood type's name, price and active flag under its last-read version.</summary>
    /// <param name="id">The wood type identifier.</param>
    /// <param name="draft">The values to save.</param>
    /// <param name="eTag">The If-Match token from the last read.</param>
    /// <param name="actor">The authenticated actor.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    public async Task<Result> UpdateAsync(Guid id, WoodTypeDraft draft, string? eTag, ActorContext actor, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(draft);
        ArgumentNullException.ThrowIfNull(actor);
        if (actor.Role != Role.Owner)
        {
            return Result.Failure(ErrorCode.Forbidden, "Only the owner can change a wood type.");
        }

        if (id == Guid.Empty)
        {
            return Result.Failure(ErrorCode.Validation, "A wood type is required.");
        }

        Result validation = WoodTypePolicy.Validate(draft.Name, draft.PricePerBoardFoot);
        if (validation.IsFailure)
        {
            return validation;
        }

        if (!ETag.TryParse(eTag, out byte[] version) || version.Length != 8)
        {
            return Result.Failure(ErrorCode.StaleVersion, "Reload the wood types before saving.");
        }

        return await _store.UpdateAsync(
            id, draft with { Name = WoodTypePolicy.NormalizeName(draft.Name) }, version, cancellationToken).ConfigureAwait(false);
    }

    private static Result ReplayResult(string? stored)
    {
        if (stored == "success")
        {
            return Result.Success();
        }

        if (stored is not null && stored.StartsWith(RejectedPrefix, StringComparison.Ordinal)
            && Enum.TryParse(stored[RejectedPrefix.Length..], out ErrorCode code) && code != ErrorCode.None)
        {
            return Result.Failure(code, "The original request was rejected. Reload the wood types and try again.");
        }

        return Result.Failure(ErrorCode.Validation, "The original request has not completed; reload before retrying.");
    }
}
