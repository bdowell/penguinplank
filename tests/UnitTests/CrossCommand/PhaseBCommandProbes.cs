using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.Idempotency;
using PenguinPlank.Application.Inventory;
using PenguinPlank.Application.Markets;
using PenguinPlank.Application.Production;
using PenguinPlank.Application.Sales;
using PenguinPlank.Domain.Catalog;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Inventory;
using UnitTests.Markets;
using UnitTests.Production;
using UnitTests.Sales;
namespace UnitTests.CrossCommand;
/// <summary>The observable outcome of one Phase B command call.</summary>
/// <param name="IsSuccess">Whether the command succeeded.</param>
/// <param name="ErrorCode">The error code when it failed.</param>
/// <param name="Identity">The identifier the command returned when it succeeded.</param>
internal sealed record CommandOutcome(bool IsSuccess, ErrorCode? ErrorCode, Guid Identity)
{
    public static CommandOutcome From(Result<Guid> result) =>
        result.IsSuccess ? new CommandOutcome(true, null, result.Value) : new CommandOutcome(false, result.Error.Code, Guid.Empty);

    public static CommandOutcome From(Result<BatchCompletionResult> result) =>
        result.IsSuccess ? new CommandOutcome(true, null, result.Value.BatchId) : new CommandOutcome(false, result.Error.Code, Guid.Empty);
}

/// <summary>
/// One Phase B command wired to its existing use case and hand-written boundaries. <see cref="RunAsync"/> sends the
/// command under an idempotency key; payload variant 0 is the base request and any other variant changes the payload.
/// <see cref="Writes"/> counts the effects that reached the use case's write boundary.
/// </summary>
internal sealed class CommandProbe
{
    public CommandProbe(string name, Func<string, int, Task<CommandOutcome>> run, Func<int> writes)
    {
        Name = name;
        RunAsync = run;
        Writes = writes;
    }

    public string Name { get; }

    public Func<string, int, Task<CommandOutcome>> RunAsync { get; }

    public Func<int> Writes { get; }
}

/// <summary>
/// The Phase B commands that take an idempotency key (stock receive, transfer, adjustment, removal, batch completion,
/// allocation, pack, sale, return, reversal, count, variance resolution and close), each built over the fakes of its
/// own unit tests so a cross-command property can drive them through one shape.
/// </summary>
internal static class PhaseBCommandProbes
{
    private static readonly ActorContext s_owner = new(Guid.NewGuid(), Role.Owner);
    private static readonly ActorContext s_staff = new(Guid.NewGuid(), Role.Staff);
    private static readonly DateTimeOffset s_now = new(2026, 6, 1, 20, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset s_saleDate = new(2026, 6, 1, 0, 0, 0, TimeSpan.FromHours(-7));

    /// <summary>Gets one factory per command; each call builds a probe over fresh fakes.</summary>
    public static IReadOnlyList<Func<CommandProbe>> Factories { get; } =
    [
        StockReceive,
        StockTransfer,
        StockAdjustment,
        StockRemoval,
        CompleteBatch,
        CreateAllocation,
        PackItem,
        RecordSale,
        RecordReturn,
        ReverseSale,
        RecordCount,
        ResolveVariance,
        CloseEvent,
    ];

    private static StockLineRequest StockLine(Guid variantId, int variant) => new() { VariantId = variantId, Quantity = 1 + variant };

    private static CommandProbe StockReceive()
    {
        var harness = new PenguinPlank.UnitTests.Inventory.StockCommandUseCaseTests.Harness();
        Guid location = Guid.NewGuid();
        Guid variantId = Guid.NewGuid();
        return new CommandProbe(
            "StockReceive",
            async (key, variant) => CommandOutcome.From(await harness.UseCase.ReceiveAsync(
                new ReceiveStockRequest { LocationId = location, Lines = [StockLine(variantId, variant)] },
                key,
                s_staff,
                CancellationToken.None)),
            () => harness.Service.CallCount);
    }

    private static CommandProbe StockTransfer()
    {
        var harness = new PenguinPlank.UnitTests.Inventory.StockCommandUseCaseTests.Harness();
        Guid source = Guid.NewGuid();
        Guid destination = Guid.NewGuid();
        Guid variantId = Guid.NewGuid();
        return new CommandProbe(
            "StockTransfer",
            async (key, variant) => CommandOutcome.From(await harness.UseCase.TransferAsync(
                new TransferStockRequest { SourceLocationId = source, DestinationLocationId = destination, Lines = [StockLine(variantId, variant)] },
                key,
                s_staff,
                CancellationToken.None)),
            () => harness.Service.CallCount);
    }

    private static CommandProbe StockAdjustment()
    {
        var harness = new PenguinPlank.UnitTests.Inventory.StockCommandUseCaseTests.Harness();
        Guid location = Guid.NewGuid();
        Guid variantId = Guid.NewGuid();
        return new CommandProbe(
            "StockAdjustment",
            async (key, variant) => CommandOutcome.From(await harness.UseCase.AdjustAsync(
                new AdjustStockRequest { LocationId = location, VariantId = variantId, SignedQuantity = 1 + variant, Reason = "recount" },
                key,
                s_owner,
                CancellationToken.None)),
            () => harness.Service.CallCount);
    }

    private static CommandProbe StockRemoval()
    {
        var harness = new PenguinPlank.UnitTests.Inventory.StockCommandUseCaseTests.Harness();
        Guid source = Guid.NewGuid();
        Guid variantId = Guid.NewGuid();
        return new CommandProbe(
            "StockRemoval",
            async (key, variant) => CommandOutcome.From(await harness.UseCase.RecordRemovalAsync(
                new DamageOrDonationRequest { MovementType = MovementType.Donation, SourceLocationId = source, Lines = [StockLine(variantId, variant)] },
                key,
                s_staff,
                CancellationToken.None)),
            () => harness.Service.CallCount);
    }

    private static CommandProbe CompleteBatch()
    {
        var harness = new CompleteBatchUseCaseTests.Harness();
        Guid lineId = harness.AddLine(CompleteBatchUseCaseTests.Harness.QuantityVariant, 100);
        return new CommandProbe(
            "CompleteBatch",
            async (key, variant) => CommandOutcome.From(await harness.CompleteAsync(
                key,
                variant == 0
                    ? new LineDispositionRequest { LineId = lineId, Accepted = 100 }
                    : new LineDispositionRequest { LineId = lineId, Accepted = 100 - variant, Scrap = variant, ScrapReason = "damaged" })),
            () => harness.Store.Saved.Count);
    }

    private static CommandProbe CreateAllocation()
    {
        var store = new StatefulAllocationStore(1000, TrackingMode.Quantity);
        var useCase = new CreateAllocationUseCase(
            store,
            new RollbackRecordingRunner(),
            new IdempotencyPipeline(new StockTestIdempotencyStore()),
            new GuidIdentifierGenerator(),
            new StockTestClock(s_now));
        Guid eventId = Guid.NewGuid();
        Guid variantId = Guid.NewGuid();
        return new CommandProbe(
            "CreateAllocation",
            async (key, variant) => CommandOutcome.From(await useCase.CreateAsync(
                new CreateAllocationRequest(eventId, variantId, null, 1 + variant),
                key,
                s_owner,
                CancellationToken.None)),
            () => store.Allocations.Count);
    }

    private static CommandProbe PackItem()
    {
        var harness = new PackEventItemUseCaseTests.Harness(PackEventItemUseCaseTests.QuantityFacts(planned: 1000, workshop: 1000, allocated: 1000));
        return new CommandProbe(
            "PackItem",
            async (key, variant) => CommandOutcome.From(await harness.Pack(1 + variant, key)),
            () => harness.Store.Packs.Count);
    }

    private static CommandProbe RecordSale()
    {
        var harness = new RecordSaleUseCaseTests.Harness();
        Guid location = Guid.NewGuid();
        Guid variantId = Guid.NewGuid();
        return new CommandProbe(
            "RecordSale",
            async (key, variant) => CommandOutcome.From(await harness.RecordAsync(
                key,
                new RecordSaleRequest
                {
                    SaleDate = s_saleDate,
                    Channel = "Market",
                    LocationId = location,
                    Lines =
                    [
                        new SaleLineRequest { VariantId = variantId, Quantity = 1 + variant, UnitPrice = 10m, LineDiscount = 0m, Tax = 0m },
                    ],
                })),
            () => harness.Store.Recorded.Count);
    }

    private static CommandProbe RecordReturn()
    {
        var harness = new RecordReturnUseCaseTests.Harness();
        Guid location = harness.Store.Locations.Keys.Single();
        Guid saleId = Guid.NewGuid();
        Guid saleLineId = Guid.NewGuid();
        return new CommandProbe(
            "RecordReturn",
            async (key, variant) => CommandOutcome.From(await harness.RecordAsync(
                key,
                new RecordReturnRequest
                {
                    SaleId = saleId,
                    SaleLineId = saleLineId,
                    Quantity = 1 + variant,
                    RefundAmount = 0m,
                    Disposition = "Restock",
                    LocationId = location,
                })),
            () => harness.Store.Saved.Count);
    }

    private static CommandProbe ReverseSale()
    {
        var harness = new ReverseSaleUseCaseTests.Harness();
        Guid saleId = Guid.NewGuid();
        return new CommandProbe(
            "ReverseSale",
            async (key, variant) => CommandOutcome.From(await harness.ReverseAsync(
                key,
                new ReverseSaleRequest { SaleId = saleId, Reason = $"Entered by mistake {variant}" },
                s_owner)),
            () => harness.Store.Saved.Count);
    }

    private static CommandProbe RecordCount()
    {
        var harness = new EventReconciliationUseCaseTests.Harness();
        Guid variantId = Guid.NewGuid();
        harness.Store.Facts = EventReconciliationUseCaseTests.Facts(EventReconciliationUseCaseTests.Variant(variantId, transfersIn: 5));
        return new CommandProbe(
            "RecordCount",
            async (key, variant) => CommandOutcome.From(await harness.CountAsync(key, variantId, 1 + variant, s_staff)),
            () => harness.Store.Counts.Count);
    }

    private static CommandProbe ResolveVariance()
    {
        var harness = new EventReconciliationUseCaseTests.Harness();
        Guid variantId = Guid.NewGuid();
        harness.Store.Facts = EventReconciliationUseCaseTests.Facts(
            EventReconciliationUseCaseTests.Variant(variantId, transfersIn: 3, counted: 1));
        return new CommandProbe(
            "ResolveVariance",
            async (key, variant) => CommandOutcome.From(await harness.ResolveAsync(key, variantId, $"Lost at the market {variant}", s_owner)),
            () => harness.Stock.Corrections.Count);
    }

    private static CommandProbe CloseEvent()
    {
        var harness = new EventReconciliationUseCaseTests.Harness();
        Guid variantId = Guid.NewGuid();
        harness.Store.Facts = EventReconciliationUseCaseTests.Facts(
            EventReconciliationUseCaseTests.Variant(variantId, transfersIn: 2, counted: 2));

        // The close payload is the Event identifier alone, so a changed payload is a different Event.
        var useCase = new CloseEventUseCase(
            harness.Store,
            harness.Runner,
            new IdempotencyPipeline(new StockTestIdempotencyStore()),
            new StockTestClock(s_now));
        return new CommandProbe(
            "CloseEvent",
            async (key, variant) => CommandOutcome.From(await useCase.CloseAsync(
                new CloseEventRequest(new Guid(variant + 1, 0, 0, new byte[8])),
                key,
                s_owner,
                CancellationToken.None)),
            () => harness.Store.Closures.Count);
    }
}
