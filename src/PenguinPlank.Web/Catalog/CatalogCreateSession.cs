using PenguinPlank.Web.Api;

namespace PenguinPlank.Web.Catalog;

/// <summary>Sends one create request to the API.</summary>
/// <typeparam name="TRequest">The request contract.</typeparam>
/// <param name="request">The record to create.</param>
/// <param name="idempotencyKey">The key to send with the request.</param>
/// <param name="cancellationToken">The cancellation token.</param>
/// <returns>The outcome of the call, carrying the created record's id.</returns>
public delegate Task<ApiResult<CreatedResource>> CatalogCreateSender<in TRequest>(
    TRequest request,
    string idempotencyKey,
    CancellationToken cancellationToken);

/// <summary>
/// Tracks one create of a catalog record: connectivity loss, server failure, and
/// idempotency-key reuse (requirements 14.4, 14.6, 15.7, 16.6).
/// </summary>
/// <remarks>
/// No create is ever queued. After a connectivity or server failure the session keeps the failed
/// request and its idempotency key, and reuses that key only when the user explicitly submits an
/// identical request. Any other submit gets a new key. The session never clears the request, so
/// the page keeps the entered values after every failure.
/// </remarks>
/// <typeparam name="TRequest">The request contract; it needs value equality, as a record has.</typeparam>
public sealed class CatalogCreateSession<TRequest>
    where TRequest : class
{
    private readonly IIdempotencyKeyGenerator _keyGenerator;
    private PendingCreate? _pending;

    /// <summary>Initializes a new instance of the <see cref="CatalogCreateSession{TRequest}"/> class.</summary>
    /// <param name="keyGenerator">Supplies idempotency keys.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="keyGenerator"/> is <see langword="null"/>.</exception>
    public CatalogCreateSession(IIdempotencyKeyGenerator keyGenerator)
    {
        ArgumentNullException.ThrowIfNull(keyGenerator);
        _keyGenerator = keyGenerator;
    }

    /// <summary>Gets the current status.</summary>
    public CatalogCreateStatus Status { get; private set; } = CatalogCreateStatus.Editing;

    /// <summary>Gets the failure from the last submit, when there was one.</summary>
    public ApiError? Error { get; private set; }

    /// <summary>Gets the id of the created record after a successful submit.</summary>
    public Guid? CreatedId { get; private set; }

    /// <summary>Gets the last submitted request, which the page keeps showing after a failure.</summary>
    public TRequest? LastRequest { get; private set; }

    /// <summary>Gets the idempotency key a resubmit would reuse, or <see langword="null"/> when none is held.</summary>
    public string? PendingIdempotencyKey => _pending?.Key;

    /// <summary>Gets a value indicating whether a submit is allowed now.</summary>
    public bool CanSubmit => Status is not (CatalogCreateStatus.Saving or CatalogCreateStatus.Created);

    /// <summary>Gets a value indicating whether the last create was not saved.</summary>
    public bool HasUnsavedCreate => Status is CatalogCreateStatus.Unsaved or CatalogCreateStatus.Rejected;

    /// <summary>Gets the text to show for the current status, or <see langword="null"/> when there is nothing to report.</summary>
    public string? Message => Status switch
    {
        CatalogCreateStatus.Saving => "Saving…",
        CatalogCreateStatus.Created => "Created.",
        _ => Error is null ? null : CatalogMessages.Describe(Error),
    };

    /// <summary>Submits a create.</summary>
    /// <param name="request">The record to create.</param>
    /// <param name="sender">Sends the request through the API client.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns><see langword="true"/> when the server confirmed the create; otherwise <see langword="false"/>.</returns>
    /// <exception cref="ArgumentNullException">Thrown when an argument is <see langword="null"/>.</exception>
    public async Task<bool> SubmitAsync(TRequest request, CatalogCreateSender<TRequest> sender, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(sender);

        if (!CanSubmit)
        {
            return false;
        }

        PendingCreate attempt = _pending is not null && _pending.Request.Equals(request)
            ? _pending
            : new PendingCreate(request, _keyGenerator.NewKey());

        LastRequest = request;
        Status = CatalogCreateStatus.Saving;
        Error = null;

        ApiResult<CreatedResource> result;
        try
        {
            result = await sender(request, attempt.Key, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // The outcome is unknown, so keep the key for an explicit resubmit.
            _pending = attempt;
            Status = CatalogCreateStatus.Unsaved;
            throw;
        }

        if (result.IsSuccess && result.Value is not null)
        {
            _pending = null;
            CreatedId = result.Value.Id;
            Status = CatalogCreateStatus.Created;
            return true;
        }

        // A success without a body leaves the outcome unknown, so it is treated as unexpected.
        ApiError error = result.Error ?? new ApiError(ApiErrorKind.Unexpected, null, null, "Unexpected result", null, null);
        Error = error;
        Status = error.Kind is ApiErrorKind.Connectivity or ApiErrorKind.Server
            ? CatalogCreateStatus.Unsaved
            : CatalogCreateStatus.Rejected;

        // After a lost connection or a server failure the request may have been applied, so keep
        // its key for an explicit resubmit. Any other answer means it was not applied.
        _pending = result.IsSuccess || error.Kind is ApiErrorKind.Connectivity or ApiErrorKind.Server ? attempt : null;
        return false;
    }

    private sealed record PendingCreate(TRequest Request, string Key);
}
