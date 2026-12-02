using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.CatalogImport;
using PenguinPlank.Domain.Common;

namespace PenguinPlank.Application.ShopifySync;

/// <summary>Creates a catalog import preview from CSV bytes through the existing import flow.</summary>
public interface IImportPreviewCreator
{
    /// <summary>Creates the preview.</summary>
    /// <param name="request">The preview request.</param>
    /// <param name="actor">The acting Owner.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The preview identifier, or the import flow's failure.</returns>
    Task<Result<Guid>> CreateAsync(CreateImportPreviewRequest request, ActorContext actor, CancellationToken cancellationToken);
}

/// <summary>The default <see cref="IImportPreviewCreator"/>: the existing <see cref="CreateImportPreviewUseCase"/>.</summary>
public sealed class ImportPreviewCreator : IImportPreviewCreator
{
    private readonly CreateImportPreviewUseCase _useCase;

    /// <summary>Creates the adapter.</summary>
    /// <param name="useCase">The import preview use case.</param>
    public ImportPreviewCreator(CreateImportPreviewUseCase useCase)
    {
        ArgumentNullException.ThrowIfNull(useCase);
        _useCase = useCase;
    }

    /// <inheritdoc />
    public Task<Result<Guid>> CreateAsync(
        CreateImportPreviewRequest request,
        ActorContext actor,
        CancellationToken cancellationToken)
    {
        return _useCase.ExecuteAsync(request, actor, cancellationToken);
    }
}
