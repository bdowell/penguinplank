using CsCheck;
using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.Inventory;
using PenguinPlank.Application.Sales;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Inventory;
using PenguinPlank.Domain.Sales;

namespace UnitTests.Sales;

/// <summary>
/// Property 43 (requirement 10.2): over any sequence of returns against one sale line, a return is accepted if and
/// only if the running returned total stays within the quantity sold, and a refused return changes nothing.
/// Property 44 (requirements 10.4, 10.5): Restock raises exactly the selected Location, Quarantine raises only the
/// Quarantine Location (so Available_Stock is unchanged), and Scrap raises no balance anywhere. Property 45
/// (requirement 10.6, use case side): only a Restock return ends a piece's Sold disposition. All drive
/// <see cref="RecordReturnUseCase"/> over the fakes of <see cref="RecordReturnUseCaseTests"/>.
/// </summary>
public class SaleReturnPropertyTests
{
    private const int Iterations = 1000;
    private const string Key = "key-1";
    private static readonly ActorContext s_staff = new(Guid.NewGuid(), Role.Staff);
    private static readonly Guid s_saleId = Guid.NewGuid();
    private static readonly Guid s_saleLineId = Guid.NewGuid();
    private static readonly Guid s_variantId = Guid.NewGuid();
    private static readonly Guid s_pieceId = Guid.NewGuid();
    private static readonly Guid s_eventLocation = Guid.NewGuid();

    [Fact]
    public void ValidateWithinSoldQuantity_AnyQuantities_AcceptsExactlyWhenThePositiveRequestFitsTheRemainder()
    {
        Gen.Select(Gen.Int[-3, 12], Gen.Int[0, 12], Gen.Int[0, 12]).Sample(
            sample =>
            {
                (int requested, int alreadyReturned, int sold) = sample;

                Result result = ReturnQuantityPolicy.ValidateWithinSoldQuantity(requested, alreadyReturned, sold);

                if (requested <= 0)
                {
                    return result.IsFailure && result.Error.Code == ErrorCode.Validation;
                }

                bool fits = alreadyReturned + requested <= sold;
                return result.IsSuccess == fits
                    && (fits || result.Error.Code == ErrorCode.ReturnExceedsSoldQuantity);
            },
            iter: Iterations);
    }

    [Fact]
    public async Task RecordAsync_AnySequenceOfReturns_AcceptsExactlyWhileTheRunningTotalFitsTheSoldQuantityAsync()
    {
        await Gen.Select(Gen.Int[1, 10], Gen.Int[1, 6].List[1, 8], Gen.Int[0, 4]).SampleAsync(
            async sample =>
            {
                (int sold, List<int> quantities, int alreadyReturned) = sample;
                int returned = Math.Min(alreadyReturned, sold);
                var harness = new RecordReturnUseCaseTests.Harness();
                Guid workshop = harness.Store.Locations.Keys.Single();

                for (int index = 0; index < quantities.Count; index++)
                {
                    int quantity = quantities[index];
                    harness.Store.Line = new ReturnLineFacts(s_saleLineId, s_variantId, null, sold, returned, null);
                    int savedBefore = harness.Store.Saved.Count;
                    int returnsBefore = harness.Stock.Returns.Count;

                    Result<Guid> result = await harness.RecordAsync(Key + index, Request("Restock", quantity, workshop));

                    if (returned + quantity <= sold)
                    {
                        Assert.True(result.IsSuccess);
                        Assert.Equal(savedBefore + 1, harness.Store.Saved.Count);
                        Assert.Equal(returnsBefore + 1, harness.Stock.Returns.Count);
                        returned += quantity;
                    }
                    else
                    {
                        Assert.Equal(ErrorCode.ReturnExceedsSoldQuantity, result.Error.Code);
                        Assert.Equal(savedBefore, harness.Store.Saved.Count);
                        Assert.Equal(returnsBefore, harness.Stock.Returns.Count);
                    }

                    Assert.InRange(returned, 0, sold);
                }

                Assert.Equal(returned - Math.Min(alreadyReturned, sold), harness.Store.Saved.Sum(saved => saved.Quantity));
            },
            iter: Iterations);
    }

    [Fact]
    public async Task RecordAsync_AnyDisposition_RaisesExactlyTheBalancesThatDispositionAllowsAsync()
    {
        await Gen.Select(Gen.Enum<ReturnDisposition>(), Gen.Int[1, 8], Gen.Bool, Gen.Int[0, 12], Gen.Int[0, 12], Gen.Int[0, 12]).SampleAsync(
            async sample =>
            {
                (ReturnDisposition disposition, int quantity, bool toEventLocation, int workshopStart, int eventStart, int quarantineStart) = sample;
                var harness = new RecordReturnUseCaseTests.Harness();
                Guid workshop = harness.Store.Locations.Keys.Single();
                Guid quarantine = harness.Store.QuarantineLocationId!.Value;
                harness.Store.Locations[s_eventLocation] = new ReturnLocationFacts(LocationType.Event);
                harness.Store.Line = new ReturnLineFacts(s_saleLineId, s_variantId, null, 8, 0, null);
                var balances = new Dictionary<Guid, int>
                {
                    [workshop] = workshopStart,
                    [s_eventLocation] = eventStart,
                    [quarantine] = quarantineStart,
                };
                Guid selected = toEventLocation ? s_eventLocation : workshop;
                RecordReturnRequest request = disposition switch
                {
                    ReturnDisposition.Restock => Request("Restock", quantity, selected),
                    ReturnDisposition.Quarantine => Request("Quarantine", quantity, null),
                    _ => Request("Scrap", quantity, null, "Cracked beyond repair"),
                };

                Result<Guid> result = await harness.RecordAsync(Key, request);

                Assert.True(result.IsSuccess);
                foreach (ReturnMovementRequest movement in harness.Stock.Returns)
                {
                    foreach (StockLineRequest line in movement.Lines)
                    {
                        balances[movement.DestinationLocationId] += line.Quantity;
                    }
                }

                int availableBefore = AvailableStockPolicy.CalculateAvailable(workshopStart, 0);
                int availableAfter = AvailableStockPolicy.CalculateAvailable(balances[workshop], 0);
                NewSaleReturnRecord saved = Assert.Single(harness.Store.Saved);
                Assert.Equal(quantity, saved.Quantity);
                Assert.Equal(disposition, saved.Disposition);
                switch (disposition)
                {
                    case ReturnDisposition.Restock:
                        Assert.Equal(selected, Assert.Single(harness.Stock.Returns).DestinationLocationId);
                        Assert.Equal(toEventLocation ? workshopStart : workshopStart + quantity, balances[workshop]);
                        Assert.Equal(toEventLocation ? eventStart + quantity : eventStart, balances[s_eventLocation]);
                        Assert.Equal(quarantineStart, balances[quarantine]);
                        Assert.NotNull(saved.CompensatingMovementId);
                        break;
                    case ReturnDisposition.Quarantine:
                        Assert.Equal(quarantine, Assert.Single(harness.Stock.Returns).DestinationLocationId);
                        Assert.Equal(quarantineStart + quantity, balances[quarantine]);
                        Assert.Equal(workshopStart, balances[workshop]);
                        Assert.Equal(eventStart, balances[s_eventLocation]);
                        Assert.Equal(availableBefore, availableAfter);
                        Assert.NotNull(saved.CompensatingMovementId);
                        break;
                    default:
                        Assert.Empty(harness.Stock.Returns);
                        Assert.Equal(workshopStart, balances[workshop]);
                        Assert.Equal(eventStart, balances[s_eventLocation]);
                        Assert.Equal(quarantineStart, balances[quarantine]);
                        Assert.Null(saved.CompensatingMovementId);
                        Assert.Equal("Cracked beyond repair", saved.Reason);
                        break;
                }
            },
            iter: Iterations);
    }

    [Fact]
    public async Task RecordAsync_AnyReturnOfASoldPiece_EndsTheSoldDispositionOnlyForARestockAsync()
    {
        await Gen.Enum<ReturnDisposition>().SampleAsync(
            async disposition =>
            {
                var harness = new RecordReturnUseCaseTests.Harness();
                Guid workshop = harness.Store.Locations.Keys.Single();
                harness.Store.Line = new ReturnLineFacts(s_saleLineId, s_variantId, s_pieceId, 1, 0, SaleDisposition.Sold);
                RecordReturnRequest request = disposition switch
                {
                    ReturnDisposition.Restock => Request("Restock", 1, workshop),
                    ReturnDisposition.Quarantine => Request("Quarantine", 1, null),
                    _ => Request("Scrap", 1, null, "Water damage"),
                };

                Result<Guid> result = await harness.RecordAsync(Key, request);

                Assert.True(result.IsSuccess);
                if (disposition == ReturnDisposition.Restock)
                {
                    Assert.Equal(s_pieceId, Assert.Single(harness.Store.EndedPieces));
                }
                else
                {
                    Assert.Empty(harness.Store.EndedPieces);
                }
            },
            iter: Iterations);
    }

    [Fact]
    public void ValidateSelection_AnyDispositionAndLocation_AcceptsExactlyTheCombinationsTheDispositionAllows()
    {
        Gen.Select(Gen.Enum<ReturnDisposition>(), Gen.Bool, Gen.Bool).Sample(
            sample =>
            {
                (ReturnDisposition disposition, bool hasLocation, bool hasReason) = sample;
                Guid? location = hasLocation ? Guid.NewGuid() : null;
                string? reason = hasReason ? "Damaged" : null;

                Result result = ReturnRequestPolicy.ValidateSelection(disposition, location, reason);

                bool expected = disposition switch
                {
                    ReturnDisposition.Restock => hasLocation,
                    ReturnDisposition.Quarantine => !hasLocation,
                    _ => !hasLocation && hasReason,
                };
                return result.IsSuccess == expected;
            },
            iter: Iterations);
    }

    private static RecordReturnRequest Request(string disposition, int quantity, Guid? locationId, string? reason = null) =>
        new()
        {
            SaleId = s_saleId,
            SaleLineId = s_saleLineId,
            Quantity = quantity,
            RefundAmount = 0m,
            Disposition = disposition,
            LocationId = locationId,
            Reason = reason,
        };
}
