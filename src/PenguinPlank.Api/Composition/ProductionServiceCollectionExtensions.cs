using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.Common;
using PenguinPlank.Application.Idempotency;
using PenguinPlank.Application.Production;
using PenguinPlank.Domain.Common;
using PenguinPlank.Infrastructure.Persistence;
using PenguinPlank.Infrastructure.Production;

namespace PenguinPlank.Api.Composition;

/// <summary>Registers the Phase B production services.</summary>
/// <remarks>
/// Everything is scoped because the stores capture the scoped <c>PenguinPlankDbContext</c>
/// (coding-standards §2). It assumes <c>AddPenguinPlankCatalog</c> has registered the identifier generator
/// and clock, <c>AddPenguinPlankConcurrency</c> the concurrency executor, and that the idempotency pipeline
/// is registered.
/// </remarks>
public static class ProductionServiceCollectionExtensions
{
    /// <summary>Registers the workflow and batch readers, stores and use cases.</summary>
    /// <param name="services">The service collection to populate.</param>
    /// <returns>The same <paramref name="services"/> instance.</returns>
    /// <exception cref="System.ArgumentNullException">Thrown when <paramref name="services"/> is <see langword="null"/>.</exception>
    public static IServiceCollection AddPenguinPlankProduction(this IServiceCollection services)
    {
        System.ArgumentNullException.ThrowIfNull(services);

        services.AddScoped<IWorkflowReader, EfWorkflowReader>();
        services.AddScoped<IWorkflowStore, EfWorkflowStore>();
        services.AddScoped<WorkflowTemplateUseCase>();
        services.AddScoped<IProductionBatchStore>(provider => new EfProductionBatchStore(
            provider.GetRequiredService<PenguinPlankDbContext>(), provider.GetRequiredService<IIdentifierGenerator>()));
        services.AddScoped(provider => new CreateBatchUseCase(
            provider.GetRequiredService<IProductionBatchStore>(),
            provider.GetRequiredService<IdempotencyPipeline>(),
            provider.GetRequiredService<ITransactionRunner>(),
            provider.GetRequiredService<IIdentifierGenerator>(),
            provider.GetRequiredService<TimeProvider>(),
            TimeZoneInfo.FindSystemTimeZoneById(LocalDateConverter.BusinessTimeZoneId)));

        services.AddScoped<IProductionBatchReader>(provider => new EfProductionBatchReader(
            provider.GetRequiredService<PenguinPlankDbContext>(),
            TimeZoneInfo.FindSystemTimeZoneById(LocalDateConverter.BusinessTimeZoneId)));

        services.AddScoped<IBatchLineProgressStore, EfBatchLineProgressStore>();
        services.AddScoped<BatchLineProgressUseCase>();

        services.AddScoped<IBatchCompletionStore, EfBatchCompletionStore>();
        services.AddScoped<CompleteBatchUseCase>();
        services.AddScoped<IBatchRemovalStore, EfBatchRemovalStore>();
        services.AddScoped<IBatchPlanStore>(provider => new EfBatchPlanStore(
            provider.GetRequiredService<PenguinPlankDbContext>(),
            provider.GetRequiredService<PenguinPlank.Application.Abstractions.Concurrency.IConcurrentUpdateExecutor>(),
            provider.GetRequiredService<TimeProvider>(),
            TimeZoneInfo.FindSystemTimeZoneById(LocalDateConverter.BusinessTimeZoneId)));
        services.AddScoped<UpdateBatchPlanUseCase>();
        services.AddScoped<BatchRemovalUseCase>();
        services.AddScoped<IProductionAttachmentStore, EfProductionAttachmentStore>();
        services.AddScoped<ProductionAttachmentService>();

        return services;
    }
}
