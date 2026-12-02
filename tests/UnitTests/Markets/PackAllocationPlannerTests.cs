using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Markets;

namespace UnitTests.Markets;

/// <summary>Unit tests for <see cref="PackAllocationPlanner"/> and <see cref="PackingCheckPolicy"/> (requirements 8.1 to 8.3, 8.5, 8.6).</summary>
public sealed class PackAllocationPlannerTests
{
    private static readonly DateTimeOffset s_t0 = new(2026, 5, 1, 9, 0, 0, TimeSpan.Zero);

    private static PackableAllocation Pool(int allocated, int fulfilled, int minutesAfter) =>
        new(Guid.NewGuid(), null, allocated, fulfilled, s_t0.AddMinutes(minutesAfter));

    [Fact]
    public void Plan_QuantityWithinOneAllocation_DrawsOnlyThatAllocationOnce()
    {
        PackableAllocation allocation = Pool(allocated: 5, fulfilled: 1, minutesAfter: 0);

        Result<IReadOnlyList<AllocationDraw>> plan = PackAllocationPlanner.Plan([allocation], [], 3);

        AllocationDraw draw = Assert.Single(plan.Value);
        Assert.Equal(allocation.AllocationId, draw.AllocationId);
        Assert.Equal(3, draw.Quantity);
    }

    [Fact]
    public void Plan_QuantitySpanningAllocations_DrawsOldestFirstAndTotalsTheRequest()
    {
        PackableAllocation older = Pool(allocated: 2, fulfilled: 0, minutesAfter: 0);
        PackableAllocation newer = Pool(allocated: 4, fulfilled: 0, minutesAfter: 5);

        Result<IReadOnlyList<AllocationDraw>> plan = PackAllocationPlanner.Plan([newer, older], [], 5);

        Assert.Equal(5, plan.Value.Sum(draw => draw.Quantity));
        Assert.Equal(2, plan.Value.Single(draw => draw.AllocationId == older.AllocationId).Quantity);
        Assert.Equal(3, plan.Value.Single(draw => draw.AllocationId == newer.AllocationId).Quantity);
    }

    [Fact]
    public void Plan_QuantityBeyondTheRemainingAllocation_FailsWithoutDrawing()
    {
        Result<IReadOnlyList<AllocationDraw>> plan = PackAllocationPlanner.Plan([Pool(3, 2, 0)], [], 2);

        Assert.Equal(ErrorCode.AllocationExceedsAvailability, plan.Error.Code);
    }

    [Fact]
    public void Plan_PieceWithItsOwnAllocation_DrawsThatAllocationNotThePool()
    {
        var pieceId = Guid.NewGuid();
        var own = new PackableAllocation(Guid.NewGuid(), pieceId, 1, 0, s_t0);
        PackableAllocation pool = Pool(2, 0, 1);

        Result<IReadOnlyList<AllocationDraw>> plan = PackAllocationPlanner.Plan([pool, own], [pieceId], 1);

        AllocationDraw draw = Assert.Single(plan.Value);
        Assert.Equal(own.AllocationId, draw.AllocationId);
    }

    [Fact]
    public void Plan_PieceWithoutAnAllocationOfItsOwn_DrawsThePool()
    {
        PackableAllocation pool = Pool(2, 0, 1);
        var otherPiece = new PackableAllocation(Guid.NewGuid(), Guid.NewGuid(), 1, 0, s_t0);

        Result<IReadOnlyList<AllocationDraw>> plan = PackAllocationPlanner.Plan([pool, otherPiece], [Guid.NewGuid()], 1);

        Assert.Equal(pool.AllocationId, Assert.Single(plan.Value).AllocationId);
    }

    [Fact]
    public void CalculateCoverable_AFulfilledAllocation_CoversNothing()
    {
        int coverable = PackAllocationPlanner.CalculateCoverable([Pool(2, 2, 0)], [], 1);

        Assert.Equal(0, coverable);
    }

    [Theory]
    [InlineData(PackingItemKind.Product, 1, false)]
    [InlineData(PackingItemKind.Equipment, 1, false)]
    [InlineData(PackingItemKind.Consumable, -1, false)]
    [InlineData(PackingItemKind.Consumable, 0, true)]
    [InlineData(PackingItemKind.Consumable, 12, true)]
    [InlineData(PackingItemKind.Product, null, true)]
    [InlineData(PackingItemKind.Equipment, null, true)]
    public void Validate_PackedQuantityByKind_AllowsOnlyAConsumableQuantity(PackingItemKind kind, int? quantity, bool allowed)
    {
        Result result = PackingCheckPolicy.Validate(kind, quantity);

        Assert.Equal(allowed, result.IsSuccess);
    }
}
