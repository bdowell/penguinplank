using CsCheck;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Production;
namespace UnitTests.Production;

/// <summary>
/// Property 23 (requirements 5.1, 5.2): a batch completion is valid only when every line has a disposition and its
/// accepted, rework and scrap quantities are non-negative and add up exactly to the line quantity. The line rule is
/// checked in <see cref="QualityDispositionPolicy"/> and the whole-batch rule in <see cref="BatchCompletionPolicy"/>.
/// The use case refusing an incomplete completion with nothing received is checked in
/// <c>BatchStockPropertyTests</c>.
/// </summary>
public class BatchCompletionPropertyTests
{
    private const int Iterations = 1000;
    private static readonly Guid s_stageId = Guid.NewGuid();
    private static readonly WorkflowSnapshot s_snapshot = new(
        Guid.NewGuid(),
        "Boards",
        [new WorkflowSnapshotStage(s_stageId, "Sand", 0, 0)]);

    [Fact]
    public void ValidateDispositionSumsToQuantity_AnyQuantities_AcceptsExactlyNonNegativePartsThatSumToTheLine()
    {
        Gen.Select(Gen.Int[0, 40], Gen.Int[-3, 45], Gen.Int[-3, 45], Gen.Int[-3, 45]).Sample(
            sample =>
            {
                (int quantity, int accepted, int rework, int scrap) = sample;

                Result result = QualityDispositionPolicy.ValidateDispositionSumsToQuantity(quantity, accepted, rework, scrap);

                bool nonNegative = accepted >= 0 && rework >= 0 && scrap >= 0;
                bool expected = nonNegative && accepted + rework + scrap == quantity;
                if (expected)
                {
                    return result.IsSuccess;
                }

                return result.IsFailure
                    && result.Error.Code == (nonNegative ? ErrorCode.DispositionIncomplete : ErrorCode.Validation);
            },
            iter: Iterations);
    }

    [Fact]
    public void ValidateDispositionSumsToQuantity_AnySplitOfTheLine_IsAccepted()
    {
        Gen.Int[0, 500].SelectMany(accepted => Gen.Int[0, 500].SelectMany(rework =>
            Gen.Int[0, 500].Select(scrap => (accepted, rework, scrap))))
            .Sample(
                parts => QualityDispositionPolicy
                    .ValidateDispositionSumsToQuantity(parts.accepted + parts.rework + parts.scrap, parts.accepted, parts.rework, parts.scrap)
                    .IsSuccess,
                iter: Iterations);
    }

    [Fact]
    public void Validate_AnyLineSetAndDispositions_AcceptsExactlyWhenEveryLineIsDispositionedAndSumsToItsQuantity()
    {
        Gen<(int Quantity, int Accepted, bool HasDisposition)> genLine = Gen.Int[1, 20].SelectMany(quantity =>
            Gen.Select(Gen.Int[0, quantity], Gen.Int[0, 3], Gen.Bool, (accepted, drift, has) => (quantity, accepted + (drift == 0 ? 0 : drift - 2), has)));

        genLine.List[1, 5].Sample(
            lineSpecs =>
            {
                CompletableLine[] lines = [.. lineSpecs.Select(spec => new CompletableLine(Guid.NewGuid(), spec.Quantity))];
                LineDisposition[] dispositions =
                [
                    .. lineSpecs.Select((spec, index) => (spec, index))
                        .Where(item => item.spec.HasDisposition)
                        .Select(item => new LineDisposition(lines[item.index].LineId, item.spec.Accepted, item.spec.Quantity - item.spec.Accepted, 0, s_stageId, null)),
                ];

                Result result = BatchCompletionPolicy.Validate(lines, dispositions, s_snapshot);

                // Rework is defined as the remainder, so a disposition is exact unless the accepted drift pushed it
                // below zero or above the quantity.
                bool allDispositioned = lineSpecs.All(spec => spec.HasDisposition);
                bool allExact = lineSpecs.Where(spec => spec.HasDisposition)
                    .All(spec => spec.Accepted >= 0 && spec.Accepted <= spec.Quantity);
                bool expected = allDispositioned && allExact;
                return result.IsSuccess == expected;
            },
            iter: Iterations);
    }

    [Fact]
    public void Validate_AnyLineMissingItsDisposition_RejectsAsDispositionIncomplete()
    {
        Gen.Int[1, 6].SelectMany(count => Gen.Int[0, count - 1].Select(missing => (count, missing))).Sample(
            sample =>
            {
                CompletableLine[] lines = [.. Enumerable.Range(0, sample.count).Select(_ => new CompletableLine(Guid.NewGuid(), 3))];
                LineDisposition[] dispositions =
                [
                    .. lines.Where((_, index) => index != sample.missing).Select(line => new LineDisposition(line.LineId, 3, 0, 0, null, null)),
                ];

                Result result = BatchCompletionPolicy.Validate(lines, dispositions, s_snapshot);

                return result.IsFailure && result.Error.Code == ErrorCode.DispositionIncomplete;
            },
            iter: Iterations);
    }
}
