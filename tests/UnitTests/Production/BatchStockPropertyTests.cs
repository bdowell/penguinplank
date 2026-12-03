using CsCheck;
using PenguinPlank.Application.Inventory;
using PenguinPlank.Application.Production;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Production;
namespace UnitTests.Production;

/// <summary>
/// Property 24 (requirements 5.3, 5.4, 5.6, 5.14): accepted output becomes Workshop stock exactly once, with one
/// piece and one Receipt line per accepted serialized unit, and Rework and Scrap never create stock but show in the
/// completed record. Property 25 (requirements 5.7, 5.11): reworked units return to a stage of the snapshot, and a
/// repeated or cross-key completion has no further effect. Each property drives <see cref="CompleteBatchUseCase"/>
/// over the hand-written fakes of <see cref="CompleteBatchUseCaseTests"/>.
/// </summary>
public class BatchStockPropertyTests
{
    private const int Iterations = 1000;
    private const string Key = "key-1";

    private static readonly Gen<List<LineSpec>> s_genLines = Gen.Int[1, 12]
        .SelectMany(quantity => Gen.Select(
            Gen.Bool,
            Gen.Int[0, quantity],
            Gen.Int[0, 100],
            (serialized, accepted, reworkPercent) =>
                new LineSpec(serialized, quantity, accepted, (quantity - accepted) * reworkPercent / 100)))
        .List[1, 4];

    [Fact]
    public async Task CompleteAsync_AnyDispositions_ReceivesExactlyTheAcceptedUnitsOnceAtTheWorkshopAsync()
    {
        await s_genLines.SampleAsync(
            async specs =>
            {
                var harness = new CompleteBatchUseCaseTests.Harness();
                LineDispositionRequest[] requests = AddLines(harness, specs);

                Result<BatchCompletionResult> result = await harness.CompleteAsync(Key, requests);

                Assert.True(result.IsSuccess);
                int accepted = specs.Sum(spec => spec.Accepted);
                BatchCompletionRecord saved = Assert.Single(harness.Store.Saved);
                if (accepted == 0)
                {
                    Assert.Empty(harness.Stock.Receipts);
                    Assert.Empty(saved.Pieces);
                }
                else
                {
                    ReceiveStockRequest receipt = Assert.Single(harness.Stock.Receipts);
                    Assert.Equal(harness.Store.WorkshopLocationId, receipt.LocationId);
                    Assert.Equal(accepted, receipt.Lines.Sum(line => line.Quantity));
                    int acceptedSerialized = specs.Where(spec => spec.Serialized).Sum(spec => spec.Accepted);
                    Assert.Equal(acceptedSerialized, saved.Pieces.Count);
                    StockLineRequest[] pieceLines = [.. receipt.Lines.Where(line => line.PieceId is not null)];
                    Assert.Equal(acceptedSerialized, pieceLines.Length);
                    Assert.All(pieceLines, line => Assert.Equal(1, line.Quantity));
                    Assert.Equal(
                        saved.Pieces.Select(piece => piece.PieceId).Order(),
                        pieceLines.Select(line => line.PieceId!.Value).Order());
                }

                Assert.Equal(accepted, result.Value.AcceptedQuantity);
                Assert.Equal(specs.Sum(spec => spec.Rework), result.Value.ReworkQuantity);
                Assert.Equal(specs.Sum(spec => spec.Scrap), result.Value.ScrapQuantity);
            },
            iter: Iterations);
    }

    [Fact]
    public async Task CompleteAsync_DispositionsThatDoNotSumToTheLine_ReceivesNothingAndRecordsNothingAsync()
    {
        await Gen.Select(s_genLines, Gen.Int[0, 3], Gen.Int[1, 5], Gen.Bool).SampleAsync(
            async sample =>
            {
                (List<LineSpec> specs, int lineToBreak, int delta, bool tooMany) = sample;
                var harness = new CompleteBatchUseCaseTests.Harness();
                LineDispositionRequest[] requests = AddLines(harness, specs);
                int index = lineToBreak % requests.Length;
                int accepted = requests[index].Accepted!.Value;
                requests[index] = requests[index] with { Accepted = tooMany ? accepted + delta : -delta };

                Result<BatchCompletionResult> result = await harness.CompleteAsync(Key, requests);

                Assert.True(result.IsFailure);
                Assert.Empty(harness.Stock.Receipts);
                Assert.Empty(harness.Store.Saved);
                Assert.Equal(BatchCreationPolicy.InitialBatchStatus, harness.Store.Batch!.Status);
            },
            iter: Iterations);
    }

    [Fact]
    public async Task CompleteAsync_ReworkStageChosenAtRandom_ReturnsUnitsOnlyToAStageOfTheSnapshotAsync()
    {
        await Gen.Select(Gen.Int[1, 12], Gen.Int[0, 3]).SampleAsync(
            async sample =>
            {
                (int quantity, int stageChoice) = sample;
                var harness = new CompleteBatchUseCaseTests.Harness();
                Guid line = harness.AddLine(CompleteBatchUseCaseTests.Harness.QuantityVariant, quantity);
                Guid[] stages = [harness.GlueUp, harness.Cure, harness.Sand, Guid.NewGuid()];
                Guid chosen = stages[stageChoice];

                Result<BatchCompletionResult> result = await harness.CompleteAsync(
                    Key,
                    new LineDispositionRequest { LineId = line, Rework = quantity, ReworkStageId = chosen });

                bool inSnapshot = stageChoice < 3;
                Assert.Equal(inSnapshot, result.IsSuccess);
                Assert.Empty(harness.Stock.Receipts);
                if (inSnapshot)
                {
                    ReworkReturnRecord rework = harness.Store.Saved.Single().Lines.Single().ReworkReturn!;
                    Assert.Equal(chosen, rework.StageId);
                    Assert.Equal(harness.GlueUp, harness.Store.Saved.Single().Lines.Single().PriorStageId);
                }
                else
                {
                    Assert.Equal(ErrorCode.Validation, result.Error.Code);
                    Assert.Empty(harness.Store.Saved);
                }
            },
            iter: Iterations);
    }

    [Fact]
    public async Task CompleteAsync_RepeatedWithSameKeyAndPayload_ReplaysTheOriginalResultWithoutFurtherEffectAsync()
    {
        await Gen.Select(s_genLines, Gen.Int[1, 3]).SampleAsync(
            async sample =>
            {
                (List<LineSpec> specs, int repeats) = sample;
                var harness = new CompleteBatchUseCaseTests.Harness();
                LineDispositionRequest[] requests = AddLines(harness, specs);
                Result<BatchCompletionResult> first = await harness.CompleteAsync(Key, requests);
                int receiptsAfterFirst = harness.Stock.Receipts.Count;
                int savedAfterFirst = harness.Store.Saved.Count;

                for (int repeat = 0; repeat < repeats; repeat++)
                {
                    Result<BatchCompletionResult> again = await harness.CompleteAsync(Key, requests);

                    Assert.True(again.IsSuccess);
                    Assert.Equal(first.Value.AcceptedQuantity, again.Value.AcceptedQuantity);
                    Assert.Equal(first.Value.ReworkQuantity, again.Value.ReworkQuantity);
                    Assert.Equal(first.Value.ScrapQuantity, again.Value.ScrapQuantity);
                    Assert.Equal(first.Value.ETag, again.Value.ETag);
                }

                Assert.Equal(receiptsAfterFirst, harness.Stock.Receipts.Count);
                Assert.Equal(savedAfterFirst, harness.Store.Saved.Count);
            },
            iter: Iterations);
    }

    [Fact]
    public async Task CompleteAsync_SecondCompletionUnderAnotherKey_IsRefusedWithoutFurtherEffectAsync()
    {
        await s_genLines.SampleAsync(
            async specs =>
            {
                var harness = new CompleteBatchUseCaseTests.Harness();
                LineDispositionRequest[] requests = AddLines(harness, specs);
                await harness.CompleteAsync(Key, requests);
                int receiptsAfterFirst = harness.Stock.Receipts.Count;
                int savedAfterFirst = harness.Store.Saved.Count;

                Result<BatchCompletionResult> second = await harness.CompleteAsync("key-2", requests);

                Assert.Equal(ErrorCode.BatchAlreadyCompleted, second.Error.Code);
                Assert.Equal(receiptsAfterFirst, harness.Stock.Receipts.Count);
                Assert.Equal(savedAfterFirst, harness.Store.Saved.Count);
            },
            iter: Iterations);
    }

    private static LineDispositionRequest[] AddLines(CompleteBatchUseCaseTests.Harness harness, List<LineSpec> specs) =>
    [
        .. specs.Select(spec => new LineDispositionRequest
        {
            LineId = harness.AddLine(
                spec.Serialized ? CompleteBatchUseCaseTests.Harness.SerializedVariant : CompleteBatchUseCaseTests.Harness.QuantityVariant,
                spec.Quantity),
            Accepted = spec.Accepted,
            Rework = spec.Rework,
            Scrap = spec.Scrap,
            ReworkStageId = spec.Rework > 0 ? harness.Sand : null,
            ScrapReason = spec.Scrap > 0 ? "Knot split" : null,
        }),
    ];

    private sealed record LineSpec(bool Serialized, int Quantity, int Accepted, int Rework)
    {
        public int Scrap => Quantity - Accepted - Rework;
    }
}
