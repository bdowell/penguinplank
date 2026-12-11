using AngleSharp.Dom;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using PenguinPlank.Contracts.Catalog;
using PenguinPlank.Contracts.Common;
using PenguinPlank.Web.Api;
using PenguinPlank.Web.Pages.Catalog;

namespace PenguinPlank.UnitTests.Web;

/// <summary>
/// Component tests for editing a piece on the piece detail page: a successful save, the
/// stale-version conflict and reload flow, connectivity loss with the input kept, accessible
/// labels, and a Staff view that carries no Owner-only field (requirements A5 7.5 to 7.8).
/// </summary>
public sealed class PieceDetailEditComponentTests : IDisposable
{
    private static readonly Guid s_pieceId = Guid.Parse("33333333-3333-3333-3333-333333333333");
    private static readonly Guid s_variantId = Guid.Parse("22222222-2222-2222-2222-222222222222");

    private readonly BunitContext _context = new();
    private readonly FakePieceApi _api = new();

    public PieceDetailEditComponentTests()
    {
        _context.Services.AddSingleton<ICatalogApiClient>(_api);
        _context.Services.AddSingleton<IPieceEditApiClient>(_api);
        _context.Services.AddSingleton<IIdempotencyKeyGenerator>(new SequentialKeys());
    }

    public void Dispose() => _context.Dispose();

    [Fact]
    public async Task PieceDetail_EditAndSave_SendsTrimmedChangeWithLoadedVersionAndShowsSavedAsync()
    {
        _api.Reads.Enqueue(Piece("Matte", "v1"));
        _api.Reads.Enqueue(Piece("Gloss", "v2"));
        _api.Updates.Enqueue(ApiResult.Success());
        IRenderedComponent<PieceDetail> page = RenderPage();

        page.Find("#piece-finish").Input("  Gloss ");
        page.Find("#piece-length").Change("14.5");
        page.Find("#piece-dimension-unit").Input("in");
        page.Find("form").Submit();
        await WaitForTextAsync(page, "Saved.");

        PieceUpdateCall call = Assert.Single(_api.UpdateCalls);
        Assert.Equal("Gloss", call.Request.Finish);
        Assert.Equal(14.5m, call.Request.Dimensions?.Length);
        Assert.Equal("in", call.Request.Dimensions?.Unit);
        Assert.Equal("v1", call.ETag);
        Assert.Equal("key-1", call.Key);
        Assert.Equal("Gloss", page.Find("#piece-finish").GetAttribute("value"));
        Assert.Equal("status", page.Find("div[aria-live]").GetAttribute("role"));
    }

    [Fact]
    public async Task PieceDetail_StaleVersion_ShowsConflictKeepsEditAndDoesNotOverwriteAsync()
    {
        _api.Reads.Enqueue(Piece("Matte", "v1"));
        _api.Updates.Enqueue(Fail(ApiErrorKind.StaleVersion));
        IRenderedComponent<PieceDetail> page = RenderPage();

        page.Find("#piece-finish").Input("My edit");
        page.Find("form").Submit();
        await WaitForTextAsync(page, "changed by someone else");

        Assert.Equal("alert", page.Find("div[aria-live]").GetAttribute("role"));
        Assert.NotNull(FindButton(page, "Reload latest version"));
        Assert.True(FindButton(page, "Save changes").HasAttribute("disabled"));
        Assert.Equal("My edit", page.Find("#piece-finish").GetAttribute("value"));
        Assert.Single(_api.UpdateCalls);
        Assert.Equal(1, _api.ReadCount);
    }

    [Fact]
    public async Task PieceDetail_StaleVersionThenReload_ShowsLatestAndAllowsSavingAgainAsync()
    {
        _api.Reads.Enqueue(Piece("Matte", "v1"));
        _api.Reads.Enqueue(Piece("Satin", "v2"));
        _api.Reads.Enqueue(Piece("Final", "v3"));
        _api.Updates.Enqueue(Fail(ApiErrorKind.StaleVersion));
        _api.Updates.Enqueue(ApiResult.Success());
        IRenderedComponent<PieceDetail> page = RenderPage();
        page.Find("#piece-finish").Input("My edit");
        page.Find("form").Submit();
        await WaitForTextAsync(page, "changed by someone else");

        FindButton(page, "Reload latest version").Click();
        await WaitForValueAsync(page, "#piece-finish", "Satin");

        Assert.DoesNotContain("changed by someone else", page.Markup, StringComparison.Ordinal);
        Assert.False(FindButton(page, "Save changes").HasAttribute("disabled"));

        page.Find("#piece-finish").Input("Final");
        page.Find("form").Submit();
        await WaitForTextAsync(page, "Saved.");

        Assert.Equal(["v1", "v2"], _api.UpdateCalls.Select(call => call.ETag));
    }

    [Fact]
    public async Task PieceDetail_ConnectivityLoss_KeepsInputShowsUnsavedAndRetryReusesKeyAsync()
    {
        _api.Reads.Enqueue(Piece("Matte", "v1"));
        _api.Reads.Enqueue(Piece("Gloss", "v2"));
        _api.Updates.Enqueue(Fail(ApiErrorKind.Connectivity));
        _api.Updates.Enqueue(ApiResult.Success());
        IRenderedComponent<PieceDetail> page = RenderPage();
        page.Find("#piece-finish").Input("Gloss");
        page.Find("#piece-story").Input("Kept story");

        page.Find("form").Submit();
        await WaitForTextAsync(page, "Your change is not saved and nothing is queued");

        Assert.Equal("alert", page.Find("div[aria-live]").GetAttribute("role"));
        Assert.Equal("Gloss", page.Find("#piece-finish").GetAttribute("value"));
        Assert.Equal("Kept story", page.Find("#piece-story").GetAttribute("value"));
        Assert.False(FindButton(page, "Try again").HasAttribute("disabled"));
        Assert.Throws<ElementNotFoundException>(() => FindButton(page, "Reload latest version"));

        page.Find("form").Submit();
        await WaitForTextAsync(page, "Saved.");

        Assert.Equal(["key-1", "key-1"], _api.UpdateCalls.Select(call => call.Key));
    }

    [Fact]
    public async Task PieceDetail_DimensionWithoutUnit_ShowsProblemAndDoesNotSaveAsync()
    {
        _api.Reads.Enqueue(Piece("Matte", "v1"));
        IRenderedComponent<PieceDetail> page = RenderPage();

        page.Find("#piece-length").Change("10");
        page.Find("form").Submit();
        await WaitForTextAsync(page, "Choose a unit for the dimensions.");

        Assert.Empty(_api.UpdateCalls);
    }

    [Fact]
    public async Task PieceDetail_StaffView_ShowsOnlyEditablePieceFieldsAndNoOwnerOnlyDataAsync()
    {
        // A piece response carries no Owner-only field, so a Staff session sees and edits the same
        // piece fields as an Owner; cost, margin, and price data never reach this page.
        _api.Reads.Enqueue(Piece("Matte", "v1"));
        IRenderedComponent<PieceDetail> page = RenderPage();
        await WaitForTextAsync(page, "Save changes");

        string[] fieldIds = [.. page.FindAll("input, textarea").Select(field => field.Id ?? string.Empty)];

        Assert.Equal(
            [
                "piece-status",
                "piece-finish",
                "piece-story",
                "piece-length",
                "piece-width",
                "piece-thickness",
                "piece-diameter",
                "piece-dimension-unit",
            ],
            fieldIds);
        foreach (string ownerOnlyTerm in new[] { "cost", "margin", "profit", "wholesale", "retail", "price" })
        {
            Assert.DoesNotContain(ownerOnlyTerm, page.Markup, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Theory]
    [InlineData("piece-status")]
    [InlineData("piece-finish")]
    [InlineData("piece-story")]
    [InlineData("piece-length")]
    [InlineData("piece-width")]
    [InlineData("piece-thickness")]
    [InlineData("piece-diameter")]
    [InlineData("piece-dimension-unit")]
    public void PieceDetail_Fields_HaveAssociatedLabel(string fieldId)
    {
        _api.Reads.Enqueue(Piece("Matte", "v1"));

        IRenderedComponent<PieceDetail> page = RenderPage();

        Assert.False(string.IsNullOrWhiteSpace(page.Find($"label[for='{fieldId}']").TextContent));
        Assert.NotNull(page.Find($"#{fieldId}"));
        Assert.Equal("Piece details", page.Find("form > fieldset > legend").TextContent);
    }

    [Fact]
    public void PieceDetail_LoadedPiece_ShowsFixedFieldsAsReadOnlyText()
    {
        _api.Reads.Enqueue(Piece("Matte", "v1"));

        IRenderedComponent<PieceDetail> page = RenderPage();

        Assert.Contains("PC-1", page.Find("article").TextContent, StringComparison.Ordinal);
        Assert.Throws<ElementNotFoundException>(() => page.Find("#piece-code"));
    }

    private static async Task WaitForTextAsync<TComponent>(IRenderedComponent<TComponent> page, string text)
        where TComponent : IComponent
    {
        await page.WaitForAssertionAsync(
            () => Assert.Contains(text, page.Markup, StringComparison.Ordinal),
            TimeSpan.FromSeconds(5));
    }

    private static async Task WaitForValueAsync<TComponent>(IRenderedComponent<TComponent> page, string selector, string expected)
        where TComponent : IComponent
    {
        await page.WaitForAssertionAsync(
            () => Assert.Equal(expected, page.Find(selector).GetAttribute("value")),
            TimeSpan.FromSeconds(5));
    }

    private static IElement FindButton<TComponent>(IRenderedComponent<TComponent> page, string label)
        where TComponent : IComponent
    {
        return page.FindAll("button").FirstOrDefault(button => button.TextContent.Trim() == label)
            ?? throw new ElementNotFoundException($"button '{label}'");
    }

    private static ApiResult Fail(ApiErrorKind kind) => ApiResult.Failure(new ApiError(kind, null, null, "title", null, null));

    private static ApiResult<PieceResponse> Piece(string finish, string eTag) =>
        ApiResult.Success(new PieceResponse
        {
            PieceId = s_pieceId,
            VariantId = s_variantId,
            PieceCode = "PC-1",
            Finish = finish,
            Status = "Ready",
            Story = "A story.",
            PublicationState = "Draft",
            IsActive = true,
            ETag = eTag,
        });

    private IRenderedComponent<PieceDetail> RenderPage() =>
        _context.Render<PieceDetail>(parameters => parameters.Add(page => page.PieceId, s_pieceId));

    private sealed class SequentialKeys : IIdempotencyKeyGenerator
    {
        private int _next;

        public string NewKey() => $"key-{++_next}";
    }

    private sealed record PieceUpdateCall(UpdatePieceContract Request, string ETag, string? Key);

    /// <summary>A scripted client. Only the piece read and edit calls are supported.</summary>
    private sealed class FakePieceApi : ICatalogApiClient, IPieceEditApiClient
    {
        public Queue<ApiResult<PieceResponse>> Reads { get; } = new();

        public Queue<ApiResult> Updates { get; } = new();

        public List<PieceUpdateCall> UpdateCalls { get; } = [];

        public int ReadCount { get; private set; }

        public Task<ApiResult<PieceResponse>> GetPieceAsync(Guid pieceId, CancellationToken cancellationToken = default)
        {
            ReadCount++;
            return Task.FromResult(Reads.Dequeue());
        }

        public Task<ApiResult> UpdatePieceAsync(Guid pieceId, UpdatePieceContract request, string eTag, string? idempotencyKey = null, CancellationToken cancellationToken = default)
        {
            UpdateCalls.Add(new PieceUpdateCall(request, eTag, idempotencyKey));
            return Task.FromResult(Updates.Dequeue());
        }

        public Task<ApiResult<PagedResponse<ProductResponse>>> ListProductsAsync(ProductListQuery query, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<ApiResult<ProductResponse>> GetProductAsync(Guid productId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<ApiResult<CreatedResource>> CreateProductAsync(CreateProductContract request, string? idempotencyKey = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<ApiResult> UpdateProductAsync(Guid productId, UpdateProductContract request, string eTag, string? idempotencyKey = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<ApiResult<PagedResponse<VariantResponse>>> ListVariantsAsync(VariantListQuery query, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<ApiResult<VariantResponse>> GetVariantAsync(Guid variantId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<ApiResult<CreatedResource>> CreateVariantAsync(CreateVariantContract request, string? idempotencyKey = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<ApiResult> UpdateVariantAsync(Guid variantId, UpdateVariantContract request, string eTag, string? idempotencyKey = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<ApiResult<PagedResponse<PieceResponse>>> ListPiecesAsync(PieceListQuery query, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<ApiResult<CreatedResource>> CreatePieceAsync(CreatePieceContract request, string? idempotencyKey = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<ApiResult<IReadOnlyList<WoodSpeciesNameResponse>>> ListWoodSpeciesAsync(CancellationToken cancellationToken = default) =>

            Task.FromResult(ApiResult.Success<IReadOnlyList<WoodSpeciesNameResponse>>([]));


        public Task<ApiResult<IReadOnlyList<CareProfileVersionResponse>>> GetCareProfileVersionsAsync(Guid careProfileId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<ApiResult<CareProfileVersionResponse>> AddCareProfileVersionAsync(Guid careProfileId, AddCareVersionContract request, string? idempotencyKey = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }
}
