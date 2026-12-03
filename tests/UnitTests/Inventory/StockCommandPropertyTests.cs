using CsCheck;
using PenguinPlank.Application.Inventory;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Inventory;
namespace UnitTests.Inventory;

/// <summary>
/// Pure-rule properties behind the stock commands. Property 4 (requirements 2.1, 2.3, 10.3): a signed adjustment
/// is accepted only when non-zero with a reason, and replaying the ledger lines it produces changes the balance
/// by exactly that signed quantity. Property 5 (requirements 2.2, 8.2, 8.7): the two sides of a transfer sum to
/// zero. Property 11 (requirements 1.11, 1.12, 8.12): a piece can leave only the Location it is in. The
/// database-backed behavior of the same properties is in <c>StockLedgerIntegrationTests</c>.
/// </summary>
public class StockCommandPropertyTests
{
    private const int Iterations = 1000;

    [Fact]
    public void ValidateSignedAdjustment_AnyNonZeroQuantityWithReason_Succeeds()
    {
        Gen.Select(Gen.Int[int.MinValue + 1, int.MaxValue].Where(quantity => quantity != 0), Gen.String[Gen.Char.AlphaNumeric, 1, 40]).Sample(
            sample => StockCommandValidator.ValidateSignedAdjustment(Guid.NewGuid(), sample.Item1, sample.Item2).IsSuccess,
            iter: Iterations);
    }

    [Fact]
    public void ValidateSignedAdjustment_AnyQuantityWithBlankReason_RejectsWithValidation()
    {
        Gen.Select(Gen.Int, Gen.String[Gen.Char[" \t\r\n"], 0, 12].Select(blank => (string?)blank)).Sample(
            sample =>
            {
                Result result = StockCommandValidator.ValidateSignedAdjustment(Guid.NewGuid(), sample.Item1, sample.Item2);
                return result.IsFailure && result.Error.Code == ErrorCode.Validation;
            },
            iter: Iterations);
    }

    [Fact]
    public void Replay_AdjustmentBalanceAndSignedLine_ChangesBalanceByExactlyTheSignedQuantity()
    {
        Gen.Select(Gen.Int[0, 100000], Gen.Int[-100000, 100000]).Sample(
            sample =>
            {
                SignedMovementLine[] history = [new(MovementType.Receipt, sample.Item1)];
                SignedMovementLine[] withAdjustment = [.. history, new SignedMovementLine(MovementType.Correction, sample.Item2)];
                return BalanceProjectionPolicy.Replay(withAdjustment) - BalanceProjectionPolicy.Replay(history) == sample.Item2;
            },
            iter: Iterations);
    }

    [Fact]
    public void Replay_TransferSourceAndDestinationLines_SumToZero()
    {
        Gen.Int[1, 100000].Sample(
            quantity =>
            {
                SignedMovementLine[] lines =
                [
                    new(MovementType.Transfer, -quantity),
                    new(MovementType.Transfer, quantity),
                ];
                return BalanceProjectionPolicy.Replay(lines) == 0;
            },
            iter: Iterations);
    }

    [Fact]
    public void Calculate_TransferEntriesBothSides_NetToZero()
    {
        Gen.Int[1, 100000].List[1, 10].Sample(
            quantities =>
            {
                IEnumerable<LocationMovementEntry> entries = quantities.SelectMany(quantity => new[]
                {
                    new LocationMovementEntry(MovementType.Transfer, IsIncoming: false, quantity),
                    new LocationMovementEntry(MovementType.Transfer, IsIncoming: true, quantity),
                });
                SignedMovementTotals totals = LocationMovementTotalsCalculator.Calculate(entries);
                return totals.Net == 0 && totals.TransfersIn == -totals.TransfersOut;
            },
            iter: Iterations);
    }

    [Fact]
    public void ValidateSourceMatchesCurrentLocation_PieceAtSource_Succeeds()
    {
        Gen.Guid.Sample(
            locationId => PieceLocationPolicy.ValidateSourceMatchesCurrentLocation(locationId, locationId).IsSuccess,
            iter: Iterations);
    }

    [Fact]
    public void ValidateSourceMatchesCurrentLocation_PieceElsewhereOrUnplaced_RejectsAsUnavailable()
    {
        Gen.Select(Gen.Guid, Gen.Guid, Gen.Bool).Where(sample => sample.Item1 != sample.Item2).Sample(
            sample =>
            {
                Guid? pieceLocation = sample.Item3 ? sample.Item1 : null;
                Result result = PieceLocationPolicy.ValidateSourceMatchesCurrentLocation(pieceLocation, sample.Item2);
                return result.IsFailure && result.Error.Code == ErrorCode.SerializedPieceUnavailable;
            },
            iter: Iterations);
    }
}
