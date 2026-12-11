using PenguinPlank.Application.Catalog.Persistence;

namespace PenguinPlank.Application.Catalog.UseCases;

/// <summary>Lists the wood species names for the catalog lookup.</summary>
public sealed class ListWoodSpeciesNamesUseCase
{
    private readonly IWoodSpeciesNameReader _reader;

    /// <summary>Creates the use case with its read boundary.</summary>
    /// <param name="reader">The wood species name reader.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="reader"/> is <see langword="null"/>.</exception>
    public ListWoodSpeciesNamesUseCase(IWoodSpeciesNameReader reader)
    {
        ArgumentNullException.ThrowIfNull(reader);

        _reader = reader;
    }

    /// <summary>Lists every wood species name, ordered by name.</summary>
    /// <param name="cancellationToken">A token to cancel the asynchronous operation.</param>
    /// <returns>The species names.</returns>
    public Task<IReadOnlyList<WoodSpeciesNameView>> ListAsync(CancellationToken cancellationToken) =>
        _reader.ListAsync(cancellationToken);
}
