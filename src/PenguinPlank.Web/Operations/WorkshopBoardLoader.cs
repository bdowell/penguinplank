using PenguinPlank.Contracts.Catalog;
using PenguinPlank.Contracts.Dashboard;
using PenguinPlank.Contracts.Production;
using PenguinPlank.Web.Api;

namespace PenguinPlank.Web.Operations;

/// <summary>Everything the workshop board page shows after a load.</summary>
/// <param name="View">The board.</param>
/// <param name="Workflows">The workflows, used for the stage choices and the Owner's new-batch form.</param>
/// <param name="Variants">The active variants a new batch can use.</param>
/// <param name="Notice">A non-fatal problem to tell the user about, or <see langword="null"/>.</param>
/// <param name="Products">The product name, variant name and SKU of each variant, or empty when unavailable.</param>
/// <param name="IncompleteSources">The optional sources that could not be read, so figures that use them are incomplete.</param>
/// <param name="NextEvent">The next upcoming market, which "due before the next market" refers to, or <see langword="null"/>.</param>
public sealed record WorkshopBoardData(
    WorkshopBoardView View,
    IReadOnlyList<WorkflowResponse> Workflows,
    IReadOnlyList<VariantOption> Variants,
    string? Notice,
    IReadOnlyDictionary<Guid, ProductInfo>? Products = null,
    NextEventInfo? NextEvent = null,
    IReadOnlyList<string>? IncompleteSources = null);

/// <summary>How a variant is named in the production queue.</summary>
/// <param name="ProductName">The product name, or the SKU when the product is unknown.</param>
/// <param name="VariantName">The variant's name, usually its wood and size, or <see langword="null"/>.</param>
/// <param name="Sku">The SKU.</param>
/// <param name="Wood">The variant's recorded wood composition, or empty when none is recorded.</param>
public sealed record ProductInfo(string ProductName, string? VariantName, string Sku, IReadOnlyList<WoodComponentContract>? Wood = null)
{
    /// <summary>Gets the variant's recorded wood composition; empty when none is recorded.</summary>
    public IReadOnlyList<WoodComponentContract> Wood { get; init; } = Wood ?? [];
}

/// <summary>The next upcoming market.</summary>
/// <param name="Name">The market name.</param>
/// <param name="StartInstant">When it starts.</param>
public sealed record NextEventInfo(string Name, DateTimeOffset StartInstant);

/// <summary>Loads the workshop board from the production, dashboard, and catalog APIs.</summary>
/// <remarks>
/// Batches, workflows, and each batch's lines are required. The dashboard supplies the server's overdue and
/// next-Event flags and the catalog supplies variant names; if either is unavailable the board still loads and
/// reports a notice rather than guessing.
/// </remarks>
public sealed class WorkshopBoardLoader
{
    private readonly IProductionApiClient _production;
    private readonly IDashboardApiClient _dashboard;
    private readonly ICatalogApiClient _catalog;

    /// <summary>Initializes the loader.</summary>
    /// <param name="production">The production client.</param>
    /// <param name="dashboard">The dashboard client.</param>
    /// <param name="catalog">The catalog client.</param>
    /// <exception cref="ArgumentNullException">Thrown when a dependency is <see langword="null"/>.</exception>
    public WorkshopBoardLoader(IProductionApiClient production, IDashboardApiClient dashboard, ICatalogApiClient catalog)
    {
        ArgumentNullException.ThrowIfNull(production);
        ArgumentNullException.ThrowIfNull(dashboard);
        ArgumentNullException.ThrowIfNull(catalog);
        _production = production;
        _dashboard = dashboard;
        _catalog = catalog;
    }

    /// <summary>Loads the board.</summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The board data, or the first required failure.</returns>
    public Task<ApiResult<WorkshopBoardData>> LoadAsync(CancellationToken cancellationToken = default) =>
        LoadAsync(null, cancellationToken);

    /// <summary>Loads the board, reusing a dashboard request the caller already made.</summary>
    /// <param name="dashboardRequest">
    /// The caller's dashboard request, or <see langword="null"/> to make one. The dashboard endpoint is rate limited, so a
    /// page that shows both reads it once.
    /// </param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The board data, or the first required failure.</returns>
    public async Task<ApiResult<WorkshopBoardData>> LoadAsync(Task<ApiResult<DashboardResponse>>? dashboardRequest, CancellationToken cancellationToken = default)
    {
        // Every page is read: the board, the dashboard and their counts must cover all open batches and every variant and
        // product they reference, not just the first page of each list.
        Task<ApiResult<IReadOnlyList<WorkflowResponse>>> workflowsTask = PageCollector.CollectAsync(paging => _production.ListWorkflowsAsync(includeInactive: true, paging, cancellationToken));
        Task<ApiResult<IReadOnlyList<ProductionBatchResponse>>> batchesTask = PageCollector.CollectAsync(paging => _production.ListBatchesAsync(new ProductionBatchListQuery { OpenOnly = true, Paging = paging }, cancellationToken));
        Task<ApiResult<DashboardResponse>> dashboardTask = dashboardRequest ?? _dashboard.GetDashboardAsync(cancellationToken);
        Task<ApiResult<IReadOnlyList<VariantResponse>>> variantsTask = PageCollector.CollectAsync(paging => _catalog.ListVariantsAsync(new VariantListQuery { IncludeArchived = true, Paging = paging }, cancellationToken));
        Task<ApiResult<IReadOnlyList<ProductResponse>>> productsTask = PageCollector.CollectAsync(paging => _catalog.ListProductsAsync(new ProductListQuery { IncludeArchived = true, Paging = paging }, cancellationToken));
        await Task.WhenAll(workflowsTask, batchesTask, dashboardTask, variantsTask, productsTask).ConfigureAwait(false);

        ApiResult<IReadOnlyList<WorkflowResponse>> workflows = await workflowsTask.ConfigureAwait(false);
        if (!workflows.IsSuccess || workflows.Value is null)
        {
            // API results never succeed without a value, so a failure branch here always carries an error.
            return ApiResult.Failure<WorkshopBoardData>(workflows.Error!);
        }

        ApiResult<IReadOnlyList<ProductionBatchResponse>> batches = await batchesTask.ConfigureAwait(false);
        if (!batches.IsSuccess || batches.Value is null)
        {
            // As above: a failed API result always carries an error.
            return ApiResult.Failure<WorkshopBoardData>(batches.Error!);
        }

        IEnumerable<ProductionBatchResponse> open = batches.Value.Where(WorkshopBoardBuilder.IsOpenBatch);
        ApiResult<ProductionBatchDetailResponse>[] details = await Task
            .WhenAll(open.Select(batch => _production.GetBatchAsync(batch.BatchId, cancellationToken)))
            .ConfigureAwait(false);
        ApiResult<ProductionBatchDetailResponse>? failedDetail = details.FirstOrDefault(detail => !detail.IsSuccess || detail.Value is null);
        if (failedDetail is not null)
        {
            // As above: a failed API result always carries an error.
            return ApiResult.Failure<WorkshopBoardData>(failedDetail.Error!);
        }

        var notices = new List<string>();
        var incomplete = new List<string>();
        ApiResult<DashboardResponse> dashboard = await dashboardTask.ConfigureAwait(false);
        IReadOnlyList<DashboardBatchResponse> deadlines = [];
        if (dashboard.IsSuccess && dashboard.Value is not null)
        {
            deadlines = dashboard.Value.ProductionDeadlines;
        }
        else
        {
            notices.Add("Overdue flags are unavailable right now.");
            incomplete.Add("overdue flags");
        }

        ApiResult<IReadOnlyList<VariantResponse>> variants = await variantsTask.ConfigureAwait(false);
        IReadOnlyList<VariantResponse> allVariants = variants.IsSuccess && variants.Value is not null ? variants.Value : [];
        if (!variants.IsSuccess || variants.Value is null)
        {
            notices.Add("Variant names are unavailable right now.");
            incomplete.Add("variant names");
        }

        ApiResult<IReadOnlyList<ProductResponse>> products = await productsTask.ConfigureAwait(false);
        Dictionary<Guid, string> productNames = products.IsSuccess && products.Value is not null
            ? products.Value.ToDictionary(product => product.ProductId, product => product.Name)
            : [];
        if (!products.IsSuccess || products.Value is null)
        {
            notices.Add("Product names are unavailable right now.");
            incomplete.Add("product names");
        }

        IReadOnlyList<VariantOption> variantOptions = [.. allVariants.Where(variant => variant.IsActive).Select(ToOption)];
        Dictionary<Guid, string> labels = allVariants.ToDictionary(variant => variant.VariantId, variant => ToOption(variant).Label);
        Dictionary<Guid, ProductInfo> productInfo = allVariants.ToDictionary(
            variant => variant.VariantId,
            variant => new ProductInfo(
                productNames.GetValueOrDefault(variant.ProductId) ?? variant.Name ?? variant.Sku,
                productNames.ContainsKey(variant.ProductId) ? variant.Name : null,
                variant.Sku,
                variant.WoodComposition));
        WorkshopBoardView view = WorkshopBoardBuilder.Build(
            workflows.Value,
            // Any detail without a value returned early above.
            [.. details.Select(detail => detail.Value!)],
            deadlines,
            labels);
        return ApiResult.Success(new WorkshopBoardData(
            view,
            workflows.Value,
            variantOptions,
            notices.Count == 0 ? null : string.Join(" ", notices),
            productInfo,
            null,
            incomplete));
    }

    private static VariantOption ToOption(VariantResponse variant) =>
        new(variant.VariantId, string.IsNullOrWhiteSpace(variant.Name) ? variant.Sku : $"{variant.Sku} {variant.Name}");
}
