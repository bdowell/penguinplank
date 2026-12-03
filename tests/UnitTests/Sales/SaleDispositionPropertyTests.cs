using CsCheck;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Sales;

namespace UnitTests.Sales;

/// <summary>
/// Property 39 (requirement 9.6): over any sequence of sale attempts naming one serialized piece, at most one
/// succeeds and every other attempt is refused with <see cref="ErrorCode.SerializedPieceUnavailable"/>.
/// Property 45 (requirement 10.6): a piece that is returned with disposition Restock can be sold again, while a
/// Quarantine return keeps it Sold. The state machine below applies the same policies that
/// <c>RecordSaleUseCase</c> and <c>RecordReturnUseCase</c> consult; the relational guard (one active Sold row per piece)
/// is covered by <c>SalesSchemaTests</c> and <c>RecordSaleUseCaseIntegrationTests</c>.
/// </summary>
public class SaleDispositionPropertyTests
{
    private const int Iterations = 1000;

    private static readonly Gen<SaleDisposition> s_genDisposition = Gen.Enum<SaleDisposition>();

    [Fact]
    public void ValidateCanSell_AnyDisposition_RefusesExactlyASoldPiece()
    {
        s_genDisposition.Sample(
            disposition =>
            {
                Result result = SaleDispositionPolicy.ValidateCanSell(disposition);

                return disposition == SaleDisposition.Sold
                    ? result.IsFailure && result.Error.Code == ErrorCode.SerializedPieceUnavailable
                    : result.IsSuccess;
            },
            iter: Iterations);
    }

    [Fact]
    public void ValidateSingleActiveSold_AnyListOfDispositions_RefusesExactlyMoreThanOneSold()
    {
        s_genDisposition.List[0, 8].Sample(
            dispositions =>
            {
                Result result = SaleDispositionPolicy.ValidateSingleActiveSold(dispositions);

                int soldCount = dispositions.Count(disposition => disposition == SaleDisposition.Sold);
                return soldCount > 1
                    ? result.IsFailure && result.Error.Code == ErrorCode.SerializedPieceUnavailable
                    : result.IsSuccess;
            },
            iter: Iterations);
    }

    [Fact]
    public void ValidateCanSell_AnySequenceOfSaleAttemptsWithoutAReturn_AcceptsOnlyTheFirst()
    {
        Gen.Int[1, 12].Sample(
            attempts =>
            {
                SaleDisposition current = SaleDisposition.None;
                var outcomes = new List<Result>();
                for (int attempt = 0; attempt < attempts; attempt++)
                {
                    Result outcome = SaleDispositionPolicy.ValidateCanSell(current);
                    outcomes.Add(outcome);
                    if (outcome.IsSuccess)
                    {
                        current = SaleDisposition.Sold;
                    }
                }

                return outcomes.Count(outcome => outcome.IsSuccess) == 1
                    && outcomes[0].IsSuccess
                    && outcomes.Skip(1).All(outcome => outcome.IsFailure && outcome.Error.Code == ErrorCode.SerializedPieceUnavailable);
            },
            iter: Iterations);
    }

    [Fact]
    public void ValidateCanSell_AnySequenceOfSalesAndReturns_NeverHoldsTwoActiveSoldDispositions()
    {
        Gen.Enum<PieceAction>().List[1, 20].Sample(
            actions =>
            {
                SaleDisposition current = SaleDisposition.None;
                int activeSold = 0;
                foreach (PieceAction action in actions)
                {
                    switch (action)
                    {
                        case PieceAction.Sell:
                            bool canSell = SaleDispositionPolicy.ValidateCanSell(current).IsSuccess;
                            if (canSell != (current != SaleDisposition.Sold))
                            {
                                return false;
                            }

                            if (canSell)
                            {
                                current = SaleDisposition.Sold;
                                activeSold++;
                            }

                            break;
                        case PieceAction.ReturnRestock:
                            // A Restock return ends the Sold disposition, but only for a piece that is currently Sold.
                            if (ReturnRequestPolicy.ValidatePieceIsSold(current).IsSuccess)
                            {
                                current = SaleDisposition.None;
                                activeSold--;
                            }

                            break;
                        case PieceAction.ReturnQuarantine:
                            // A Quarantine return moves the piece but leaves it Sold, so it cannot be sold again.
                            break;
                    }

                    if (activeSold is < 0 or > 1
                        || SaleDispositionPolicy.ValidateSingleActiveSold(Enumerable.Repeat(SaleDisposition.Sold, activeSold)).IsFailure)
                    {
                        return false;
                    }
                }

                return true;
            },
            iter: Iterations);
    }

    [Fact]
    public void ValidateCanSell_AnySoldPieceAfterARestockReturn_CanBeSoldAgain()
    {
        Gen.Int[1, 6].Sample(
            cycles =>
            {
                SaleDisposition current = SaleDisposition.None;
                for (int cycle = 0; cycle < cycles; cycle++)
                {
                    if (SaleDispositionPolicy.ValidateCanSell(current).IsFailure)
                    {
                        return false;
                    }

                    current = SaleDisposition.Sold;
                    if (SaleDispositionPolicy.ValidateCanSell(current).IsSuccess
                        || ReturnRequestPolicy.ValidatePieceIsSold(current).IsFailure)
                    {
                        return false;
                    }

                    // Restock: the use case ends the Sold disposition before it records the return movement.
                    current = SaleDisposition.None;
                }

                return SaleDispositionPolicy.ValidateCanSell(current).IsSuccess;
            },
            iter: Iterations);
    }

    [Fact]
    public void ValidatePieceIsSold_AnyDisposition_AcceptsExactlyASoldPiece()
    {
        s_genDisposition.Sample(
            disposition => ReturnRequestPolicy.ValidatePieceIsSold(disposition).IsSuccess == (disposition == SaleDisposition.Sold),
            iter: Iterations);
    }

    private enum PieceAction
    {
        Sell,
        ReturnRestock,
        ReturnQuarantine,
    }
}
