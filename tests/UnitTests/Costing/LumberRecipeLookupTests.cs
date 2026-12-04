using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.Costing;
using PenguinPlank.Application.Idempotency;
using PenguinPlank.Domain.Common;
using UnitTests.Markets;

namespace UnitTests.Costing;

public class LumberRecipeLookupTests
{
    private static readonly ActorContext s_owner = new(Guid.NewGuid(), Role.Owner);
    private static readonly ActorContext s_staff = new(Guid.NewGuid(), Role.Staff);

    private readonly FakeRecipeStore _store = new();

    [Fact]
    public async Task FindVariantsWithRecipesAsync_Staff_IsForbiddenAndReadsNothingAsync()
    {
        Result<IReadOnlyList<Guid>> result = await CreateService().FindVariantsWithRecipesAsync([Guid.NewGuid()], s_staff, CancellationToken.None);

        Assert.Equal(ErrorCode.Forbidden, result.Error.Code);
        Assert.Empty(_store.Lookups);
    }

    [Fact]
    public async Task FindVariantsWithRecipesAsync_Owner_ReturnsTheStoresAnswerAsync()
    {
        Guid withRecipe = Guid.NewGuid();
        _store.WithRecipes.Add(withRecipe);

        Result<IReadOnlyList<Guid>> result = await CreateService().FindVariantsWithRecipesAsync(
            [withRecipe, Guid.NewGuid()], s_owner, CancellationToken.None);

        Assert.Equal([withRecipe], result.Value);
    }

    [Fact]
    public async Task FindVariantsWithRecipesAsync_DuplicateAndEmptyIds_AreDroppedBeforeTheStoreAsync()
    {
        Guid id = Guid.NewGuid();

        await CreateService().FindVariantsWithRecipesAsync([id, id, Guid.Empty], s_owner, CancellationToken.None);

        Assert.Equal([id], Assert.Single(_store.Lookups));
    }

    [Fact]
    public async Task FindVariantsWithRecipesAsync_NothingToAskAbout_ReturnsEmptyWithoutTheStoreAsync()
    {
        Result<IReadOnlyList<Guid>> none = await CreateService().FindVariantsWithRecipesAsync([], s_owner, CancellationToken.None);
        Result<IReadOnlyList<Guid>> onlyEmpty = await CreateService().FindVariantsWithRecipesAsync([Guid.Empty], s_owner, CancellationToken.None);

        Assert.Empty(none.Value);
        Assert.Empty(onlyEmpty.Value);
        Assert.Empty(_store.Lookups);
    }

    [Fact]
    public async Task FindVariantsWithRecipesAsync_OverTheLimit_IsRejectedAsync()
    {
        Guid[] ids = [.. Enumerable.Range(0, LumberRecipeService.MaximumLookupVariants + 1).Select(_ => Guid.NewGuid())];

        Result<IReadOnlyList<Guid>> tooMany = await CreateService().FindVariantsWithRecipesAsync(ids, s_owner, CancellationToken.None);
        Result<IReadOnlyList<Guid>> atLimit = await CreateService().FindVariantsWithRecipesAsync(
            ids[..LumberRecipeService.MaximumLookupVariants], s_owner, CancellationToken.None);

        Assert.Equal(ErrorCode.Validation, tooMany.Error.Code);
        Assert.True(atLimit.IsSuccess);
    }

    private LumberRecipeService CreateService() => new(_store, new IdempotencyPipeline(new StockTestIdempotencyStore()));

    private sealed class FakeRecipeStore : ILumberRecipeStore
    {
        public HashSet<Guid> WithRecipes { get; } = [];

        public List<Guid[]> Lookups { get; } = [];

        public Task<IReadOnlyList<Guid>> FindVariantsWithRecipesAsync(IReadOnlyList<Guid> variantIds, CancellationToken cancellationToken)
        {
            Lookups.Add([.. variantIds]);
            return Task.FromResult<IReadOnlyList<Guid>>([.. variantIds.Where(WithRecipes.Contains)]);
        }

        public Task<RecipeSnapshot?> GetAsync(Guid variantId, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<Result> CreateAsync(RecipeDraft draft, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<Result> UpdateAsync(RecipeDraft draft, byte[] expectedVersion, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }
}
