using PenguinPlank.Web.Costing;

namespace PenguinPlank.UnitTests.Web;

public sealed class VariantRecipeLookupTests
{
    [Fact]
    public async Task FindAsync_FewVariants_AsksOnceAndReturnsOnlyThoseWithRecipesAsync()
    {
        var client = new RecipeLookupCostingClient();
        Guid[] ids = [Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid()];
        client.Recipes.Add(ids[1]);

        IReadOnlySet<Guid>? found = await VariantRecipeLookup.FindAsync(client, ids, CancellationToken.None);

        Assert.Equal([ids[1]], found);
        Assert.Single(client.LookupCalls);
    }

    [Fact]
    public async Task FindAsync_MoreThanOneBatch_SplitsAtTheBatchSizeAndMergesTheAnswersAsync()
    {
        var client = new RecipeLookupCostingClient();
        Guid[] ids = [.. Enumerable.Range(0, (VariantRecipeLookup.BatchSize * 2) + 7).Select(_ => Guid.NewGuid())];
        client.Recipes.Add(ids[0]);
        client.Recipes.Add(ids[^1]);

        IReadOnlySet<Guid>? found = await VariantRecipeLookup.FindAsync(client, ids, CancellationToken.None);

        Assert.Equal([VariantRecipeLookup.BatchSize, VariantRecipeLookup.BatchSize, 7], client.LookupCalls.Select(call => call.Length));
        Assert.Equal(2, found!.Count);
        Assert.Contains(ids[0], found);
        Assert.Contains(ids[^1], found);
    }

    [Fact]
    public async Task FindAsync_DuplicateIds_AreAskedAboutOnceAsync()
    {
        var client = new RecipeLookupCostingClient();
        Guid id = Guid.NewGuid();

        await VariantRecipeLookup.FindAsync(client, [id, id, id], CancellationToken.None);

        Assert.Equal([id], Assert.Single(client.LookupCalls));
    }

    [Fact]
    public async Task FindAsync_NoVariants_ReturnsAnEmptySetWithoutCallingTheServerAsync()
    {
        var client = new RecipeLookupCostingClient();

        IReadOnlySet<Guid>? found = await VariantRecipeLookup.FindAsync(client, [], CancellationToken.None);

        Assert.Empty(found!);
        Assert.Empty(client.LookupCalls);
    }

    [Fact]
    public async Task FindAsync_AnyBatchFails_ReturnsNullSoNoRecipeActionIsOfferedAsync()
    {
        var client = new RecipeLookupCostingClient { LookupFails = true };

        IReadOnlySet<Guid>? found = await VariantRecipeLookup.FindAsync(client, [Guid.NewGuid()], CancellationToken.None);

        Assert.Null(found);
    }
}
