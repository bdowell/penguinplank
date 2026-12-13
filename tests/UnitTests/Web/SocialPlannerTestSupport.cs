using Bunit;
using Microsoft.Extensions.DependencyInjection;
using PenguinPlank.Contracts.Authentication;
using PenguinPlank.Contracts.Catalog;
using PenguinPlank.Contracts.Common;
using PenguinPlank.Contracts.Marketing;
using PenguinPlank.Web.Api;
using PenguinPlank.Web.Marketing;
using PenguinPlank.Web.Shell;

namespace PenguinPlank.UnitTests.Web;

/// <summary>Shared setup and builders for the social content planner component tests.</summary>
internal static class SocialPlannerTestSupport
{
    internal static readonly Guid DraftId = Guid.Parse("aaaaaaaa-1111-0000-0000-000000000001");

    /// <summary>Signs in as the role and registers the planner's fakes in the context.</summary>
    internal static void Register(
        BunitContext context,
        string role,
        FakeSocialDraftApiClient drafts,
        FakeSocialDeviceTools device,
        FakeCatalogApi? catalog = null)
    {
        context.Services.AddSingleton<IAuthApiClient>(new FakeAuthApi(role));
        context.Services.AddSingleton<AuthSession>();
        context.Services.AddSingleton<ISocialDraftApiClient>(drafts);
        context.Services.AddSingleton<ISocialDeviceTools>(device);
        context.Services.AddSingleton<ICatalogApiClient>(catalog ?? new FakeCatalogApi());
        context.Services.AddSingleton<IIdempotencyKeyGenerator>(new SequentialKeys());
    }

    internal static SocialDraftResponse Draft(
        string facebookCaption = "Facebook text",
        string instagramCaption = "Instagram text",
        string eTag = "v1",
        string facebookStatus = "Draft",
        string instagramStatus = "Draft",
        string? facebookPostUrl = null,
        DateOnly? targetDate = null,
        IReadOnlyList<SocialDraftPhotoResponse>? photos = null,
        IReadOnlyList<SocialDraftWarningResponse>? warnings = null) =>
        new()
        {
            Id = DraftId,
            SourceType = "Event",
            SourceId = Guid.Parse("bbbbbbbb-0000-0000-0000-000000000001"),
            SourceLabel = "Spring Market",
            SourceExists = true,
            Template = "MarketAnnouncement",
            TargetDate = targetDate,
            Facebook = new SocialChannelBlockResponse { Caption = facebookCaption, Status = facebookStatus, PostUrl = facebookPostUrl },
            Instagram = new SocialChannelBlockResponse { Caption = instagramCaption, Status = instagramStatus },
            Photos = photos ?? [],
            Warnings = warnings ?? [],
            ETag = eTag,
        };

    internal static SocialDraftPhotoResponse Photo(int order, string kind = "Upload") =>
        new()
        {
            Id = Guid.Parse($"cccccccc-0000-0000-0000-{order:D12}"),
            Order = order,
            Kind = kind,
            MimeType = "image/jpeg",
        };

    internal static SocialDraftWarningResponse Warning(string code, string message) => new() { Code = code, Message = message };

    internal static ApiError Error(ApiErrorKind kind, string? detail = null) => new(kind, null, null, "title", detail, null);

    internal sealed class SequentialKeys : IIdempotencyKeyGenerator
    {
        private int _next;

        public string NewKey() => $"key-{++_next}";
    }

    private sealed class FakeAuthApi(string role) : IAuthApiClient
    {
        public Task<ApiResult<CurrentActorResponse>> LoginAsync(LoginContract login, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<ApiResult> LogoutAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<ApiResult<CurrentActorResponse>> GetCurrentActorAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(ApiResult.Success(new CurrentActorResponse { UserId = Guid.NewGuid(), Email = "a@example.com", Role = role }));
    }

    /// <summary>A catalog client that answers only the variant list the create page reads.</summary>
    internal sealed class FakeCatalogApi : ICatalogApiClient
    {
        public IReadOnlyList<VariantResponse> Variants { get; set; } = [];

        public List<VariantListQuery> VariantQueries { get; } = [];

        public Task<ApiResult<PagedResponse<VariantResponse>>> ListVariantsAsync(VariantListQuery query, CancellationToken cancellationToken = default)
        {
            VariantQueries.Add(query);
            return Task.FromResult(ApiResult.Success(new PagedResponse<VariantResponse>
            {
                Items = Variants,
                PageNumber = 1,
                PageSize = 100,
                TotalCount = Variants.Count,
            }));
        }

        public Task<ApiResult<PagedResponse<ProductResponse>>> ListProductsAsync(ProductListQuery query, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<ApiResult<ProductResponse>> GetProductAsync(Guid productId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<ApiResult<CreatedResource>> CreateProductAsync(CreateProductContract request, string? idempotencyKey = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<ApiResult> UpdateProductAsync(Guid productId, UpdateProductContract request, string eTag, string? idempotencyKey = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<ApiResult<VariantResponse>> GetVariantAsync(Guid variantId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<ApiResult<CreatedResource>> CreateVariantAsync(CreateVariantContract request, string? idempotencyKey = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<ApiResult> UpdateVariantAsync(Guid variantId, UpdateVariantContract request, string eTag, string? idempotencyKey = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<ApiResult<PagedResponse<PieceResponse>>> ListPiecesAsync(PieceListQuery query, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<ApiResult<PieceResponse>> GetPieceAsync(Guid pieceId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<ApiResult<CreatedResource>> CreatePieceAsync(CreatePieceContract request, string? idempotencyKey = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<ApiResult<IReadOnlyList<WoodSpeciesNameResponse>>> ListWoodSpeciesAsync(CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<ApiResult<IReadOnlyList<CareProfileVersionResponse>>> GetCareProfileVersionsAsync(Guid careProfileId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<ApiResult<CareProfileVersionResponse>> AddCareProfileVersionAsync(Guid careProfileId, AddCareVersionContract request, string? idempotencyKey = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }
}
