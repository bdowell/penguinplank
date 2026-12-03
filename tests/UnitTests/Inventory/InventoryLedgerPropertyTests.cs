using CsCheck;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Inventory;

namespace UnitTests.Inventory;

/// <summary>
/// Property 1 (requirement 1.3): a movement line quantity must be a positive whole number.
/// Property 2 (requirements 1.9, 12.1, 12.2, 12.12): replaying the ledger lines equals the projected balance.
/// </summary>
public class InventoryLedgerPropertyTests
{
    private const int Iterations = 1000;

    private static readonly Gen<MovementType> s_genMovementType = Gen.Enum<MovementType>();

    private static readonly Gen<SignedMovementLine> s_genLine =
        Gen.Select(s_genMovementType, Gen.Int[-1000, 1000], (type, quantity) => new SignedMovementLine(type, quantity));

    [Fact]
    public void ValidateWholePositive_AnyPositiveInt_Succeeds()
    {
        Gen.Int[1, int.MaxValue].Sample(
            quantity => MovementQuantityPolicy.ValidateWholePositive(quantity).IsSuccess,
            iter: Iterations);
    }

    [Fact]
    public void ValidateWholePositive_AnyZeroOrNegativeInt_RejectsWithValidation()
    {
        Gen.Int[int.MinValue, 0].Sample(
            quantity =>
            {
                Result result = MovementQuantityPolicy.ValidateWholePositive(quantity);
                return result.IsFailure && result.Error.Code == ErrorCode.Validation;
            },
            iter: Iterations);
    }

    [Fact]
    public void ValidateWholePositive_DecimalWithFraction_Rejects()
    {
        Gen.Select(Gen.Int[0, 100000], Gen.Int[1, 99], (whole, hundredths) => whole + (hundredths / 100m)).Sample(
            quantity => MovementQuantityPolicy.ValidateWholePositive(quantity).IsFailure,
            iter: Iterations);
    }

    [Fact]
    public void ValidateWholePositive_DecimalWholeAndPositive_Succeeds()
    {
        Gen.Int[1, int.MaxValue].Select(value => (decimal)value).Sample(
            quantity => MovementQuantityPolicy.ValidateWholePositive(quantity).IsSuccess,
            iter: Iterations);
    }

    [Fact]
    public void ValidateWholePositive_DecimalBeyondIntRange_Rejects()
    {
        Gen.Long[(long)int.MaxValue + 1, long.MaxValue].Select(value => (decimal)value).Sample(
            quantity => MovementQuantityPolicy.ValidateWholePositive(quantity).IsFailure,
            iter: Iterations);
    }

    [Fact]
    public void Replay_AnyLines_EqualsSignedSum()
    {
        s_genLine.List[0, 40].Sample(
            lines => BalanceProjectionPolicy.Replay(lines) == lines.Sum(line => line.SignedQuantity),
            iter: Iterations);
    }

    [Fact]
    public void Replay_ConcatenatedHistories_EqualsSumOfReplays()
    {
        Gen.Select(s_genLine.List[0, 20], s_genLine.List[0, 20]).Sample(
            pair =>
            {
                int whole = BalanceProjectionPolicy.Replay(pair.Item1.Concat(pair.Item2));
                return whole == BalanceProjectionPolicy.Replay(pair.Item1) + BalanceProjectionPolicy.Replay(pair.Item2);
            },
            iter: Iterations);
    }

    [Fact]
    public void Replay_OrderOfLines_DoesNotChangeBalance()
    {
        s_genLine.List[0, 30].Sample(
            lines =>
            {
                List<SignedMovementLine> reversed = [.. lines];
                reversed.Reverse();
                return BalanceProjectionPolicy.Replay(lines) == BalanceProjectionPolicy.Replay(reversed);
            },
            iter: Iterations);
    }

    [Fact]
    public void Replay_ReversalLinesAppended_RestoreOriginalBalance()
    {
        s_genLine.List[0, 30].Sample(
            lines =>
            {
                IEnumerable<SignedMovementLine> reversals = lines.Select(line => line with { SignedQuantity = -line.SignedQuantity });
                return BalanceProjectionPolicy.Replay(lines.Concat(reversals)) == 0;
            },
            iter: Iterations);
    }
}
