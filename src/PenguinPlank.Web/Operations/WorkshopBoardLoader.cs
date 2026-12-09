using PenguinPlank.Contracts.Catalog;
using PenguinPlank.Contracts.Common;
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
/// <param name="NextEvent">The next upcoming market, which "due before the next market" refers to, or <see langword="null"/>.</param>
public sealed record WorkshopBoardData(
    WorkshopBoardView View,
    IReadOnlyList<WorkflowResponse> Workflows,
    IReadOnlyList<VariantOption> Variants,
    string? Notice,
    IReadOnlyDictionary<Guid, ProductInfo>? Products = null,
    NextEventInfo? NextEvent = null);

/// <summary>How a variant is named in the production queue.</summary>
/// <param name="ProductName">The product name, or the SKU when the product is unknown.</param>
/// <param name="VariantName">The variant's name, usually its wood and size, or <see langword="null"/>.</param>
/// <param name="Sku">The SKU.</param>
public sealed record ProductInfo(string ProductName, string? VariantName, string Sku);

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
    private const int PageSize = 200;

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
        var paging = new PagingOptions(PageSize: PageSize);
        Task<ApiResult<PagedResponse<WorkflowResponse>>> workflowsTask = _production.ListWorkflowsAsync(includeInactive: true, paging, cancellationToken);
        Task<ApiResult<PagedResponse<ProductionBatchResponse>>> batchesTask = _production.ListBatchesAsync(new ProductionBatchListQuery { Paging = paging }, cancellationToken);
        Task<ApiResult<DashboardResponse>> dashboardTask = dashboardRequest ?? _dashboard.GetDashboardAsync(cancellationToken);
        Task<ApiResult<PagedResponse<VariantResponse>>> variantsTask = _catalog.ListVariantsAsync(new VariantListQuery { Paging = paging }, cancellationToken);
        Task<ApiResult<PagedResponse<ProductResponse>>> productsTask = _catalog.ListProductsAsync(new ProductListQuery { IncludeArchived = true, Paging = paging }, cancellationToken);
        await Task.WhenAll(workflowsTask, batchesTask, dashboardTask, variantsTask, productsTask).ConfigureAwait(false);

        ApiResult<PagedResponse<WorkflowResponse>> workflows = workflowsTask.Result;
        if (!workflows.IsSuccess || workflows.Value is null)
        {
            return ApiResult.Failure<WorkshopBoardData>(workflows.Error!);
        }

        ApiResult<PagedResponse<ProductionBatchResponse>> batches = batchesTask.Result;
        if (!batches.IsSuccess || batches.Value is null)
        {
            return ApiResult.Failure<WorkshopBoardData>(batches.Error!);
        }

        IEnumerable<ProductionBatchResponse> open = batches.Value.Items.Where(WorkshopBoardBuilder.IsOpenBatch);
        ApiResult<ProductionBatchDetailResponse>[] details = await Task
            .WhenAll(open.Select(batch => _production.GetBatchAsync(batch.BatchId, cancellationToken)))
            .ConfigureAwait(false);
        ApiResult<ProductionBatchDetailResponse>? failedDetail = details.FirstOrDefault(detail => !detail.IsSuccess || detail.Value is null);
        if (failedDetail is not null)
        {
            return ApiResult.Failure<WorkshopBoardData>(failedDetail.Error!);
        }

        var notices = new List<string>();
        ApiResult<DashboardResponse> dashboard = dashboardTask.Result;
        IReadOnlyList<DashboardBatchResponse> deadlines = [];
        NextEventInfo? nextEvent = null;
        if (dashboard.IsSuccess && dashboard.Value is not null)
        {
            deadlines = dashboard.Value.ProductionDeadlines;
            nextEvent = dashboard.Value.NextEvents
                .OrderBy(item => item.StartInstant)
                .Select(item => new NextEventInfo(item.Name, item.StartInstant))
                .FirstOrDefault();
        }
        else
        {
            notices.Add("Overdue and due-before-next-market flags are unavailable right now.");
        }

        ApiResult<PagedResponse<VariantResponse>> variants = variantsTask.Result;
        IReadOnlyList<VariantOption> variantOptions = [];
        if (variants.IsSuccess && variants.Value is not null)
        {
            variantOptions = [.. variants.Value.Items.Select(ToOption)];
        }
        else
        {
            notices.Add("Variant names are unavailable right now.");
        }

        Dictionary<Guid, string> labels = variantOptions.ToDictionary(option => option.VariantId, option => option.Label);
        ApiResult<PagedResponse<ProductResponse>> products = productsTask.Result;
        Dictionary<Guid, string> productNames = products.IsSuccess && products.Value is not null
            ? products.Value.Items.ToDictionary(product => product.ProductId, product => product.Name)
            : [];
        Dictionary<Guid, ProductInfo> productInfo = variants.IsSuccess && variants.Value is not null
            ? variants.Value.Items.ToDictionary(
                variant => variant.VariantId,
                variant => new ProductInfo(
                    productNames.GetValueOrDefault(variant.ProductId) ?? variant.Name ?? variant.Sku,
                    productNames.ContainsKey(variant.ProductId) ? variant.Name : null,
                    variant.Sku))
            : [];
        WorkshopBoardView view = WorkshopBoardBuilder.Build(
            workflows.Value.Items,
            [.. details.Select(detail => detail.Value!)],
            deadlines,
            labels);
        return ApiResult.Success(new WorkshopBoardData(
            view,
            workflows.Value.Items,
            variantOptions,
            notices.Count == 0 ? null : string.Join(" ", notices),
            productInfo,
            nextEvent));
    }

    private static VariantOption ToOption(VariantResponse variant) =>
        new(variant.VariantId, string.IsNullOrWhiteSpace(variant.Name) ? variant.Sku : $"{variant.Sku} {variant.Name}");
}
