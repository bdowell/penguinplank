using PenguinPlank.Domain.Inventory;
using PenguinPlank.Domain.Production;
using PenguinPlank.Infrastructure.Persistence;
using PenguinPlank.Infrastructure.Persistence.ReferenceData;

namespace IntegrationTests.Performance;

/// <summary>The ids the Phase B workload targets after seeding.</summary>
/// <param name="QuantityVariantIds">Every seeded quantity-tracked variant that holds stock, in SKU order.</param>
/// <param name="WorkflowId">The production workflow the seeded batches use.</param>
public sealed record PhaseBDatasetSample(IReadOnlyList<Guid> QuantityVariantIds, Guid WorkflowId);

/// <summary>
/// Seeds the Phase B stock data on top of the catalog dataset (task 17.2): one opening receipt movement
/// whose lines and <c>InventoryBalance</c> rows agree, in both the workshop and the quarantine Location, so the
/// balance projection equals the replayed ledger from the start. Sales and batches are created through the
/// API by the harness so their rows are produced by the real write paths.
/// </summary>
public static class PhaseBDatasetSeeder
{
    /// <summary>Opening quantity per variant at the workshop; large enough that no workload sale exhausts it.</summary>
    public const int OpeningWorkshopQuantity = 100_000;

    /// <summary>Opening quantity per variant in quarantine.</summary>
    public const int OpeningQuarantineQuantity = 1_000;

    private const int SaveBatchSize = 500;

    /// <summary>Seeds the opening stock for every quantity-tracked variant plus a production workflow.</summary>
    /// <param name="context">A context bound to the isolated, migrated, catalog-seeded database.</param>
    /// <param name="catalog">The seeded catalog ids.</param>
    /// <param name="cancellationToken">A token to cancel seeding.</param>
    /// <returns>The ids the workload targets.</returns>
    public static async Task<PhaseBDatasetSample> SeedAsync(
        PenguinPlankDbContext context,
        CatalogDatasetSample catalog,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(catalog);

        HashSet<Guid> serialized = [.. catalog.SerializedVariantIds];
        List<Guid> quantityVariants = [.. catalog.VariantIds.Where(id => !serialized.Contains(id))];
        DateTimeOffset now = DateTimeOffset.UtcNow;

        InventoryMovement workshopReceipt = NewReceipt(PhaseBReferenceData.WorkshopLocationId, now);
        InventoryMovement quarantineReceipt = NewReceipt(PhaseBReferenceData.QuarantineLocationId, now);
        context.InventoryMovements.AddRange(workshopReceipt, quarantineReceipt);
        await context.SaveChangesAsync(cancellationToken);

        int pending = 0;
        foreach (Guid variantId in quantityVariants)
        {
            AddStock(context, workshopReceipt.Id, PhaseBReferenceData.WorkshopLocationId, variantId, OpeningWorkshopQuantity);
            AddStock(context, quarantineReceipt.Id, PhaseBReferenceData.QuarantineLocationId, variantId, OpeningQuarantineQuantity);
            pending += 2;
            if (pending >= SaveBatchSize)
            {
                await context.SaveChangesAsync(cancellationToken);
                context.ChangeTracker.Clear();
                pending = 0;
            }
        }

        ProductionWorkflow workflow = new() { Id = Guid.NewGuid(), Name = $"Perf workflow {Guid.NewGuid():N}", ActiveFlag = true };
        context.ProductionWorkflows.Add(workflow);
        context.WorkflowStages.AddRange(
            new WorkflowStage { Id = Guid.NewGuid(), ProductionWorkflowId = workflow.Id, Name = "Glue-up", SequenceOrder = 0 },
            new WorkflowStage { Id = Guid.NewGuid(), ProductionWorkflowId = workflow.Id, Name = "Sand", SequenceOrder = 1 });
        await context.SaveChangesAsync(cancellationToken);
        context.ChangeTracker.Clear();

        return new PhaseBDatasetSample(quantityVariants, workflow.Id);
    }

    private static InventoryMovement NewReceipt(Guid locationId, DateTimeOffset now) => new()
    {
        Id = Guid.NewGuid(),
        MovementType = nameof(MovementType.Receipt),
        MovementDate = now,
        DestinationLocationId = locationId,
        Reason = "Performance harness opening stock",
    };

    private static void AddStock(PenguinPlankDbContext context, Guid movementId, Guid locationId, Guid variantId, int quantity)
    {
        context.InventoryMovementLines.Add(new InventoryMovementLine
        {
            Id = Guid.NewGuid(),
            InventoryMovementId = movementId,
            VariantId = variantId,
            Quantity = quantity,
        });
        context.InventoryBalances.Add(new InventoryBalance
        {
            Id = Guid.NewGuid(),
            VariantId = variantId,
            LocationId = locationId,
            Quantity = quantity,
        });
    }
}
