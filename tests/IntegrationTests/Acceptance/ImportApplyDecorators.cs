using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.Catalog;
using PenguinPlank.Application.CatalogImport;
using PenguinPlank.Domain.Catalog.Import;
using PenguinPlank.Domain.Common;

namespace IntegrationTests.Acceptance;

/// <summary>
/// A catalog writer that forwards to the real writer and lets a test act just before the Nth variant is created: it
/// can fail the row, or run a side effect such as a concurrent insert of the same SKU. Everything else is real.
/// </summary>
internal sealed class InterceptingCatalogWriter : ICatalogWriter
{
    private readonly ICatalogWriter _inner;
    private int _variantCreates;

    public InterceptingCatalogWriter(ICatalogWriter inner)
    {
        ArgumentNullException.ThrowIfNull(inner);
        _inner = inner;
    }

    /// <summary>Gets or sets the hook called before each variant create with its request and 1-based ordinal; a non-null result replaces the real create.</summary>
    public Func<CreateVariantRequest, int, Task<Result<Guid>?>>? BeforeCreateVariantAsync { get; set; }

    /// <summary>
    /// Gets or sets the hook awaited before each product create. An apply has finished reading the catalog and has not
    /// yet written anything at this point, so two applies can meet here without either holding locks the other needs.
    /// </summary>
    public Func<Task>? BeforeCreateProductAsync { get; set; }

    public async Task<Result<Guid>> CreateProductAsync(CreateProductRequest request, ActorContext actor, CancellationToken cancellationToken)
    {
        if (BeforeCreateProductAsync is not null)
        {
            await BeforeCreateProductAsync();
        }

        return await _inner.CreateProductAsync(request, actor, cancellationToken);
    }

    public Task<Result> UpdateProductAsync(UpdateProductRequest request, ActorContext actor, CancellationToken cancellationToken) =>
        _inner.UpdateProductAsync(request, actor, cancellationToken);

    public async Task<Result<Guid>> CreateVariantAsync(CreateVariantRequest request, ActorContext actor, CancellationToken cancellationToken)
    {
        int ordinal = Interlocked.Increment(ref _variantCreates);
        if (BeforeCreateVariantAsync is not null)
        {
            Result<Guid>? replacement = await BeforeCreateVariantAsync(request, ordinal);
            if (replacement is not null)
            {
                return replacement;
            }
        }

        return await _inner.CreateVariantAsync(request, actor, cancellationToken);
    }

    public Task<Result> UpdateVariantAsync(UpdateVariantRequest request, ActorContext actor, CancellationToken cancellationToken) =>
        _inner.UpdateVariantAsync(request, actor, cancellationToken);

    public Task<Result<Guid>> CreatePieceAsync(CreatePieceRequest request, ActorContext actor, CancellationToken cancellationToken) =>
        _inner.CreatePieceAsync(request, actor, cancellationToken);

    public Task<Result> PublishAsync(PublicationTransitionRequest request, ActorContext actor, CancellationToken cancellationToken) =>
        _inner.PublishAsync(request, actor, cancellationToken);

    public Task<Result> WithdrawAsync(PublicationTransitionRequest request, ActorContext actor, CancellationToken cancellationToken) =>
        _inner.WithdrawAsync(request, actor, cancellationToken);

    public Task<Result> ArchiveAsync(CatalogRef target, ActorContext actor, CancellationToken cancellationToken) =>
        _inner.ArchiveAsync(target, actor, cancellationToken);

    public Task<Result> UnarchiveAsync(CatalogRef target, ActorContext actor, CancellationToken cancellationToken) =>
        _inner.UnarchiveAsync(target, actor, cancellationToken);

    public Task<Result> SetWoodCompositionAsync(SetWoodCompositionRequest request, ActorContext actor, CancellationToken cancellationToken) =>
        _inner.SetWoodCompositionAsync(request, actor, cancellationToken);
}

/// <summary>
/// A preview store that forwards to the real store and lets a test act before the claim or fail the final step of the
/// apply (marking the preview applied), which runs after every catalog row and audit entry has been written.
/// </summary>
internal sealed class InterceptingImportPreviewStore : IImportPreviewStore
{
    private readonly IImportPreviewStore _inner;

    public InterceptingImportPreviewStore(IImportPreviewStore inner)
    {
        ArgumentNullException.ThrowIfNull(inner);
        _inner = inner;
    }

    /// <summary>Gets or sets the hook awaited before each claim attempt.</summary>
    public Func<Task>? BeforeClaimAsync { get; set; }

    /// <summary>Gets or sets the exception thrown instead of marking the preview applied.</summary>
    public Exception? FailMarkApplied { get; set; }

    public Task<Guid> SaveAsync(NewImportPreview preview, CancellationToken cancellationToken) =>
        _inner.SaveAsync(preview, cancellationToken);

    public Task<StoredImportPreview?> GetAsync(Guid previewId, CancellationToken cancellationToken) =>
        _inner.GetAsync(previewId, cancellationToken);

    public Task<ImportContent?> GetContentAsync(Guid previewId, CancellationToken cancellationToken) =>
        _inner.GetContentAsync(previewId, cancellationToken);

    public Task<ImportPlan?> GetPlanAsync(Guid previewId, CancellationToken cancellationToken) =>
        _inner.GetPlanAsync(previewId, cancellationToken);

    public Task<Result> SaveDecisionsAsync(
        Guid previewId,
        string expectedVersion,
        ImportDecisions decisions,
        ImportPlan plan,
        CancellationToken cancellationToken) =>
        _inner.SaveDecisionsAsync(previewId, expectedVersion, decisions, plan, cancellationToken);

    public async Task<bool> TryClaimForApplyAsync(Guid previewId, DateTimeOffset nowUtc, CancellationToken cancellationToken)
    {
        if (BeforeClaimAsync is not null)
        {
            await BeforeClaimAsync();
        }

        return await _inner.TryClaimForApplyAsync(previewId, nowUtc, cancellationToken);
    }

    public Task MarkAppliedAsync(Guid previewId, Guid runId, CancellationToken cancellationToken)
    {
        if (FailMarkApplied is not null)
        {
            throw FailMarkApplied;
        }

        return _inner.MarkAppliedAsync(previewId, runId, cancellationToken);
    }

    public Task<int> PurgeExpiredAsync(DateTimeOffset nowUtc, int batchSize, CancellationToken cancellationToken) =>
        _inner.PurgeExpiredAsync(nowUtc, batchSize, cancellationToken);
}

/// <summary>
/// Releases every participant only once all of them have arrived, so a test can hold two concurrent applies at the same
/// point of their transactions. The wait is bounded so a missing participant fails the test instead of hanging it.
/// </summary>
internal sealed class AsyncRendezvous
{
    // Shorter than the 30 second SQL command timeout, so a participant blocked in SQL fails here first and clearly.
    private static readonly TimeSpan s_timeout = TimeSpan.FromSeconds(20);

    private readonly string _name;

    private readonly TaskCompletionSource _everyoneArrived = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly int _participants;
    private int _remaining;

    public AsyncRendezvous(int participants, string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        _remaining = participants;
        _name = name;
        _participants = participants;
    }

    public async Task ArriveAsync()
    {
        if (Interlocked.Decrement(ref _remaining) == 0)
        {
            _everyoneArrived.TrySetResult();
        }

        try
        {
            await _everyoneArrived.Task.WaitAsync(s_timeout);
        }
        catch (TimeoutException)
        {
            throw new TimeoutException(
                $"Rendezvous '{_name}' timed out after {s_timeout.TotalSeconds:0} s: {Math.Max(_remaining, 0)} of {_participants} participants never arrived. "
                + "The missing participant is probably blocked or has failed before reaching this point; see the other apply's outcome.");
        }
    }
}
