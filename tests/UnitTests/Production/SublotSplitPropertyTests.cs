using CsCheck;
using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.Production;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Production;
namespace UnitTests.Production;

/// <summary>
/// Property 20 (requirements 4.4, 4.5, 4.6): splitting a batch line yields positive whole sublot quantities that
/// total the parent quantity, any other split is rejected with the line unchanged, and the parent planned quantity
/// is not altered by a split. The policy and the <see cref="BatchLineProgressUseCase"/> split are both checked. The
/// parent quantity staying fixed while sublots move to different stages is covered against SQL Server in
/// <c>ProductionLineProgressApiTests.Split_SublotsProgressIndependentlyAndParentQuantityStaysAsync</c>.
/// </summary>
public class SublotSplitPropertyTests
{
    private const int Iterations = 1000;
    private const int ParentQuantity = 10;
    private static readonly ActorContext s_staff = new(Guid.NewGuid(), Role.Staff);

    [Fact]
    public void ValidateQuantitiesSumToParent_AnyQuantities_AcceptsExactlyPositivePartsThatSumToTheParent()
    {
        Gen.Select(Gen.Int[1, 40], Gen.Int[-3, 25].List[0, 6]).Sample(
            sample =>
            {
                (int parent, List<int> parts) = sample;

                Result result = SublotSplitPolicy.ValidateQuantitiesSumToParent(parent, parts);

                bool expected = parts.Count > 0 && parts.All(part => part > 0) && parts.Sum() == parent;
                return result.IsSuccess == expected
                    && (expected || result.Error.Code == ErrorCode.Validation);
            },
            iter: Iterations);
    }

    [Fact]
    public void ValidateQuantitiesSumToParent_AnyPartitionOfTheParent_IsAccepted()
    {
        Gen.Int[1, 15].List[1, 6].Sample(
            parts => SublotSplitPolicy.ValidateQuantitiesSumToParent(parts.Sum(), parts).IsSuccess,
            iter: Iterations);
    }

    [Fact]
    public async Task SplitAsync_AnyQuantities_SucceedsOnlyWhenPositiveAndTheyTotalTheParentAsync()
    {
        await Gen.Select(Gen.Int[0, 9], Gen.Int[-2, 14], (pick, value) => pick == 0 ? (int?)null : value).List[0, 5].SampleAsync(
            async quantities =>
            {
                var harness = new BatchLineProgressUseCaseTests.Harness();
                BatchLineForProgress before = harness.Store.Line;

                Result<SplitLineResult> result = await harness.UseCase.SplitAsync(
                    harness.Split([.. quantities]),
                    s_staff,
                    CancellationToken.None);

                bool expected = quantities.Count > 0
                    && quantities.All(quantity => quantity is > 0)
                    && quantities.Sum(quantity => quantity!.Value) == ParentQuantity;
                Assert.Equal(expected, result.IsSuccess);
                if (!expected)
                {
                    Assert.Empty(harness.Store.Splits);
                    Assert.Equal(before, harness.Store.Line);
                    return;
                }

                SplitRecord split = Assert.Single(harness.Store.Splits);
                Assert.Equal(quantities.Select(quantity => quantity!.Value), split.Sublots.Select(sublot => sublot.Quantity));
                Assert.Equal(ParentQuantity, split.Sublots.Sum(sublot => sublot.Quantity));
                Assert.Equal(before.CurrentStageId, split.CurrentStageId);
                Assert.Equal(ParentQuantity, harness.Store.Line.PlannedQuantity);
                Assert.Equal(quantities.Select(quantity => quantity!.Value), result.Value.Sublots.Select(sublot => sublot.PlannedQuantity));
            },
            iter: Iterations);
    }
}
