using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Markets;

namespace UnitTests.Markets;

/// <summary>Tests for the pure markets policies (requirements 6.2, 6.6, 7.2, 7.3, 8.3, 8.11, 13.4).</summary>
public class MarketsPoliciesTests
{
    private static readonly DateTimeOffset s_start = new(2026, 6, 6, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Validate_EqualInstants_Succeeds()
    {
        Assert.True(EventDateRangePolicy.Validate(s_start, s_start, s_start, s_start).IsSuccess);
    }

    [Fact]
    public void Validate_OptionalTimesOmitted_Succeeds()
    {
        Assert.True(EventDateRangePolicy.Validate(s_start, s_start.AddHours(8), null, null).IsSuccess);
    }

    [Theory]
    [InlineData(-1, null, null)]
    [InlineData(8, 1, null)]
    [InlineData(8, null, 7)]
    public void Validate_OutOfOrder_FailsWithValidation(int endHours, int? setupHoursAfterStart, int? loadOutHours)
    {
        DateTimeOffset? setup = setupHoursAfterStart is { } s ? s_start.AddHours(s) : null;
        DateTimeOffset? loadOut = loadOutHours is { } l ? s_start.AddHours(l) : null;

        Result result = EventDateRangePolicy.Validate(s_start, s_start.AddHours(endHours), setup, loadOut);

        Assert.Equal(ErrorCode.Validation, result.Error.Code);
    }

    [Theory]
    [InlineData(EventStatus.Planned, EventStatus.Applied)]
    [InlineData(EventStatus.Planned, EventStatus.Accepted)]
    [InlineData(EventStatus.Planned, EventStatus.Canceled)]
    [InlineData(EventStatus.Applied, EventStatus.Planned)]
    [InlineData(EventStatus.Applied, EventStatus.Accepted)]
    [InlineData(EventStatus.Applied, EventStatus.Canceled)]
    [InlineData(EventStatus.Accepted, EventStatus.InProgress)]
    [InlineData(EventStatus.Accepted, EventStatus.Canceled)]
    [InlineData(EventStatus.InProgress, EventStatus.Closed)]
    [InlineData(EventStatus.InProgress, EventStatus.Canceled)]
    public void ValidateTransition_LegalPair_Succeeds(EventStatus current, EventStatus requested)
    {
        Assert.True(EventStatusTransitionPolicy.ValidateTransition(current, requested).IsSuccess);
    }

    [Theory]
    [InlineData(EventStatus.Planned, EventStatus.InProgress)]
    [InlineData(EventStatus.Planned, EventStatus.Closed)]
    [InlineData(EventStatus.Accepted, EventStatus.Closed)]
    [InlineData(EventStatus.Accepted, EventStatus.Planned)]
    [InlineData(EventStatus.InProgress, EventStatus.Planned)]
    [InlineData(EventStatus.Closed, EventStatus.Planned)]
    [InlineData(EventStatus.Closed, EventStatus.Canceled)]
    [InlineData(EventStatus.Canceled, EventStatus.Planned)]
    [InlineData(EventStatus.Planned, EventStatus.Planned)]
    public void ValidateTransition_IllegalPair_FailsWithIllegalStateTransition(EventStatus current, EventStatus requested)
    {
        Result result = EventStatusTransitionPolicy.ValidateTransition(current, requested);

        Assert.Equal(ErrorCode.IllegalStateTransition, result.Error.Code);
    }

    [Fact]
    public void ValidateTransition_AllPairs_OnlyTenAreLegal()
    {
        EventStatus[] all = Enum.GetValues<EventStatus>();

        int legal = all
            .SelectMany(current => all.Select(requested => (current, requested)))
            .Count(pair => EventStatusTransitionPolicy.ValidateTransition(pair.current, pair.requested).IsSuccess);

        Assert.Equal(10, legal);
    }

    [Theory]
    [InlineData(5, 10, 5, true)]
    [InlineData(6, 10, 5, false)]
    [InlineData(1, 0, 0, false)]
    [InlineData(1, 0, 1, false)]
    public void ValidateWithinAvailableStock_Scenarios_MatchExpectation(int requested, int stock, int others, bool expected)
    {
        Result result = AllocationAvailabilityPolicy.ValidateWithinAvailableStock(requested, stock, others);

        Assert.Equal(expected, result.IsSuccess);
        if (!expected)
        {
            Assert.Equal(ErrorCode.AllocationExceedsAvailability, result.Error.Code);
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-3)]
    public void ValidateWithinAvailableStock_NonPositiveQuantity_FailsWithValidation(int requested)
    {
        Result result = AllocationAvailabilityPolicy.ValidateWithinAvailableStock(requested, 10, 0);

        Assert.Equal(ErrorCode.Validation, result.Error.Code);
    }

    [Fact]
    public void ValidatePackable_WithinAllLimits_Succeeds()
    {
        Assert.True(PackQuantityPolicy.ValidatePackable(4, 4, 4, 4).IsSuccess);
    }

    [Theory]
    [InlineData(0, 5, 5, 5, ErrorCode.Validation)]
    [InlineData(5, 5, 5, 4, ErrorCode.Validation)]
    [InlineData(5, 4, 5, 5, ErrorCode.AllocationExceedsAvailability)]
    [InlineData(5, 5, 4, 5, ErrorCode.InsufficientStock)]
    public void ValidatePackable_ExceedsLimit_FailsWithExpectedCode(
        int requested,
        int allocation,
        int stock,
        int planned,
        ErrorCode expected)
    {
        Result result = PackQuantityPolicy.ValidatePackable(requested, allocation, stock, planned);

        Assert.Equal(expected, result.Error.Code);
    }

    [Theory]
    [InlineData(10, 4, 3, 3)]
    [InlineData(10, 4, 6, 0)]
    [InlineData(10, 4, 20, 0)]
    [InlineData(10, 10, 0, 0)]
    [InlineData(10, 0, 0, 10)]
    public void CalculateShortage_Scenarios_MatchFormula(int planned, int packed, int stock, int expected)
    {
        Assert.Equal(expected, PackingShortagePolicy.CalculateShortage(planned, packed, stock));
    }
}
