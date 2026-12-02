using System.Globalization;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Markets;
using PenguinPlank.Domain.Sales;

namespace UnitTests.Sales;

/// <summary>
/// Unit tests for the pure policies behind the record-sale command: totals and rounding, the source Location and closed
/// Event decision, the header, and the payment method (requirements 9.1, 9.2, 9.4, 9.10, 9.11, 12.10).
/// </summary>
public sealed class SaleRecordingPoliciesTests
{
    private static readonly Guid s_eventId = Guid.NewGuid();
    private static readonly Guid s_eventLocation = Guid.NewGuid();
    private static readonly Guid s_statedLocation = Guid.NewGuid();

    [Fact]
    public void Calculate_MultipleLines_SumsRoundedAmountsIntoTotals()
    {
        SaleLineMoney[] lines =
        [
            new(2, Amount("10.005"), Amount("1.004"), Amount("0.825")),
            new(1, Amount("4.50"), Amount("0"), Amount("0.36")),
        ];

        Result<SaleTotals> result = SaleTotalsCalculator.Calculate(lines);

        Assert.True(result.IsSuccess);
        SaleTotals totals = result.Value;
        Assert.Equal(Amount("24.52"), totals.Subtotal);
        Assert.Equal(Amount("1.00"), totals.DiscountTotal);
        Assert.Equal(Amount("1.19"), totals.TaxTotal);
        Assert.Equal(Amount("24.71"), totals.GrandTotal);
        Assert.Equal(new SaleLineMoney(2, Amount("10.01"), Amount("1.00"), Amount("0.83")), totals.Lines[0]);
    }

    [Fact]
    public void Calculate_DiscountEqualToGross_Succeeds()
    {
        Result<SaleTotals> result = SaleTotalsCalculator.Calculate([new(2, 10m, 20m, 0m)]);

        Assert.True(result.IsSuccess);
        Assert.Equal(0m, result.Value.GrandTotal);
    }

    [Theory]
    [InlineData("-0.01", "0", "0", 1)]
    [InlineData("10", "-1", "0", 1)]
    [InlineData("10", "0", "-0.01", 1)]
    [InlineData("10", "20.01", "0", 2)]
    [InlineData("10", "0", "0", 0)]
    [InlineData("-0.004", "0", "0", 1)]
    [InlineData("0.004", "0.008", "0", 2)]
    [InlineData("10000000.01", "0", "0", 1)]
    [InlineData("10", "0", "0", 10001)]
    public void Calculate_InvalidLine_ReturnsValidation(string price, string discount, string tax, int quantity)
    {
        Result<SaleTotals> result = SaleTotalsCalculator.Calculate(
            [new(quantity, Amount(price), Amount(discount), Amount(tax))]);

        Assert.Equal(ErrorCode.Validation, result.Error.Code);
    }

    [Fact]
    public void Calculate_NoLinesOrTooManyLines_ReturnsValidation()
    {
        SaleLineMoney[] tooMany = [.. Enumerable.Repeat(new SaleLineMoney(1, 1m, 0m, 0m), SaleTotalsCalculator.MaximumLines + 1)];

        Assert.Equal(ErrorCode.Validation, SaleTotalsCalculator.Calculate(null).Error.Code);
        Assert.Equal(ErrorCode.Validation, SaleTotalsCalculator.Calculate([]).Error.Code);
        Assert.Equal(ErrorCode.Validation, SaleTotalsCalculator.Calculate(tooMany).Error.Code);
    }

    [Fact]
    public void ResolveSourceLocation_NamedOpenEvent_UsesTheEventLocationAndIgnoresTheStatedOne()
    {
        var facts = new SaleEventFacts(EventStatus.InProgress, s_eventLocation);

        Result<Guid> result = SaleSourcePolicy.ResolveSourceLocation(s_eventId, facts, s_statedLocation, null);

        Assert.Equal(s_eventLocation, result.Value);
    }

    [Fact]
    public void ResolveSourceLocation_NoEvent_UsesTheStatedLocation()
    {
        Result<Guid> result = SaleSourcePolicy.ResolveSourceLocation(null, null, s_statedLocation, null);

        Assert.Equal(s_statedLocation, result.Value);
    }

    [Fact]
    public void ResolveSourceLocation_ClosedNamedEvent_ReturnsEventClosed()
    {
        var facts = new SaleEventFacts(EventStatus.Closed, s_eventLocation);

        Result<Guid> result = SaleSourcePolicy.ResolveSourceLocation(s_eventId, facts, s_statedLocation, null);

        Assert.Equal(ErrorCode.EventClosed, result.Error.Code);
    }

    [Fact]
    public void ResolveSourceLocation_StatedLocationOfAClosedEvent_ReturnsEventClosed()
    {
        Result<Guid> result = SaleSourcePolicy.ResolveSourceLocation(null, null, s_statedLocation, EventStatus.Closed);

        Assert.Equal(ErrorCode.EventClosed, result.Error.Code);
    }

    [Fact]
    public void ResolveSourceLocation_UnknownEventOrEventWithoutLocation_ReturnsNotFound()
    {
        Result<Guid> unknown = SaleSourcePolicy.ResolveSourceLocation(s_eventId, null, s_statedLocation, null);
        Result<Guid> noLocation = SaleSourcePolicy.ResolveSourceLocation(
            s_eventId,
            new SaleEventFacts(EventStatus.InProgress, null),
            s_statedLocation,
            null);

        Assert.Equal(ErrorCode.NotFound, unknown.Error.Code);
        Assert.Equal(ErrorCode.NotFound, noLocation.Error.Code);
    }

    [Fact]
    public void ResolveSourceLocation_NoEventAndNoLocation_ReturnsValidation()
    {
        Assert.Equal(ErrorCode.Validation, SaleSourcePolicy.ResolveSourceLocation(null, null, null, null).Error.Code);
        Assert.Equal(ErrorCode.Validation, SaleSourcePolicy.ResolveSourceLocation(null, null, Guid.Empty, null).Error.Code);
        Assert.Equal(ErrorCode.Validation, SaleSourcePolicy.ResolveSourceLocation(Guid.Empty, null, s_statedLocation, null).Error.Code);
    }

    [Fact]
    public void Validate_CompleteHeader_Succeeds()
    {
        Assert.True(SaleHeaderPolicy.Validate(new DateTimeOffset(2026, 6, 1, 0, 0, 0, TimeSpan.Zero), "Event", "ORDER-1").IsSuccess);
    }

    [Theory]
    [InlineData(false, "Event", null)]
    [InlineData(true, null, null)]
    [InlineData(true, "   ", null)]
    public void Validate_MissingDateOrChannel_ReturnsValidation(bool hasDate, string? channel, string? reference)
    {
        DateTimeOffset date = hasDate ? new DateTimeOffset(2026, 6, 1, 0, 0, 0, TimeSpan.Zero) : default;

        Assert.Equal(ErrorCode.Validation, SaleHeaderPolicy.Validate(date, channel, reference).Error.Code);
    }

    [Fact]
    public void Validate_OverlongChannelOrReference_ReturnsValidation()
    {
        DateTimeOffset date = new(2026, 6, 1, 0, 0, 0, TimeSpan.Zero);

        Assert.True(SaleHeaderPolicy.Validate(date, new string('c', SaleHeaderPolicy.MaximumChannelLength + 1), null).IsFailure);
        Assert.True(SaleHeaderPolicy.Validate(date, "Event", new string('r', SaleHeaderPolicy.MaximumExternalReferenceLength + 1)).IsFailure);
    }

    [Theory]
    [InlineData("Cash", PaymentMethod.Cash)]
    [InlineData(" card ", PaymentMethod.Card)]
    [InlineData("CARD", PaymentMethod.Card)]
    public void TryParse_ValidName_ReturnsTheMethod(string value, PaymentMethod expected)
    {
        Assert.True(PaymentMethodNames.TryParse(value, out PaymentMethod method));
        Assert.Equal(expected, method);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("0")]
    [InlineData("1")]
    [InlineData("Check")]
    [InlineData("4111111111111111")]
    [InlineData("Card 4111111111111111")]
    public void TryParse_AnythingElse_IsRefused(string? value)
    {
        Assert.False(PaymentMethodNames.TryParse(value, out _));
    }

    private static decimal Amount(string value) => decimal.Parse(value, CultureInfo.InvariantCulture);
}
