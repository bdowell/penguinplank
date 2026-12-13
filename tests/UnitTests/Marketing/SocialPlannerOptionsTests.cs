using PenguinPlank.Application.Marketing;
using PenguinPlank.Domain.Common;

namespace UnitTests.Marketing;

/// <summary>Unit tests for <see cref="SocialPlannerOptions"/>.</summary>
public sealed class SocialPlannerOptionsTests
{
    [Fact]
    public void New_Default_Is24HoursAndValid()
    {
        var options = new SocialPlannerOptions();

        Assert.Equal(24, options.StockFreshnessHours);
        Assert.Equal(TimeSpan.FromHours(24), options.FreshnessLimit);
        Assert.True(options.Validate().IsSuccess);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(24)]
    [InlineData(168)]
    public void Validate_HoursInRange_Succeeds(int hours)
    {
        var options = new SocialPlannerOptions { StockFreshnessHours = hours };

        Assert.True(options.Validate().IsSuccess);
        Assert.Equal(TimeSpan.FromHours(hours), options.FreshnessLimit);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(169)]
    [InlineData(-1)]
    public void Validate_HoursOutOfRange_ReturnsValidationFailure(int hours)
    {
        var options = new SocialPlannerOptions { StockFreshnessHours = hours };

        Result result = options.Validate();

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorCode.Validation, result.Error.Code);
    }
}
