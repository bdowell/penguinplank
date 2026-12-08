using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Production;

namespace UnitTests.Production;

public sealed class BatchSourceOrderPolicyTests
{
    private static readonly BatchSourceOrder s_order = new("Faire", Guid.NewGuid(), "FA-7");

    [Theory]
    [InlineData("Planned", true)]
    [InlineData("InProgress", true)]
    [InlineData("Completed", false)]
    [InlineData("Canceled", false)]
    public void IsInProgress_Status_MatchesOpenWork(string status, bool expected)
    {
        Assert.Equal(expected, BatchSourceOrderPolicy.IsInProgress(status));
    }

    [Fact]
    public void CheckNotInProduction_ProductAlreadyInProgress_RejectsWithOrderNumber()
    {
        Guid variant = Guid.NewGuid();

        Result result = BatchSourceOrderPolicy.CheckNotInProduction(s_order, [variant], new HashSet<Guid> { variant });

        Assert.Equal(ErrorCode.OrderItemInProduction, result.Error.Code);
        Assert.Contains("Faire order FA-7", result.Error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void CheckNotInProduction_NoOverlap_Succeeds()
    {
        Result result = BatchSourceOrderPolicy.CheckNotInProduction(s_order, [Guid.NewGuid()], new HashSet<Guid> { Guid.NewGuid() });

        Assert.True(result.IsSuccess);
    }
}
