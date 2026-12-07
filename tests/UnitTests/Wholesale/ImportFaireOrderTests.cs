using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.Idempotency;
using PenguinPlank.Application.Wholesale;
using PenguinPlank.Domain.Common;

namespace PenguinPlank.UnitTests.Wholesale;

public sealed class ImportFaireOrderTests
{
    [Fact]
    public async Task ExecuteAsync_IdenticalRetry_ReplaysWithoutImportingAgainAsync()
    {
        var catalog = new Catalog();
        var command = new ImportFaireOrder(catalog, new IdempotencyPipeline(new Keys()));
        var actor = new ActorContext(Guid.NewGuid(), Role.Owner);

        Result<Guid> first = await command.ExecuteAsync([1, 2], "key", actor, CancellationToken.None);
        Result<Guid> retry = await command.ExecuteAsync([1, 2], "key", actor, CancellationToken.None);
        Result<Guid> changed = await command.ExecuteAsync([2, 1], "key", actor, CancellationToken.None);

        Assert.True(first.IsSuccess);
        Assert.Equal(first.Value, retry.Value);
        Assert.Equal(ErrorCode.IdempotencyConflict, changed.Error.Code);
        Assert.Equal(1, catalog.ImportCount);
    }

    [Fact]
    public async Task ExecuteAsync_Staff_CannotImportAsync()
    {
        var catalog = new Catalog();
        var command = new ImportFaireOrder(catalog, new IdempotencyPipeline(new Keys()));

        Result<Guid> result = await command.ExecuteAsync([1], "key", new ActorContext(Guid.NewGuid(), Role.Staff), CancellationToken.None);

        Assert.Equal(ErrorCode.Forbidden, result.Error.Code);
        Assert.Equal(0, catalog.ImportCount);
    }

    private sealed class Catalog : IFaireOrderCatalog
    {
        public int ImportCount { get; private set; }
        public Task<Result<Guid>> ImportAsync(byte[] pdf, CancellationToken cancellationToken)
        {
            ImportCount++;
            return Task.FromResult(Result.Success(Guid.NewGuid()));
        }

        public Task<IReadOnlyList<FaireOrderView>> ListAsync(CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<Result> MapLineAsync(Guid lineId, Guid variantId, string eTag, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<Result> VerifyLineMatchAsync(Guid lineId, string eTag, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<Result> LinkShopifyOrderAsync(Guid orderId, string? shopifyOrderReference, string eTag, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<Result> SetShippedAsync(Guid orderId, bool shipped, string eTag, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private sealed class Keys : IIdempotencyStore
    {
        private PayloadHash? _hash;
        private ResultRef? _result;

        public Task<IdempotencyOutcome> BeginAsync(
            IdempotencyKey key, Caller caller, Operation operation, PayloadHash payloadHash, CancellationToken cancellationToken)
        {
            if (_hash is null)
            {
                _hash = payloadHash;
                return Task.FromResult(IdempotencyOutcome.New);
            }

            return Task.FromResult(IdempotencyDecision.ForExisting(_hash.Value, payloadHash, _result));
        }

        public Task CompleteAsync(IdempotencyKey key, ResultRef result, CancellationToken cancellationToken)
        {
            _result = result;
            return Task.CompletedTask;
        }
    }
}
