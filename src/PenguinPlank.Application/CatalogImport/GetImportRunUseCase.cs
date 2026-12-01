using PenguinPlank.Application.Abstractions;
using PenguinPlank.Domain.Common;

namespace PenguinPlank.Application.CatalogImport;

/// <summary>
/// Reads a stored import run by identifier, so a client that lost its connection during an apply can
/// learn the outcome (requirement 9.1). Only an Owner may read a run.
/// </summary>
public sealed class GetImportRunUseCase
{
    private readonly IImportRunStore _runStore;

    /// <summary>Creates the use case with its injected boundary.</summary>
    /// <param name="runStore">Reads stored runs.</param>
    /// <exception cref="ArgumentNullException"><paramref name="runStore"/> is <see langword="null"/>.</exception>
    public GetImportRunUseCase(IImportRunStore runStore)
    {
        ArgumentNullException.ThrowIfNull(runStore);
        _runStore = runStore;
    }

    /// <summary>Reads one run.</summary>
    /// <param name="runId">The run identifier.</param>
    /// <param name="actor">The authenticated actor.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// The run, or a failure: <see cref="ErrorCode.Forbidden"/> for a non-Owner, or
    /// <see cref="ErrorCode.ImportPreviewNotFound"/> when no run has that identifier.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="actor"/> is <see langword="null"/>.</exception>
    public async Task<Result<ImportRunRecord>> ExecuteAsync(Guid runId, ActorContext actor, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        cancellationToken.ThrowIfCancellationRequested();

        Result owner = ImportPreviewAccess.CheckOwner(actor);
        if (owner.IsFailure)
        {
            return Result.Failure<ImportRunRecord>(owner.Error);
        }

        ImportRunRecord? run = await _runStore.GetAsync(runId, cancellationToken).ConfigureAwait(false);
        return run is null
            ? Result.Failure<ImportRunRecord>(ErrorCode.ImportPreviewNotFound, "The import run was not found.")
            : Result.Success(run);
    }
}
