using Microsoft.EntityFrameworkCore;
using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.Integrations;
using PenguinPlank.Application.ShopifySync;
using PenguinPlank.Domain.Catalog;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Integrations;
using PenguinPlank.Domain.Production;
using PenguinPlank.Domain.Wholesale;
using PenguinPlank.Infrastructure.Persistence;
using PenguinPlank.Infrastructure.Persistence.ReferenceData;
using PenguinPlank.Infrastructure.ShopifySync;
namespace IntegrationTests.Persistence;

/// <summary>
/// The Shopify order snapshot against SQL Server and the migrations: repeated refreshes never duplicate orders or lines and
/// keep manual dates, matches and decisions; orders that leave the open set are kept with their closure and batches; and the
/// planning view links Faire orders, holds suspected duplicates and allocates reserved units across every open order.
/// </summary>
public sealed class ShopifyOrderStoreIntegrationTests(SqlServerDatabaseFixture fixture) : IClassFixture<SqlServerDatabaseFixture>
{
    private const string WorkshopGid = "gid://shopify/Location/workshop";
    private static readonly DateTimeOffset s_now = new(2026, 12, 10, 12, 0, 0, TimeSpan.Zero);

    // The one test in this class, so it owns the workshop's Shopify mapping in its database.
    [Fact]
    public async Task Snapshot_RefreshesPlanningEditsAndClosures_BehaveAsSpecifiedAsync()
    {
        Guid connectionId = Guid.NewGuid();
        Guid board = Guid.NewGuid();
        Guid tray = Guid.NewGuid();
        Guid faireId = Guid.NewGuid();
        Guid suspectFaireId = Guid.NewGuid();
        await SeedAsync(connectionId, board, tray, faireId, suspectFaireId);

        // Target: the workshop's one connection and location.
        await using (PenguinPlankDbContext context = fixture.CreateContext())
        {
            Result<ShopifyOrderTarget> target = await Store(context).GetTargetAsync(CancellationToken.None);
            Assert.True(target.IsSuccess, target.IsFailure ? target.Error.Message : null);
            Assert.Equal((connectionId, WorkshopGid, "shopify-main"), (target.Value.ConnectionId, target.Value.WorkshopLocationId, target.Value.Store.CredentialReference));
        }

        // First refresh: four open orders.
        ShopifyOrderSnapshot[] first =
        [
            Snapshot("gid://shopify/Order/1", "#1001", s_now.AddDays(-5), ShopifyOrderLocation.Workshop, s_now.AddDays(2), Line("L11", board, 1)),
            Snapshot("gid://shopify/Order/2", "#1002", s_now.AddDays(-4), ShopifyOrderLocation.Workshop, null, Line("L21", board, 1), Line("L22", null, 1)),
            Snapshot("gid://shopify/Order/3", "#HEY5K394NB", s_now.AddDays(-3), ShopifyOrderLocation.Workshop, null, Line("L31", board, 1)),
            Snapshot("gid://shopify/Order/4", "#SUSPECT1", s_now.AddDays(-2), ShopifyOrderLocation.Workshop, null, Line("L41", tray, 2)),
            Snapshot("gid://shopify/Order/5", "#1005", s_now.AddDays(-1), ShopifyOrderLocation.Elsewhere, null, Line("L51", board, 0, elsewhere: 1)),
        ];
        Assert.Equal(0, (await ApplyAsync(connectionId, first, [])).Value);

        // The owner enters a planning date, a manual match and marks nothing else yet.
        await using (PenguinPlankDbContext context = fixture.CreateContext())
        {
            ShopifyOrder undated = await context.ShopifyOrders.SingleAsync(order => order.ShopifyOrderId == "gid://shopify/Order/2");
            ShopifyOrderLine unmatched = await context.ShopifyOrderLines.SingleAsync(line => line.ShopifyLineItemId == "L22");
            byte[] original = [.. undated.RowVersion];
            Assert.True((await Store(context).SetPlanningShipByAsync(undated.Id, original, new DateOnly(2026, 12, 18), s_now, CancellationToken.None)).IsSuccess);
            Assert.True((await Store(context).SetLineVariantAsync(unmatched.Id, unmatched.RowVersion, tray, s_now, CancellationToken.None)).IsSuccess);
        }

        // A stale version is refused rather than overwriting.
        await using (PenguinPlankDbContext context = fixture.CreateContext())
        {
            ShopifyOrder undated = await context.ShopifyOrders.AsNoTracking().SingleAsync(order => order.ShopifyOrderId == "gid://shopify/Order/2");
            byte[] old = [.. undated.RowVersion];
            old[^1] ^= 0xFF;
            Result stale = await Store(context).SetPlanningShipByAsync(undated.Id, old, new DateOnly(2026, 12, 25), s_now, CancellationToken.None);
            Assert.Equal(ErrorCode.StaleVersion, stale.Error.Code);
        }

        // Second refresh: the same feed again with order 1 partly fulfilled (1 left of a now 2-unit line) and order 2 unchanged.
        ShopifyOrderSnapshot[] second = [first[0] with { Lines = [Line("L11", board, 1, current: 2)] }, .. first[1..]];
        Assert.Equal(0, (await ApplyAsync(connectionId, second, [])).Value);
        await using (PenguinPlankDbContext context = fixture.CreateContext())
        {
            Assert.Equal(5, await context.ShopifyOrders.CountAsync(order => order.ConnectionId == connectionId));
            Assert.Equal(6, await context.ShopifyOrderLines.CountAsync());
            ShopifyOrder undated = await context.ShopifyOrders.SingleAsync(order => order.ShopifyOrderId == "gid://shopify/Order/2");
            Assert.Equal(new DateOnly(2026, 12, 18), undated.PlanningShipBy);
            ShopifyOrderLine matched = await context.ShopifyOrderLines.SingleAsync(line => line.ShopifyLineItemId == "L22");
            Assert.Equal((tray, (Guid?)null), (matched.ManualVariantId, matched.LinkedVariantId));
            Assert.Equal(board, (await context.ShopifyOrderLines.SingleAsync(line => line.ShopifyLineItemId == "L11")).LinkedVariantId);
        }

        // Planning view.
        await using (PenguinPlankDbContext context = fixture.CreateContext())
        {
            ShopifyPlanningView view = await Store(context).GetPlanningAsync(CancellationToken.None);
            Assert.True(view.IsConnected);
            Assert.Equal(s_now, view.LastSuccessAtUtc);
            ShopifyPlanningOrderView linked = view.Orders.Single(order => order.Name == "#HEY5K394NB");
            Assert.Equal((faireId, false), (linked.LinkedFaireOrderId, linked.IsPlanned));
            ShopifyPlanningOrderView suspect = view.Orders.Single(order => order.Name == "#SUSPECT1");
            Assert.Equal((true, "SUSPECT1", false), (suspect.SuspectedDuplicate, suspect.SuspectedFaireOrderNumber, suspect.IsPlanned));
            Assert.False(view.Orders.Single(order => order.Name == "#1005").IsPlanned);
            ShopifyPlanningOrderView dated = view.Orders.Single(order => order.Name == "#1001");
            Assert.Equal((DateOnly.FromDateTime(s_now.AddDays(2).UtcDateTime), true), (dated.ShipBy!.Value, dated.IsPlanned));
            Assert.Equal(new DateOnly(2026, 12, 18), view.Orders.Single(order => order.Name == "#1002").ShipBy);

            // Board: on hand 2, committed 3, available 0, so 2 reserved units are on hand. Demand: #1001 (Dec 12), #1002
            // (planning Dec 18) and the linked Faire order (ships Dec 11) each need one. Earliest deadline first: the linked
            // Faire order and #1001 get them; #1002 gets none. Each physical unit is credited once.
            VariantReservation boardCounts = view.Variants.Single(item => item.VariantId == board);
            Assert.Equal((2, 3, 0, 2, 3), (boardCounts.OnHand!.Value, boardCounts.Committed!.Value, boardCounts.Available!.Value, boardCounts.Supported!.Value, boardCounts.Demand));
            Assert.Contains(view.Reservations, item => item.Channel == "Faire" && item.OrderId == faireId && item.VariantId == board && item.Units == 1);
            Assert.Contains(view.Reservations, item => item.Channel == "Shopify" && item.OrderId == dated.Id && item.Units == 1);
            Assert.DoesNotContain(view.Reservations, item => item.OrderId == view.Orders.Single(order => order.Name == "#1002").Id && item.VariantId == board);
            Assert.Equal(2, view.Reservations.Where(item => item.VariantId == board).Sum(item => item.Units));
        }

        // A batch is made for order 2; then order 2 is cancelled in Shopify and order 1 drops out of the open set as fulfilled.
        Guid batchId = await AddBatchAsync(context => context.ShopifyOrders.Single(order => order.ShopifyOrderId == "gid://shopify/Order/2"), board);
        Result<int> closing = await ApplyAsync(
            connectionId,
            [.. second.Where(order => order.Order.Id is not "gid://shopify/Order/1" and not "gid://shopify/Order/2")],
            [new ShopifyOrderStatus("gid://shopify/Order/2", true, s_now, false, "UNFULFILLED"), new ShopifyOrderStatus("gid://shopify/Order/1", true, null, true, "FULFILLED")]);
        Assert.Equal(2, closing.Value);
        await using (PenguinPlankDbContext context = fixture.CreateContext())
        {
            ShopifyOrder cancelled = await context.ShopifyOrders.SingleAsync(order => order.ShopifyOrderId == "gid://shopify/Order/2");
            Assert.Equal((ShopifyOrderClosure.Cancelled, (DateTimeOffset?)s_now), (cancelled.Closure, cancelled.ClosedAtUtc));
            Assert.Equal(ShopifyOrderClosure.Fulfilled, (await context.ShopifyOrders.SingleAsync(order => order.ShopifyOrderId == "gid://shopify/Order/1")).Closure);
            Assert.Equal(cancelled.Id, (await context.ProductionBatches.SingleAsync(batch => batch.Id == batchId)).SourceOrderId);
            Assert.Equal(2, await context.ShopifyOrderLines.CountAsync(line => line.ShopifyOrderRecordId == cancelled.Id));

            ShopifyPlanningView view = await Store(context).GetPlanningAsync(CancellationToken.None);
            ShopifyPlanningOrderView flagged = view.Orders.Single(order => order.Id == cancelled.Id);
            Assert.False(flagged.IsPlanned);
            Assert.Contains(flagged.ProductionNotes, note => note.Contains("Cancelled in Shopify", StringComparison.Ordinal));
            Assert.DoesNotContain(view.Orders, order => order.Name == "#1001");
            Assert.Equal(["gid://shopify/Order/3", "gid://shopify/Order/4", "gid://shopify/Order/5"],
                (await Store(context).ListOpenOrderIdsAsync(connectionId, CancellationToken.None)).Order(StringComparer.Ordinal));
        }

        // A failed refresh keeps the snapshot and records the failure next to the last success.
        await using (PenguinPlankDbContext context = fixture.CreateContext())
        {
            await Store(context).RecordFailureAsync(connectionId, "Shopify could not be reached.", s_now.AddHours(1), CancellationToken.None);
        }

        await using (PenguinPlankDbContext context = fixture.CreateContext())
        {
            ShopifyPlanningView view = await Store(context).GetPlanningAsync(CancellationToken.None);
            Assert.Equal((s_now, s_now.AddHours(1), "Shopify could not be reached."), (view.LastSuccessAtUtc!.Value, view.LastAttemptAtUtc!.Value, view.LastError));
            Assert.Equal(3, view.Orders.Count(order => order.Closure == ShopifyOrderClosure.Open));
        }

        // The owner decides the suspected duplicate is separate; a refresh keeps that decision and it is planned.
        await using (PenguinPlankDbContext context = fixture.CreateContext())
        {
            ShopifyOrder suspect = await context.ShopifyOrders.SingleAsync(order => order.ShopifyOrderId == "gid://shopify/Order/4");
            Assert.True((await Store(context).SetDuplicateDecisionAsync(suspect.Id, suspect.RowVersion, ShopifyDuplicateDecision.Separate, s_now, CancellationToken.None)).IsSuccess);
        }

        Assert.True((await ApplyAsync(connectionId, [.. second.Where(order => order.Order.Id is "gid://shopify/Order/4")], [])).IsSuccess);
        await using (PenguinPlankDbContext context = fixture.CreateContext())
        {
            ShopifyPlanningView view = await Store(context).GetPlanningAsync(CancellationToken.None);
            ShopifyPlanningOrderView suspect = view.Orders.Single(order => order.Name == "#SUSPECT1");
            Assert.Equal((ShopifyDuplicateDecision.Separate, true), (suspect.DuplicateDecision, suspect.IsPlanned));
        }
    }

    private async Task<Result<int>> ApplyAsync(Guid connectionId, IReadOnlyList<ShopifyOrderSnapshot> open, IReadOnlyList<ShopifyOrderStatus> left)
    {
        await using PenguinPlankDbContext context = fixture.CreateContext();
        return await Store(context).ApplyAsync(connectionId, open, left, null, s_now, CancellationToken.None);
    }

    private async Task<Guid> AddBatchAsync(Func<PenguinPlankDbContext, ShopifyOrder> order, Guid variant)
    {
        await using PenguinPlankDbContext context = fixture.CreateContext();
        ShopifyOrder target = order(context);
        var workflow = new ProductionWorkflow { Id = Guid.NewGuid(), Name = $"Shopify-{Guid.NewGuid():N}", ActiveFlag = true };
        var batch = new ProductionBatch
        {
            Id = Guid.NewGuid(),
            ProductionWorkflowId = workflow.Id,
            VariantId = variant,
            PlannedQuantity = 1,
            Status = "Planned",
            SourceOrderChannel = "Shopify",
            SourceOrderId = target.Id,
            SourceOrderNumber = target.Name,
        };
        context.ProductionWorkflows.Add(workflow);
        context.ProductionBatches.Add(batch);
        await context.SaveChangesAsync();
        return batch.Id;
    }

    private async Task SeedAsync(Guid connectionId, Guid board, Guid tray, Guid faireId, Guid suspectFaireId)
    {
        await using PenguinPlankDbContext context = fixture.CreateContext();
        string account = $"{Guid.NewGuid():N}.myshopify.com";
        context.IntegrationConnections.Add(new IntegrationConnection { Id = connectionId, Platform = "Shopify", Account = account, ApiVersion = "2026-10" });
        context.EntityMappings.Add(new EntityMapping
        {
            Id = Guid.NewGuid(),
            ConnectionId = connectionId,
            Platform = "Shopify",
            Account = account,
            ExternalId = WorkshopGid,
            OwnerType = "Location",
            InternalId = PhaseBReferenceData.WorkshopLocationId,
        });
        Guid productId = Guid.NewGuid();
        context.Products.Add(new Product { Id = productId, Name = "Shopify order test" });
        foreach ((Guid id, int available, int committed, int onHand) in new[] { (board, 0, 3, 2), (tray, 1, 0, 1) })
        {
            context.ProductVariants.Add(new ProductVariant { Id = id, ProductId = productId, Sku = $"SO-{id:N}", TrackingMode = TrackingMode.Quantity, UnitOfMeasure = "each" });
            context.ShopifyVariantLinks.Add(new ShopifyVariantLink
            {
                Id = Guid.NewGuid(),
                ConnectionId = connectionId,
                VariantId = id,
                ShopifyVariantId = $"gid://shopify/ProductVariant/{id:N}",
                ShopifyInventoryItemId = $"gid://shopify/InventoryItem/{id:N}",
            });
            context.ShopifyInventorySnapshots.Add(new ShopifyInventorySnapshot
            {
                Id = Guid.NewGuid(),
                ConnectionId = connectionId,
                ShopifyInventoryItemId = $"gid://shopify/InventoryItem/{id:N}",
                ShopifyLocationId = WorkshopGid,
                LocationName = "Workshop",
                Available = available,
                Committed = committed,
                OnHand = onHand,
                SyncedAtUtc = s_now,
            });
        }

        context.FaireOrders.Add(new FaireOrder { Id = faireId, OrderNumber = "HEY5K394NB", OrderDate = new DateOnly(2026, 12, 2), ShipDate = new DateOnly(2026, 12, 11), ShopifyOrderReference = "#HEY5K394NB" });
        context.FaireOrders.Add(new FaireOrder { Id = suspectFaireId, OrderNumber = "SUSPECT1", OrderDate = new DateOnly(2026, 12, 3), ShipDate = new DateOnly(2026, 12, 15) });
        await context.SaveChangesAsync();
    }

    private static EfShopifyOrderStore Store(PenguinPlankDbContext context) => new(context, new UsableCredentials(), new GuidIdentifierGenerator());

    private static ShopifyOrderLineSnapshot Line(string id, Guid? variant, int atWorkshop, int elsewhere = 0, int? current = null) =>
        new(new ShopifyFeedLine(id, "Board", null, null, variant is Guid known ? $"gid://shopify/ProductVariant/{known:N}" : null, current ?? atWorkshop + elsewhere, atWorkshop + elsewhere), atWorkshop, elsewhere);

    private static ShopifyOrderSnapshot Snapshot(string id, string name, DateTimeOffset ordered, ShopifyOrderLocation location, DateTimeOffset? fulfillBy, params ShopifyOrderLineSnapshot[] lines) =>
        new(new ShopifyFeedOrder(id, name, ordered, null, false, "PAID", "UNFULFILLED", null, "web", [.. lines.Select(line => line.Line)], []), location, fulfillBy, null, lines);

    private sealed class UsableCredentials : ICredentialStore
    {
        public Task<Result> StashReferenceAsync(Guid connectionId, CredentialReference reference, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<Result<CredentialResolution>> ResolveAsync(Guid connectionId, CancellationToken cancellationToken) =>
            Task.FromResult(Result.Success(new CredentialResolution(CredentialUseDecision.Usable, CredentialReference.Create("shopify-main").Value)));

        public Task<Result> RecordCredentialStateAsync(Guid connectionId, CredentialState state, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }
}
