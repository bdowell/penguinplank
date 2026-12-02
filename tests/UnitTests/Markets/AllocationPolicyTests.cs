using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Inventory;
using PenguinPlank.Domain.Markets;

namespace UnitTests.Markets;

/// <summary>
/// Unit tests for <see cref="PieceAllocationPolicy"/> and <see cref="EventAllocationSummaryCalculator"/> with
/// ordinary values (requirements 7.4, 7.5, 7.10).
/// </summary>
public sealed class AllocationPolicyTests
{
    private static readonly Guid s_variantA = new("00000000-0000-0000-0000-00000000000a");
    private static readonly Guid s_variantB = new("00000000-0000-0000-0000-00000000000b");

    [Fact]
    public void ValidateAllocatable_FreeUnsoldPieceOfQuantityOne_Succeeds()
    {
        Result result = PieceAllocationPolicy.ValidateAllocatable(1, isSold: false, hasActiveAllocation: false);

        Assert.True(result.IsSuccess);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    [InlineData(-1)]
    public void ValidateAllocatable_QuantityOtherThanOne_ReturnsValidation(int quantity)
    {
        Result result = PieceAllocationPolicy.ValidateAllocatable(quantity, isSold: false, hasActiveAllocation: false);

        Assert.Equal(ErrorCode.Validation, result.Error.Code);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void ValidateAllocatable_SoldOrAlreadyAllocated_ReturnsSerializedPieceUnavailable(bool isSold, bool hasActiveAllocation)
    {
        Result result = PieceAllocationPolicy.ValidateAllocatable(1, isSold, hasActiveAllocation);

        Assert.Equal(ErrorCode.SerializedPieceUnavailable, result.Error.Code);
    }

    [Fact]
    public void Summarize_PlanAllocationAndStock_ReportsPlannedAllocatedPackedAndShortage()
    {
        VariantPlanFact[] plan = [new(s_variantA, 10, 3)];
        EventAllocationFact[] allocations =
        [
            new(s_variantA, AllocationState.Reserved, 4, 0),
            new(s_variantA, AllocationState.Released, 5, 0),
        ];
        VariantStockFact[] stock = [new(s_variantA, 6, 4)];

        VariantAllocationSummary summary = Assert.Single(EventAllocationSummaryCalculator.Summarize(plan, allocations, stock));

        Assert.Equal(s_variantA, summary.VariantId);
        Assert.Equal(10, summary.PlannedQuantity);
        Assert.Equal(4, summary.AllocatedQuantity);
        Assert.Equal(3, summary.PackedQuantity);

        // Available to pack: 4 still reserved for this Event + (6 on hand - 4 reserved) free = 6. 10 - 3 - 6 = 1.
        Assert.Equal(1, summary.ShortageQuantity);
    }

    [Fact]
    public void Summarize_StockCoversThePlan_ReportsNoShortage()
    {
        VariantPlanFact[] plan = [new(s_variantA, 5, 0)];
        EventAllocationFact[] allocations = [new(s_variantA, AllocationState.Reserved, 5, 0)];
        VariantStockFact[] stock = [new(s_variantA, 5, 5)];

        VariantAllocationSummary summary = Assert.Single(EventAllocationSummaryCalculator.Summarize(plan, allocations, stock));

        Assert.Equal(0, summary.ShortageQuantity);
    }

    [Fact]
    public void Summarize_PartiallyFulfilledAllocation_CountsOnlyTheUndeliveredPartAsStillAvailable()
    {
        // 3 of the 5 allocated units were packed already, so 2 remain reserved and the Workshop holds just those 2.
        VariantPlanFact[] plan = [new(s_variantA, 8, 3)];
        EventAllocationFact[] allocations = [new(s_variantA, AllocationState.Reserved, 5, 3)];
        VariantStockFact[] stock = [new(s_variantA, 2, 2)];

        VariantAllocationSummary summary = Assert.Single(EventAllocationSummaryCalculator.Summarize(plan, allocations, stock));

        Assert.Equal(5, summary.AllocatedQuantity);
        Assert.Equal(3, summary.PackedQuantity);
        Assert.Equal(3, summary.ShortageQuantity);
    }

    [Fact]
    public void Summarize_AllocationWithoutPlanLineOrStock_IsListedWithZeroPlanAndNoShortage()
    {
        EventAllocationFact[] allocations = [new(s_variantB, AllocationState.Reserved, 2, 0)];

        VariantAllocationSummary summary = Assert.Single(EventAllocationSummaryCalculator.Summarize([], allocations, []));

        Assert.Equal(s_variantB, summary.VariantId);
        Assert.Equal(0, summary.PlannedQuantity);
        Assert.Equal(2, summary.AllocatedQuantity);
        Assert.Equal(0, summary.ShortageQuantity);
    }

    [Fact]
    public void Summarize_PlannedVariantWithNoStock_ReportsFullShortage()
    {
        VariantPlanFact[] plan = [new(s_variantA, 4, 1)];

        VariantAllocationSummary summary = Assert.Single(EventAllocationSummaryCalculator.Summarize(plan, [], []));

        Assert.Equal(3, summary.ShortageQuantity);
    }

    [Fact]
    public void Summarize_SeveralPlanLinesOfOneVariantAndTwoVariants_SumsPerVariantInIdentifierOrder()
    {
        VariantPlanFact[] plan = [new(s_variantB, 2, 0), new(s_variantA, 3, 1), new(s_variantA, 4, 2)];

        IReadOnlyList<VariantAllocationSummary> summaries = EventAllocationSummaryCalculator.Summarize(plan, [], []);

        Assert.Equal([s_variantA, s_variantB], summaries.Select(summary => summary.VariantId));
        Assert.Equal(7, summaries[0].PlannedQuantity);
        Assert.Equal(3, summaries[0].PackedQuantity);
    }
}
