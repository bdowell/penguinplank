using CsCheck;
using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.Idempotency;
using PenguinPlank.Application.Markets;
using PenguinPlank.Application.Production;
using PenguinPlank.Domain.Catalog;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Production;
using UnitTests.Markets;
using UnitTests.Production;
namespace UnitTests.CrossCommand;
/// <summary>
/// Property 12 (requirements 1.13, 9.15): archived master data rejects every new Phase B transaction. The allocation,
/// pack, batch completion and batch creation use cases refuse a command that names an archived variant (or piece) with
/// <see cref="ErrorCode.ArchivedRecord"/> for any quantity and key, write nothing, and accept the same command once the
/// record is active, so the refusal comes from the archive flag. The stock movement and sale checks run in the
/// relational stock service and sale store; their property is <c>ArchivedMasterDataIntegrationPropertyTests</c>.
/// </summary>
public class ArchivedMasterDataPropertyTests
{
    private const int Iterations = 1000;
    private static readonly ActorContext s_owner = new(Guid.NewGuid(), Role.Owner);
    private static readonly DateTimeOffset s_now = new(2026, 5, 1, 9, 0, 0, TimeSpan.Zero);
    private static readonly Gen<string> s_genKey = Gen.String[Gen.Char.AlphaNumeric, 0, 40].Select(suffix => "k" + suffix);

    [Fact]
    public async Task CreateAsync_AnyQuantityOfAnArchivedVariant_IsRejectedAndNoAllocationIsStoredAsync()
    {
        await Gen.Select(Gen.Int[1, 50], s_genKey, Gen.Bool).SampleAsync(
            async sample =>
            {
                (int quantity, string key, bool archived) = sample;
                var store = new StatefulAllocationStore(1000, TrackingMode.Quantity) { VariantIsActive = !archived };
                CreateAllocationUseCase useCase = CreateAllocationUseCaseFor(store);
                Result<Guid> result = await useCase.CreateAsync(
                    new CreateAllocationRequest(Guid.NewGuid(), Guid.NewGuid(), null, quantity),
                    key,
                    s_owner,
                    CancellationToken.None);
                if (archived)
                {
                    Assert.Equal(ErrorCode.ArchivedRecord, result.Error.Code);
                    Assert.Empty(store.Allocations);
                }
                else
                {
                    Assert.True(result.IsSuccess);
                    Assert.Single(store.Allocations);
                }
            },
            iter: Iterations);
    }

    [Fact]
    public async Task CreateAsync_AnyArchivedPiece_IsRejectedAndNoAllocationIsStoredAsync()
    {
        await Gen.Select(s_genKey, Gen.Bool).SampleAsync(
            async sample =>
            {
                (string key, bool archived) = sample;
                var variantId = Guid.NewGuid();
                var pieceId = Guid.NewGuid();
                var store = new StatefulAllocationStore(1, TrackingMode.Serialized) { PiecesAreActive = !archived };
                store.AddPiece(pieceId, variantId, isSold: false);
                Result<Guid> result = await CreateAllocationUseCaseFor(store).CreateAsync(
                    new CreateAllocationRequest(Guid.NewGuid(), variantId, pieceId, 1),
                    key,
                    s_owner,
                    CancellationToken.None);
                if (archived)
                {
                    Assert.Equal(ErrorCode.ArchivedRecord, result.Error.Code);
                    Assert.Empty(store.Allocations);
                }
                else
                {
                    Assert.True(result.IsSuccess);
                }
            },
            iter: Iterations);
    }

    [Fact]
    public async Task PackAsync_AnyQuantityOfAnArchivedVariant_IsRejectedAndNothingIsPackedAsync()
    {
        await Gen.Select(Gen.Int[1, 50], s_genKey, Gen.Bool).SampleAsync(
            async sample =>
            {
                (int quantity, string key, bool archived) = sample;
                PackFacts facts = PackEventItemUseCaseTests.QuantityFacts(planned: 1000, workshop: 1000, allocated: 1000);
                var harness = new PackEventItemUseCaseTests.Harness(
                    facts with { Variant = new PackVariantFacts(!archived, TrackingMode.Quantity) });
                Result<Guid> result = await harness.Pack(quantity, key);
                if (archived)
                {
                    Assert.Equal(ErrorCode.ArchivedRecord, result.Error.Code);
                    Assert.Empty(harness.Store.Packs);
                    Assert.Empty(harness.Stock.Transfers);
                }
                else
                {
                    Assert.True(result.IsSuccess);
                    Assert.Single(harness.Store.Packs);
                }
            },
            iter: Iterations);
    }

    [Fact]
    public async Task CompleteAsync_AnyAcceptedQuantityOfAnArchivedVariant_IsRejectedAndNothingIsReceivedAsync()
    {
        await Gen.Select(Gen.Int[1, 50], s_genKey, Gen.Bool).SampleAsync(
            async sample =>
            {
                (int quantity, string key, bool archived) = sample;
                var harness = new CompleteBatchUseCaseTests.Harness();
                harness.Store.Variants[CompleteBatchUseCaseTests.Harness.QuantityVariant] = new VariantForCompletion(
                    CompleteBatchUseCaseTests.Harness.QuantityVariant,
                    !archived,
                    TrackingMode.Quantity,
                    []);
                Guid lineId = harness.AddLine(CompleteBatchUseCaseTests.Harness.QuantityVariant, quantity);
                Result<BatchCompletionResult> result = await harness.CompleteAsync(
                    key,
                    new LineDispositionRequest { LineId = lineId, Accepted = quantity });
                if (archived)
                {
                    Assert.Equal(ErrorCode.ArchivedRecord, result.Error.Code);
                    Assert.Empty(harness.Store.Saved);
                    Assert.Empty(harness.Stock.Receipts);
                }
                else
                {
                    Assert.True(result.IsSuccess);
                    Assert.Single(harness.Stock.Receipts);
                }
            },
            iter: Iterations);
    }

    [Fact]
    public async Task CreateAsync_AnyQuantityOfAnArchivedVariant_IsRejectedAndNoBatchIsCreatedAsync()
    {
        await Gen.Select(Gen.Int[1, 50], s_genKey, Gen.Bool).SampleAsync(
            async sample =>
            {
                (int quantity, string key, bool archived) = sample;
                var harness = new CreateBatchUseCaseTests.Harness();
                Guid variantId = harness.AddVariant(isActive: !archived);
                Result<Guid> result = await harness.UseCase.CreateAsync(
                    harness.ValidRequest() with { Lines = [new BatchLineDraft(variantId, quantity)] },
                    key,
                    s_owner,
                    CancellationToken.None);
                if (archived)
                {
                    Assert.Equal(ErrorCode.ArchivedRecord, result.Error.Code);
                    Assert.Empty(harness.Store.Created);
                }
                else
                {
                    Assert.True(result.IsSuccess);
                    Assert.Single(harness.Store.Created);
                }
            },
            iter: Iterations);
    }

    private static CreateAllocationUseCase CreateAllocationUseCaseFor(StatefulAllocationStore store) =>
        new(
            store,
            new RollbackRecordingRunner(),
            new IdempotencyPipeline(new StockTestIdempotencyStore()),
            new GuidIdentifierGenerator(),
            new StockTestClock(s_now));
}
