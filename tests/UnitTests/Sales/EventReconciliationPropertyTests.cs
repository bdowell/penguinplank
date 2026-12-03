using CsCheck;
using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.Inventory;
using PenguinPlank.Application.Sales;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Inventory;
using PenguinPlank.Domain.Markets;
using PenguinPlank.Domain.Sales;
namespace UnitTests.Sales;
/// <summary>
/// Property 48 (requirement 12.5): an approved variance resolution records a Correction equal to the variance, so the
/// ledger afterwards agrees with the count. Property 49 (requirements 12.3, 12.4): an Event cannot close while any
/// variant has a nonzero variance without a resolution. Property 50 (requirements 12.7, 12.8, 12.9): the closure
/// record carries the values that gated the close and the close writes no stock. Property 51 (requirement 12.10): a
/// closed Event rejects every new sale against its Location. The use cases run over the fakes of
/// <see cref="EventReconciliationUseCaseTests"/> and <see cref="RecordSaleUseCaseTests"/>.
/// </summary>
public class EventReconciliationPropertyTests
{
    private const int Iterations = 1000;
    private static readonly ActorContext s_owner = new(Guid.NewGuid(), Role.Owner);
    private static readonly ActorContext s_staff = new(Guid.NewGuid(), Role.Staff);
    private static readonly DateTimeOffset s_saleDate = new(2026, 6, 1, 0, 0, 0, TimeSpan.FromHours(-7));
    private static readonly Gen<VariantSpec> s_genVariantSpec = Gen.Select(
        Gen.Int[0, 6],
        Gen.Int[25, 60],
        Gen.Int[-10, 0],
        Gen.Int[-10, 0],
        Gen.Int[1, 5],
        (kind, transfersIn, sales, transfersOut, delta) => new VariantSpec(kind, transfersIn, sales, transfersOut, delta));
    private static readonly Gen<VariantSpec> s_genPassingVariantSpec = s_genVariantSpec.Where(spec => spec.CanClose);

    [Fact]
    public async Task ResolveAsync_AnyNonzeroVariance_RecordsACorrectionEqualToTheVarianceThatLeavesTheLedgerAtTheCountAsync()
    {
        await Gen.Select(
            Gen.Int[25, 60],
            Gen.Int[-10, 0],
            Gen.Int[-10, 0],
            Gen.Int[-5, 5],
            Gen.Int[0, 100]).Where(sample => sample.Item5 != sample.Item1 + sample.Item2 + sample.Item3 + sample.Item4).SampleAsync(
            async sample =>
            {
                (int transfersIn, int sales, int transfersOut, int corrections, int counted) = sample;
                var variantId = Guid.NewGuid();
                var totals = new SignedMovementTotals(0, transfersIn, 0, sales, transfersOut, 0, 0, corrections);
                int expected = totals.Net;
                var harness = new EventReconciliationUseCaseTests.Harness();
                harness.Store.Facts = EventReconciliationUseCaseTests.Facts(
                    EventReconciliationUseCaseTests.Variant(
                        variantId,
                        transfersIn: transfersIn,
                        sales: sales,
                        transfersOut: transfersOut,
                        corrections: corrections,
                        counted: counted));
                Result<Guid> result = await harness.ResolveAsync("key", variantId, "counted at the market", s_owner);
                Assert.True(result.IsSuccess);
                CorrectionRequest correction = Assert.Single(harness.Stock.Corrections);
                Assert.Equal(counted - expected, correction.SignedQuantity);
                VarianceResolutionRecord saved = Assert.Single(harness.Store.Resolutions);
                Assert.Equal(correction.SignedQuantity, saved.Variance);
                // Once the correction is in the ledger, the expected quantity equals the count and the variance
                // approved by the Owner is the resolved variance.
                SignedMovementTotals afterCorrection = totals with { Corrections = totals.Corrections + correction.SignedQuantity };
                EventReconciliationLineEvaluation after = EventReconciliationLineEvaluator.Evaluate(0, afterCorrection, counted, saved.Variance);
                Assert.Equal(counted, after.ExpectedEndingQuantity);
                Assert.True(after.IsResolved);
                Assert.Equal(saved.Variance, after.Variance);
            },
            iter: Iterations);
    }

    [Fact]
    public async Task ResolveAsync_CountEqualToExpected_RecordsNoCorrectionAsync()
    {
        await Gen.Select(Gen.Int[25, 60], Gen.Int[-10, 0]).SampleAsync(
            async sample =>
            {
                (int transfersIn, int sales) = sample;
                var variantId = Guid.NewGuid();
                var harness = new EventReconciliationUseCaseTests.Harness();
                harness.Store.Facts = EventReconciliationUseCaseTests.Facts(
                    EventReconciliationUseCaseTests.Variant(variantId, transfersIn: transfersIn, sales: sales, counted: transfersIn + sales));
                Result<Guid> result = await harness.ResolveAsync("key", variantId, "reason", s_owner);
                Assert.True(result.IsFailure);
                Assert.Empty(harness.Stock.Corrections);
                Assert.Empty(harness.Store.Resolutions);
            },
            iter: Iterations);
    }

    [Fact]
    public void ValidateCloseAllowed_AnyVariantMap_FailsExactlyWhenANonzeroVarianceHasNoResolution()
    {
        Gen.Select(Gen.Int[-5, 5], Gen.Bool).List[0, 8].Sample(
            variants =>
            {
                Dictionary<Guid, (int Variance, bool HasResolution)> perVariant = variants.ToDictionary(
                    variant => Guid.NewGuid(),
                    variant => (variant.Item1, variant.Item2));
                bool hasUnresolved = variants.Any(variant => variant.Item1 != 0 && !variant.Item2);
                Result result = EventReconciliationPolicy.ValidateCloseAllowed(perVariant);
                return hasUnresolved
                    ? result.IsFailure && result.Error.Code == ErrorCode.VarianceUnresolved
                    : result.IsSuccess;
            },
            iter: Iterations);
    }

    [Fact]
    public async Task CloseAsync_AnyVariantMix_ClosesExactlyWhenEveryVariantIsCountedAndZeroOrResolvedAsync()
    {
        await s_genVariantSpec.List[0, 6].SampleAsync(
            async specs =>
            {
                var harness = new EventReconciliationUseCaseTests.Harness();
                harness.Store.Facts = EventReconciliationUseCaseTests.Facts([.. specs.Select(spec => spec.Build(Guid.NewGuid()))]);
                Result<Guid> result = await harness.CloseAsync("key", s_owner);
                if (specs.All(spec => spec.CanClose))
                {
                    Assert.True(result.IsSuccess);
                    Assert.Single(harness.Store.Closures);
                }
                else
                {
                    Assert.Equal(ErrorCode.VarianceUnresolved, result.Error.Code);
                    Assert.Empty(harness.Store.Closures);
                    Assert.Equal(1, harness.Runner.RolledBack);
                }
            },
            iter: Iterations);
    }

    [Fact]
    public async Task CloseAsync_AnyClosableMix_RecordsTheGatingValuesAndWritesNoStockAsync()
    {
        await s_genPassingVariantSpec.List[0, 6].SampleAsync(
            async specs =>
            {
                Guid[] variantIds = [.. specs.Select(_ => Guid.NewGuid())];
                VariantReconciliationFacts[] variants = [.. specs.Select((spec, index) => spec.Build(variantIds[index]))];
                var harness = new EventReconciliationUseCaseTests.Harness();
                harness.Store.Facts = EventReconciliationUseCaseTests.Facts(variants);
                Result<Guid> result = await harness.CloseAsync("key", s_owner);
                Assert.True(result.IsSuccess);
                (EventClosureRecord closure, _) = Assert.Single(harness.Store.Closures);
                Assert.Equal(variants.Length, closure.Lines.Count);
                foreach (VariantReconciliationFacts variant in variants)
                {
                    ReconciliationLineSnapshot line = closure.Lines.Single(candidate => candidate.VariantId == variant.VariantId);
                    EventReconciliationLineEvaluation gate = EventReconciliationLineEvaluator.Evaluate(
                        variant.OpeningQuantity,
                        variant.Totals,
                        variant.CountedQuantity,
                        variant.ResolutionReason is null ? null : variant.ApprovedVariance);
                    Assert.Equal(variant.Totals, line.Totals);
                    Assert.Equal(variant.Totals.Net, line.ExpectedEndingQuantity);
                    Assert.Equal(gate.ExpectedEndingQuantity, line.ExpectedEndingQuantity);
                    Assert.Equal(variant.CountedQuantity, line.CountedQuantity);
                    Assert.Equal(gate.Variance, line.Variance);
                }

                // Closing neither invents nor discards stock: the recorded expected quantities add up to the ledger
                // net, and the use case wrote no correction or resolution.
                Assert.Equal(variants.Sum(variant => variant.Totals.Net), closure.Lines.Sum(line => line.ExpectedEndingQuantity));
                Assert.Empty(harness.Stock.Corrections);
                Assert.Empty(harness.Store.Resolutions);
                Assert.Empty(harness.Store.Counts);
            },
            iter: Iterations);
    }

    [Fact]
    public async Task CloseAsync_StaffWithAnyNonzeroVariance_IsForbiddenAndStoresNothingAsync()
    {
        await s_genVariantSpec.List[1, 6].Where(specs => specs.Any(spec => spec.HasNonzeroVariance)).SampleAsync(
            async specs =>
            {
                var harness = new EventReconciliationUseCaseTests.Harness();
                harness.Store.Facts = EventReconciliationUseCaseTests.Facts([.. specs.Select(spec => spec.Build(Guid.NewGuid()))]);
                Result<Guid> result = await harness.CloseAsync("key", s_staff);
                Assert.Equal(ErrorCode.Forbidden, result.Error.Code);
                Assert.Empty(harness.Store.Closures);
            },
            iter: Iterations);
    }

    [Fact]
    public async Task RecordAsync_AnySaleAgainstAClosedEvent_IsRejectedWithEventClosedAndNothingIsWrittenAsync()
    {
        await Gen.Select(Gen.Int[1, 20], Gen.Int[1, 10000], Gen.Bool).SampleAsync(
            async sample =>
            {
                (int quantity, int cents, bool namesTheEvent) = sample;
                var eventId = Guid.NewGuid();
                var eventLocationId = Guid.NewGuid();
                var harness = new RecordSaleUseCaseTests.Harness();
                RecordSaleRequest request;
                if (namesTheEvent)
                {
                    harness.Store.EventFacts = new SaleEventFacts(EventStatus.Closed, eventLocationId);
                    request = Sale(quantity, cents, eventId, null);
                }
                else
                {
                    harness.Store.StatedLocationEventStatus = EventStatus.Closed;
                    request = Sale(quantity, cents, null, eventLocationId);
                }

                Result<Guid> result = await harness.RecordAsync("key", request);
                Assert.Equal(ErrorCode.EventClosed, result.Error.Code);
                Assert.Empty(harness.Store.Recorded);
                Assert.Equal(0, harness.Store.Calls.Records);
                Assert.Equal(0, harness.Runner.Committed);
            },
            iter: Iterations);
    }

    [Fact]
    public async Task RecordAsync_AnySaleAgainstAnEventThatIsNotClosed_IsAcceptedAsync()
    {
        Gen<EventStatus> notClosed = Gen.Enum<EventStatus>().Where(status => status != EventStatus.Closed);
        await Gen.Select(Gen.Int[1, 20], Gen.Int[1, 10000], notClosed).SampleAsync(
            async sample =>
            {
                (int quantity, int cents, EventStatus status) = sample;
                var eventLocationId = Guid.NewGuid();
                var harness = new RecordSaleUseCaseTests.Harness();
                harness.Store.EventFacts = new SaleEventFacts(status, eventLocationId);
                Result<Guid> result = await harness.RecordAsync("key", Sale(quantity, cents, Guid.NewGuid(), null));
                Assert.True(result.IsSuccess);
                Assert.Equal(eventLocationId, Assert.Single(harness.Store.Recorded).SourceLocationId);
            },
            iter: Iterations);
    }

    private static RecordSaleRequest Sale(int quantity, int cents, Guid? eventId, Guid? locationId) =>
        new()
        {
            SaleDate = s_saleDate,
            Channel = "Market",
            EventId = eventId,
            LocationId = locationId,
            Lines =
            [
                new SaleLineRequest
                {
                    VariantId = Guid.NewGuid(),
                    Quantity = quantity,
                    UnitPrice = cents / 100m,
                    LineDiscount = 0m,
                    Tax = 0m,
                },
            ],
        };

    /// <summary>
    /// One generated variant. Kinds: 0 no activity and no count, 1 expected stock never counted, 2 count equals
    /// expected, 3 count differs with no resolution, 4 resolved by a correction already in the ledger, 5 approved but
    /// still differing, 6 no activity but a surplus count.
    /// </summary>
    private sealed record VariantSpec(int Kind, int TransfersIn, int Sales, int TransfersOut, int Delta)
    {
        public bool CanClose => Kind is 0 or 2 or 4;

        public bool HasNonzeroVariance => Kind is 3 or 4 or 5 or 6;

        public VariantReconciliationFacts Build(Guid variantId)
        {
            int net = TransfersIn + Sales + TransfersOut;
            return Kind switch
            {
                0 => EventReconciliationUseCaseTests.Variant(variantId),
                1 => EventReconciliationUseCaseTests.Variant(variantId, TransfersIn, Sales, TransfersOut),
                2 => EventReconciliationUseCaseTests.Variant(variantId, TransfersIn, Sales, TransfersOut, counted: net),
                3 => EventReconciliationUseCaseTests.Variant(variantId, TransfersIn, Sales, TransfersOut, counted: net + Delta),
                4 => EventReconciliationUseCaseTests.Variant(
                    variantId,
                    TransfersIn,
                    Sales,
                    TransfersOut,
                    corrections: Delta,
                    counted: net + Delta,
                    approved: Delta,
                    reason: "counted at the market"),
                5 => EventReconciliationUseCaseTests.Variant(
                    variantId,
                    TransfersIn,
                    Sales,
                    TransfersOut,
                    counted: net + Delta,
                    approved: Delta,
                    reason: "counted at the market"),
                _ => EventReconciliationUseCaseTests.Variant(variantId, counted: Delta),
            };
        }
    }
}
