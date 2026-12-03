using Microsoft.EntityFrameworkCore;
using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.Abstractions.Auditing;
using PenguinPlank.Application.Idempotency;
using PenguinPlank.Application.Inventory;
using PenguinPlank.Application.Sales;
using PenguinPlank.Domain.Common;
using PenguinPlank.Infrastructure.Auditing;
using PenguinPlank.Infrastructure.Idempotency;
using PenguinPlank.Infrastructure.Inventory;
using PenguinPlank.Infrastructure.Persistence;
using PenguinPlank.Infrastructure.Sales;

namespace IntegrationTests.Support;

/// <summary>
/// Runs the real receive, sale, return and reversal use cases over the real Entity Framework stores on one SQL Server
/// database, each call in its own context and transaction, so a test can drive a whole sales flow and then inspect the
/// rows. Stock is received through the ledger, so a reconciliation of the ledger against the balances covers every row
/// the flow created.
/// </summary>
internal sealed class SalesFlowHarness
{
    private static readonly DateTimeOffset s_saleDate = new(2026, 6, 1, 0, 0, 0, TimeSpan.FromHours(-7));
    private readonly string _connectionString;

    public SalesFlowHarness(string connectionString)
    {
        _connectionString = connectionString;
        Staff = new ActorContext(Guid.NewGuid(), Role.Staff);
        Owner = new ActorContext(Guid.NewGuid(), Role.Owner);
    }

    public ActorContext Staff { get; }

    public ActorContext Owner { get; }

    public static string NewKey() => $"key-{Guid.NewGuid():N}";

    public PenguinPlankDbContext CreateContext() => new(OptionsFor(null));

    public async Task<Result<Guid>> ReceiveAsync(Guid locationId, Guid variantId, int quantity, Guid? pieceId = null)
    {
        await using PenguinPlankDbContext context = NewContext(Staff);
        EfStockCommandService stock = NewStock(context, out _);
        return await stock.ReceiveAsync(
            new ReceiveStockRequest
            {
                LocationId = locationId,
                Lines = [new StockLineRequest { VariantId = variantId, PieceId = pieceId, Quantity = quantity }],
            },
            Staff,
            CancellationToken.None);
    }

    public Task<Result<Guid>> RecordSaleAsync(string key, Guid locationId, params SaleLineRequest[] lines) =>
        RecordCoreAsync(key, locationId, null, lines);

    public Task<Result<Guid>> RecordEventSaleAsync(string key, Guid eventId, params SaleLineRequest[] lines) =>
        RecordCoreAsync(key, null, eventId, lines);

    public async Task<Result<Guid>> TransferAsync(Guid sourceLocationId, Guid destinationLocationId, Guid variantId, int quantity, Guid? pieceId = null)
    {
        await using PenguinPlankDbContext context = NewContext(Staff);
        EfStockCommandService stock = NewStock(context, out _);
        return await stock.TransferAsync(
            new TransferStockRequest
            {
                SourceLocationId = sourceLocationId,
                DestinationLocationId = destinationLocationId,
                Lines = [new StockLineRequest { VariantId = variantId, PieceId = pieceId, Quantity = quantity }],
            },
            Staff,
            CancellationToken.None);
    }

    private async Task<Result<Guid>> RecordCoreAsync(string key, Guid? locationId, Guid? eventId, SaleLineRequest[] lines)
    {
        await using PenguinPlankDbContext context = NewContext(Staff);
        EfStockCommandService stock = NewStock(context, out EfTransactionRunner runner);
        var useCase = new RecordSaleUseCase(
            new EfSaleStore(context, stock, new GuidIdentifierGenerator(), TimeProvider.System),
            runner,
            new IdempotencyPipeline(new EfIdempotencyStore(context, TimeProvider.System)));
        return await useCase.RecordAsync(
            new RecordSaleRequest
            {
                SaleDate = s_saleDate,
                Channel = "Market",
                EventId = eventId,
                LocationId = locationId,
                PaymentMethod = "Cash",
                Lines = lines,
            },
            key,
            Staff,
            CancellationToken.None);
    }

    public static SaleLineRequest Line(Guid variantId, int quantity, Guid? pieceId = null, decimal unitPrice = 10m) =>
        new()
        {
            VariantId = variantId,
            PieceId = pieceId,
            Quantity = quantity,
            UnitPrice = unitPrice,
            LineDiscount = 0m,
            Tax = 0m,
        };

    public async Task<Result<Guid>> ReturnAsync(
        string key,
        Guid saleId,
        Guid saleLineId,
        int quantity,
        string disposition,
        Guid? locationId,
        string? reason = null)
    {
        await using PenguinPlankDbContext context = NewContext(Staff);
        EfStockCommandService stock = NewStock(context, out EfTransactionRunner runner);
        var useCase = new RecordReturnUseCase(
            new EfSaleReturnStore(context, new GuidIdentifierGenerator(), TimeProvider.System),
            stock,
            runner,
            new IdempotencyPipeline(new EfIdempotencyStore(context, TimeProvider.System)),
            TimeProvider.System,
            TimeZoneInfo.FindSystemTimeZoneById(LocalDateConverter.BusinessTimeZoneId));
        return await useCase.RecordAsync(
            new RecordReturnRequest
            {
                SaleId = saleId,
                SaleLineId = saleLineId,
                Quantity = quantity,
                RefundAmount = 0m,
                Disposition = disposition,
                LocationId = locationId,
                Reason = reason,
            },
            key,
            Staff,
            CancellationToken.None);
    }

    public async Task<Result<Guid>> ReverseAsync(string key, Guid saleId, string? reason = "Entered by mistake")
    {
        await using PenguinPlankDbContext context = NewContext(Owner);
        EfStockCommandService stock = NewStock(context, out EfTransactionRunner runner);
        var identifiers = new GuidIdentifierGenerator();
        var useCase = new ReverseSaleUseCase(
            new EfSaleReversalStore(context, identifiers, TimeProvider.System),
            stock,
            runner,
            new IdempotencyPipeline(new EfIdempotencyStore(context, TimeProvider.System)),
            TimeProvider.System,
            TimeZoneInfo.FindSystemTimeZoneById(LocalDateConverter.BusinessTimeZoneId));
        return await useCase.ReverseAsync(new ReverseSaleRequest { SaleId = saleId, Reason = reason }, key, Owner, CancellationToken.None);
    }

    public async Task<int> QuantityAsync(Guid variantId, Guid locationId)
    {
        await using PenguinPlankDbContext verify = CreateContext();
        return await verify.InventoryBalances.AsNoTracking()
            .Where(balance => balance.VariantId == variantId && balance.LocationId == locationId)
            .Select(balance => balance.Quantity)
            .SingleOrDefaultAsync();
    }

    private static EfStockCommandService NewStock(PenguinPlankDbContext context, out EfTransactionRunner runner)
    {
        runner = new EfTransactionRunner(context);
        return new EfStockCommandService(context, runner, new GuidIdentifierGenerator(), TimeProvider.System);
    }

    private PenguinPlankDbContext NewContext(ActorContext actor) => new(OptionsFor(actor));

    private DbContextOptions<PenguinPlankDbContext> OptionsFor(ActorContext? actor)
    {
        DbContextOptionsBuilder<PenguinPlankDbContext> builder = new DbContextOptionsBuilder<PenguinPlankDbContext>()
            .UseSqlServer(_connectionString);
        if (actor is not null)
        {
            builder.AddInterceptors(new AuditSaveChangesInterceptor(new FixedActorAccessor(actor), TimeProvider.System));
        }

        return builder.Options;
    }

    private sealed class FixedActorAccessor : IActorContextAccessor
    {
        public FixedActorAccessor(ActorContext actor)
        {
            Current = actor;
        }

        public ActorContext? Current { get; private set; }

        public void SetCurrent(ActorContext actor)
        {
            ArgumentNullException.ThrowIfNull(actor);
            Current = actor;
        }
    }
}
