using CsCheck;
using PenguinPlank.Application.Sales;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Sales;

namespace UnitTests.Sales;

/// <summary>
/// Property 37 (requirement 9.2): the payment method of a Sale is Cash, Card or absent. Any other submitted value,
/// including one that resembles a card number or token, is refused without being stored or echoed. The stored
/// shape is the <see cref="PaymentMethod"/> enum, so the sale record has no field that could hold card details; the
/// database check constraint on <c>Sale.PaymentMethod</c> is asserted by <c>SalesSchemaTests</c>.
/// </summary>
public class PaymentMethodPropertyTests
{
    private const int Iterations = 1000;

    private static readonly Gen<string> s_genCardNumber = Gen.Select(
        Gen.Int[13, 19],
        Gen.Char['0', '9'].Array[19],
        (length, digits) => new string([.. digits.Take(length)]));

    private static readonly Gen<string> s_genCardToken = Gen.String[Gen.Char.AlphaNumeric, 8, 24].Select(text => "tok_" + text);

    private static readonly Gen<string> s_genCardDetail = Gen.Frequency(
        (1, s_genCardNumber),
        (1, s_genCardToken),
        (1, s_genCardNumber.Select(number => "Card " + number)));

    private static readonly Gen<string> s_genAllowedName = Gen.Select(
        Gen.OneOfConst(nameof(PaymentMethod.Cash), nameof(PaymentMethod.Card)),
        Gen.Bool.Array[4],
        Gen.Int[0, 3],
        Gen.Int[0, 3],
        (name, flips, leading, trailing) =>
            new string(' ', leading)
            + new string([.. name.Select((letter, index) => flips[index % flips.Length] ? char.ToUpperInvariant(letter) : char.ToLowerInvariant(letter))])
            + new string('\t', trailing));

    [Fact]
    public void TryParse_AnyNameOfTheEnumInAnyCaseWithPadding_ReturnsThatMethod()
    {
        s_genAllowedName.Sample(
            raw =>
            {
                bool parsed = PaymentMethodNames.TryParse(raw, out PaymentMethod method);

                return parsed
                    && string.Equals(method.ToString(), raw.Trim(), StringComparison.OrdinalIgnoreCase);
            },
            iter: Iterations);
    }

    [Fact]
    public void TryParse_AnyArbitraryText_AcceptsExactlyTheEnumNames()
    {
        Gen.Frequency((3, Gen.String), (1, s_genCardDetail), (1, s_genAllowedName)).Sample(
            raw =>
            {
                bool parsed = PaymentMethodNames.TryParse(raw, out PaymentMethod method);

                string trimmed = raw.Trim();
                bool isAllowedName = string.Equals(trimmed, "cash", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(trimmed, "card", StringComparison.OrdinalIgnoreCase);
                return parsed == isAllowedName
                    && (!parsed || Enum.IsDefined(method));
            },
            iter: Iterations);
    }

    [Fact]
    public void TryParse_AnyCardNumberOrToken_IsRefused()
    {
        s_genCardDetail.Sample(
            raw => !PaymentMethodNames.TryParse(raw, out _),
            iter: Iterations);
    }

    [Fact]
    public void PaymentMethod_StoredValues_AreExactlyCashAndCard()
    {
        Assert.Equal(["Card", "Cash"], Enum.GetNames<PaymentMethod>().Order());
    }

    [Fact]
    public async Task RecordAsync_AnySubmittedPaymentMethod_StoresCashCardOrNothingAndNeverEchoesTheValueAsync()
    {
        await Gen.Frequency((2, Gen.String), (2, s_genCardDetail), (2, s_genAllowedName), (1, Gen.Const(() => string.Empty))).SampleAsync(
            async raw =>
            {
                var harness = new RecordSaleUseCaseTests.Harness();
                RecordSaleRequest request = new()
                {
                    SaleDate = new DateTimeOffset(2026, 6, 1, 0, 0, 0, TimeSpan.FromHours(-7)),
                    Channel = "Market",
                    LocationId = Guid.NewGuid(),
                    PaymentMethod = raw,
                    Lines =
                    [
                        new SaleLineRequest
                        {
                            VariantId = Guid.NewGuid(),
                            Quantity = 1,
                            UnitPrice = 10m,
                            LineDiscount = 0m,
                            Tax = 0m,
                        },
                    ],
                };

                Result<Guid> result = await harness.RecordAsync("key-1", request);

                bool absent = string.IsNullOrWhiteSpace(raw);
                bool allowed = PaymentMethodNames.TryParse(raw, out PaymentMethod expected);
                if (absent || allowed)
                {
                    Assert.True(result.IsSuccess);
                    NewSaleRecord saved = Assert.Single(harness.Store.Recorded);
                    Assert.Equal(absent ? null : expected, saved.PaymentMethod);
                }
                else
                {
                    Assert.Equal(ErrorCode.Validation, result.Error.Code);
                    Assert.Empty(harness.Store.Recorded);
                    Assert.Equal(0, harness.Store.Calls.Records);
                    // A short attempted value can occur inside the fixed message by chance, so only a card-length value is checked.
                    if (raw.Length >= 8)
                    {
                        Assert.DoesNotContain(raw, result.Error.Message, StringComparison.Ordinal);
                    }
                }
            },
            iter: Iterations);
    }
}
