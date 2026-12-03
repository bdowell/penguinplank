using CsCheck;
using PenguinPlank.Application.Sales;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Sales;

namespace UnitTests.Sales;

/// <summary>
/// Property 40 (requirement 9.10): a sale line is accepted if and only if every amount is non-negative and the
/// discount does not exceed the line price (unit price times quantity). Property 41 (requirement 9.11): every sale
/// amount is rounded to the nearest cent by the single <see cref="SaleMoneyRounding"/> policy, and rounding twice
/// changes nothing. The pure policies are driven directly, and <see cref="RecordSaleUseCase"/> shows that a refused
/// line reaches no store call.
/// </summary>
public class SaleMoneyPropertyTests
{
    private const int Iterations = 1000;
    private const decimal HalfCent = 0.005m;

    // Whole cents from -5.00 to 100.00. A narrow range makes a discount equal to the line price (the boundary) common.
    private static readonly Gen<decimal> s_genCents = Gen.Int[-500, 10000].Select(cents => cents / 100m);

    private static readonly Gen<decimal> s_genAnyAmount = Gen.Frequency(
        (3, Gen.Long[-1_000_000_000L, 1_000_000_000L].Select(units => units / 1_000_000m)),
        (1, Gen.Int[-100_000, 100_000].Select(units => ((units * 10) + 5) / 1000m)),
        (1, Gen.Int[-100_000, 100_000].Select(units => units / 100m)));

    [Fact]
    public void Validate_AnyPriceDiscountTaxAndQuantity_AcceptsExactlyWhenNonNegativeAndDiscountWithinTheLinePrice()
    {
        Gen.Select(s_genCents, s_genCents, s_genCents, Gen.Int[-1, 5]).Sample(
            sample =>
            {
                (decimal unitPrice, decimal discount, decimal tax, int quantity) = sample;

                Result result = SaleLineValidationPolicy.Validate(unitPrice, discount, tax, quantity);

                bool expected = quantity > 0
                    && unitPrice >= 0m
                    && discount >= 0m
                    && tax >= 0m
                    && discount <= unitPrice * quantity;
                return result.IsSuccess == expected
                    && (expected || result.Error.Code == ErrorCode.Validation);
            },
            iter: Iterations);
    }

    [Fact]
    public void Validate_SingleUnitLine_AcceptsExactlyWhenTheDiscountDoesNotExceedTheUnitPrice()
    {
        Gen.Select(s_genCents, s_genCents, s_genCents).Sample(
            sample =>
            {
                (decimal unitPrice, decimal discount, decimal tax) = sample;

                bool accepted = SaleLineValidationPolicy.Validate(unitPrice, discount, tax, 1).IsSuccess;

                return accepted == (unitPrice >= 0m && discount >= 0m && tax >= 0m && discount <= unitPrice);
            },
            iter: Iterations);
    }

    [Fact]
    public void Calculate_AnyLines_AcceptsExactlyWhenEveryLineIsValid()
    {
        Gen.Select(s_genCents, s_genCents, s_genCents, Gen.Int[1, 5]).List[1, 5].Sample(
            specs =>
            {
                SaleLineMoney[] lines = [.. specs.Select(spec => new SaleLineMoney(spec.Item4, spec.Item1, spec.Item2, spec.Item3))];

                Result<SaleTotals> result = SaleTotalsCalculator.Calculate(lines);

                bool expected = lines.All(line =>
                    line.UnitPrice >= 0m && line.LineDiscount >= 0m && line.Tax >= 0m && line.LineDiscount <= line.UnitPrice * line.Quantity);
                return result.IsSuccess == expected
                    && (expected || result.Error.Code == ErrorCode.Validation);
            },
            iter: Iterations);
    }

    [Fact]
    public async Task RecordAsync_AnyLineWithNegativeOrInconsistentMoney_IsRefusedBeforeTheStoreAsync()
    {
        await Gen.Select(s_genCents, s_genCents, s_genCents, Gen.Int[1, 5]).SampleAsync(
            async sample =>
            {
                (decimal unitPrice, decimal discount, decimal tax, int quantity) = sample;
                var harness = new RecordSaleUseCaseTests.Harness();
                RecordSaleRequest request = new()
                {
                    SaleDate = new DateTimeOffset(2026, 6, 1, 0, 0, 0, TimeSpan.FromHours(-7)),
                    Channel = "Market",
                    LocationId = Guid.NewGuid(),
                    Lines =
                    [
                        new SaleLineRequest
                        {
                            VariantId = Guid.NewGuid(),
                            Quantity = quantity,
                            UnitPrice = unitPrice,
                            LineDiscount = discount,
                            Tax = tax,
                        },
                    ],
                };

                Result<Guid> result = await harness.RecordAsync("key-1", request);

                bool valid = unitPrice >= 0m && discount >= 0m && tax >= 0m && discount <= unitPrice * quantity;
                Assert.Equal(valid, result.IsSuccess);
                Assert.Equal(valid ? 1 : 0, harness.Store.Calls.Records);
                if (!valid)
                {
                    Assert.Equal(ErrorCode.Validation, result.Error.Code);
                }
            },
            iter: Iterations);
    }

    [Fact]
    public void RoundToCents_AnyAmount_YieldsAtMostTwoDecimalsWithinHalfACentOfTheInput()
    {
        s_genAnyAmount.Sample(
            amount =>
            {
                decimal rounded = SaleMoneyRounding.RoundToCents(amount);

                decimal difference = Math.Abs(rounded - amount);
                bool atMostTwoDecimals = rounded * 100m == decimal.Truncate(rounded * 100m);
                bool isMidpoint = Math.Abs(amount * 100m) % 1m == 0.5m;
                return atMostTwoDecimals
                    && difference <= HalfCent
                    && (isMidpoint || difference < HalfCent);
            },
            iter: Iterations);
    }

    [Fact]
    public void RoundToCents_AnyMidpoint_RoundsAwayFromZero()
    {
        Gen.Int[-100_000, 100_000].Sample(
            wholeCents =>
            {
                decimal midpoint = ((wholeCents * 10) + (wholeCents < 0 ? -5 : 5)) / 1000m;

                decimal rounded = SaleMoneyRounding.RoundToCents(midpoint);

                return Math.Abs(rounded) == Math.Abs(midpoint) + HalfCent;
            },
            iter: Iterations);
    }

    [Fact]
    public void RoundToCents_AnyAmountRoundedTwice_IsUnchanged()
    {
        s_genAnyAmount.Sample(
            amount =>
            {
                decimal once = SaleMoneyRounding.RoundToCents(amount);

                return SaleMoneyRounding.RoundToCents(once) == once;
            },
            iter: Iterations);
    }

    [Fact]
    public void Calculate_AnyLinesWithUnroundedAmounts_StoresEveryAmountRoundedToCents()
    {
        Gen.Select(Gen.Int[0, 1_000_000].Select(units => units / 10_000m), Gen.Int[0, 10_000].Select(units => units / 10_000m), Gen.Int[1, 5]).List[1, 4].Sample(
            specs =>
            {
                SaleLineMoney[] lines = [.. specs.Select(spec => new SaleLineMoney(spec.Item3, spec.Item1, 0m, spec.Item2))];

                Result<SaleTotals> result = SaleTotalsCalculator.Calculate(lines);

                if (result.IsFailure)
                {
                    return false;
                }

                SaleTotals totals = result.Value;
                return totals.Lines.All(line =>
                        IsWholeCents(line.UnitPrice) && IsWholeCents(line.LineDiscount) && IsWholeCents(line.Tax))
                    && IsWholeCents(totals.Subtotal)
                    && IsWholeCents(totals.TaxTotal)
                    && IsWholeCents(totals.GrandTotal)
                    && totals.GrandTotal == totals.Subtotal - totals.DiscountTotal + totals.TaxTotal
                    && totals.Lines.Zip(lines).All(pair =>
                        pair.First.UnitPrice == SaleMoneyRounding.RoundToCents(pair.Second.UnitPrice)
                        && pair.First.Tax == SaleMoneyRounding.RoundToCents(pair.Second.Tax));
            },
            iter: Iterations);
    }

    private static bool IsWholeCents(decimal amount) => amount * 100m == decimal.Truncate(amount * 100m);
}
