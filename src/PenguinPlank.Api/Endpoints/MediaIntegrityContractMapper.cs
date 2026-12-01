using PenguinPlank.Contracts.Media;
using PenguinPlank.Domain.Media;

namespace PenguinPlank.Api.Endpoints;

/// <summary>
/// Projects the domain <see cref="MediaIntegrityReport"/> onto its <see cref="MediaIntegrityResponse"/>
/// Contracts shape at the API boundary (requirement 8.7 / A6).
/// </summary>
/// <remarks>
/// A pure boundary translation with no I/O, tested directly. It exposes opaque storage keys and
/// counts only, never a filesystem path.
/// </remarks>
public static class MediaIntegrityContractMapper
{
    /// <summary>Projects a media integrity report onto its transport response.</summary>
    /// <param name="report">The domain report.</param>
    /// <returns>The versioned transport response.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="report"/> is <see langword="null"/>.</exception>
    public static MediaIntegrityResponse ToResponse(MediaIntegrityReport report)
    {
        ArgumentNullException.ThrowIfNull(report);

        return new MediaIntegrityResponse
        {
            IsClean = report.IsClean,
            MissingFileCount = report.MissingFileKeys.Count,
            OrphanFileCount = report.OrphanFileKeys.Count,
            MissingFileKeys = [.. report.MissingFileKeys],
            OrphanFileKeys = [.. report.OrphanFileKeys],
        };
    }
}
