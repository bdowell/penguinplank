using PenguinPlank.Application.Catalog.Persistence;
using PenguinPlank.Application.Catalog.UseCases;

namespace UnitTests.Catalog.UseCases;

/// <summary>Behavior of <see cref="ListWoodSpeciesNamesUseCase"/> against a hand-written reader.</summary>
public sealed class ListWoodSpeciesNamesUseCaseTests
{
    [Fact]
    public async Task ListAsync_ReaderHasSpecies_ReturnsReaderResultAsync()
    {
        var expected = new List<WoodSpeciesNameView>
        {
            new(Guid.NewGuid(), "Cherry", false),
            new(Guid.NewGuid(), "Walnut", true),
        }.AsReadOnly();
        var reader = new FakeWoodSpeciesNameReader(expected);
        var useCase = new ListWoodSpeciesNamesUseCase(reader);

        IReadOnlyList<WoodSpeciesNameView> result = await useCase.ListAsync(CancellationToken.None);

        Assert.Equal(expected, result);
    }

    [Fact]
    public async Task ListAsync_TokenSupplied_PassesTokenToReaderAsync()
    {
        using var source = new CancellationTokenSource();
        var reader = new FakeWoodSpeciesNameReader([]);
        var useCase = new ListWoodSpeciesNamesUseCase(reader);

        await useCase.ListAsync(source.Token);

        Assert.Equal(source.Token, reader.ReceivedToken);
    }

    [Fact]
    public void Constructor_NullReader_Throws()
    {
        Assert.Throws<ArgumentNullException>(() => new ListWoodSpeciesNamesUseCase(null!));
    }

    private sealed class FakeWoodSpeciesNameReader : IWoodSpeciesNameReader
    {
        private readonly IReadOnlyList<WoodSpeciesNameView> _result;

        public FakeWoodSpeciesNameReader(IReadOnlyList<WoodSpeciesNameView> result)
        {
            _result = result;
        }

        public CancellationToken ReceivedToken { get; private set; }

        public Task<IReadOnlyList<WoodSpeciesNameView>> ListAsync(CancellationToken cancellationToken)
        {
            ReceivedToken = cancellationToken;
            return Task.FromResult(_result);
        }
    }
}
