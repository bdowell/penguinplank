using System.Globalization;
using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.Idempotency;
using PenguinPlank.Domain.Common;

namespace PenguinPlank.Application.Wholesale;

/// <summary>One reviewed or unresolved imported order line. <c>ProductDescription</c> is the matched product name and its wood.</summary>
public sealed record FaireOrderLineView(Guid Id, string? Sku, string Description, int Quantity, decimal UnitPrice, Guid? VariantId, string? VariantLabel, string ETag, string? ProductDescription = null);

/// <summary>An imported order and its lines.</summary>
public sealed record FaireOrderView(Guid Id, string OrderNumber, DateOnly OrderDate, DateOnly ShipDate, IReadOnlyList<FaireOrderLineView> Lines);

/// <summary>Persistence and parsing boundary for Faire packing slips.</summary>
public interface IFaireOrderCatalog
{
    Task<IReadOnlyList<FaireOrderView>> ListAsync(CancellationToken cancellationToken);
    Task<Result<Guid>> ImportAsync(byte[] pdf, CancellationToken cancellationToken);
    Task<Result> MapLineAsync(Guid lineId, Guid variantId, string eTag, CancellationToken cancellationToken);
}

/// <summary>Imports a packing slip using the standard mutation replay protocol.</summary>
public sealed class ImportFaireOrder(IFaireOrderCatalog catalog, IdempotencyPipeline idempotency)
{
    public async Task<Result<Guid>> ExecuteAsync(byte[] pdf, string? key, ActorContext actor, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(pdf);
        ArgumentNullException.ThrowIfNull(actor);
        if (actor.Role != Role.Owner)
        {
            return Result.Failure<Guid>(ErrorCode.Forbidden, "Only the owner can import orders.");
        }

        if (string.IsNullOrWhiteSpace(key) || key.Length > IdempotencyKey.MaxLength)
        {
            return Result.Failure<Guid>(ErrorCode.Validation, "A valid idempotency key is required.");
        }

        var outcome = await idempotency.ExecuteAsync(
            new IdempotencyKey(key), Caller.FromActor(actor), new Operation("ImportFaireOrder"), PayloadHasher.Compute(pdf),
            async token =>
            {
                Result<Guid> result = await catalog.ImportAsync(pdf, token).ConfigureAwait(false);
                return new CommandExecution<Result<Guid>>(result,
                    new ResultRef(result.IsSuccess ? result.Value.ToString("D", CultureInfo.InvariantCulture) : $"rejected:{result.Error.Code}"));
            }, cancellationToken).ConfigureAwait(false);
        if (outcome.Conflict is BusinessError conflict)
        {
            return Result.Failure<Guid>(conflict);
        }

        if (outcome.WasExecuted)
        {
            return outcome.Value;
        }

        string? stored = outcome.StoredResult?.Value;
        if (stored is null)
        {
            return Result.Failure<Guid>(ErrorCode.IdempotencyConflict, "The original import is still pending. Refresh orders before retrying.");
        }

        if (Guid.TryParse(stored, out Guid id))
        {
            return Result.Success(id);
        }

        if (stored is not null && stored.StartsWith("rejected:", StringComparison.Ordinal)
            && Enum.TryParse(stored["rejected:".Length..], out ErrorCode code) && code != ErrorCode.None)
        {
            return Result.Failure<Guid>(code, "The original import was rejected. Review the packing slip and try again.");
        }

        throw new InvalidOperationException("The saved import result is invalid.");
    }
}
