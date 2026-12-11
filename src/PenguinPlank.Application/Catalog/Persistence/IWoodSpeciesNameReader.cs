namespace PenguinPlank.Application.Catalog.Persistence;

/// <summary>
/// The narrow read boundary that lists wood species names. It exposes no price data.
/// </summary>
public interface IWoodSpeciesNameReader
{
    /// <summary>Lists every wood species (active and archived) ordered by name.</summary>
    /// <param name="cancellationToken">A token to cancel the asynchronous operation.</param>
    /// <returns>The species names, ordered by name.</returns>
    Task<IReadOnlyList<WoodSpeciesNameView>> ListAsync(CancellationToken cancellationToken);
}
