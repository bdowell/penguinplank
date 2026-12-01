using PenguinPlank.Contracts.CatalogImport;
using PenguinPlank.Web.Api;

namespace PenguinPlank.Web.Catalog.Import;

/// <summary>
/// The state machine of the import page: Idle, Uploading, Reviewing, Confirming, Applying, Applied,
/// ApplyUnknown, and ApplyRejected. It holds no UI and makes no request; the page calls a transition
/// after each step and the transition refuses a move that is not allowed from the current state.
/// </summary>
/// <remarks>
/// One idempotency key is generated each time the Owner confirms an apply and stays in this state until
/// the apply ends. A retry after lost connectivity reuses that key and never creates another apply
/// (requirement 17.11).
/// </remarks>
public sealed class ImportPageState
{
    /// <summary>The number of steps shown in the step indicator: Upload, Review, Confirm, Result.</summary>
    public const int StepCount = 4;

    private readonly IIdempotencyKeyGenerator _keyGenerator;

    /// <summary>Creates the state in <see cref="ImportPageStatus.Idle"/>.</summary>
    /// <param name="keyGenerator">Supplies the idempotency key of each confirmed apply.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="keyGenerator"/> is <see langword="null"/>.</exception>
    public ImportPageState(IIdempotencyKeyGenerator keyGenerator)
    {
        ArgumentNullException.ThrowIfNull(keyGenerator);
        _keyGenerator = keyGenerator;
    }

    /// <summary>Gets the current state.</summary>
    public ImportPageStatus Status { get; private set; } = ImportPageStatus.Idle;

    /// <summary>Gets the current preview, or <see langword="null"/> when none exists.</summary>
    public ImportPreviewResponse? Preview { get; private set; }

    /// <summary>Gets the run shown after an apply, or <see langword="null"/>.</summary>
    public ImportRunResponse? Run { get; private set; }

    /// <summary>Gets a value indicating whether <see cref="Run"/> came from an earlier apply of the same preview.</summary>
    public bool IsExistingRun { get; private set; }

    /// <summary>Gets the idempotency key of the confirmed apply in progress or in doubt, or <see langword="null"/>.</summary>
    public string? ApplyKey { get; private set; }

    /// <summary>Gets the failure to explain, or <see langword="null"/>.</summary>
    public ImportFailure? Failure { get; private set; }

    /// <summary>Gets a short message about the last review action, or <see langword="null"/>.</summary>
    public string? Notice { get; private set; }

    /// <summary>Gets a value indicating whether <see cref="Notice"/> reports a problem.</summary>
    public bool NoticeIsError { get; private set; }

    /// <summary>Gets the zero-based step of the step indicator: 0 Upload, 1 Review, 2 Confirm, 3 Result.</summary>
    public int CurrentStep => Status switch
    {
        ImportPageStatus.Idle or ImportPageStatus.Uploading => 0,
        ImportPageStatus.Reviewing => 1,
        ImportPageStatus.Applied => 3,
        _ => 2,
    };

    /// <summary>
    /// Gets a value indicating whether the preview review is shown, read-only unless Reviewing. A rejected apply
    /// hides it, because the failure panel offers the next step.
    /// </summary>
    public bool ShowsReview => Preview is not null && Status is ImportPageStatus.Reviewing
        or ImportPageStatus.Confirming
        or ImportPageStatus.Applying
        or ImportPageStatus.ApplyUnknown;

    /// <summary>Gets a value indicating whether the Owner may change decisions and select rows.</summary>
    public bool CanEditDecisions => Status == ImportPageStatus.Reviewing;

    /// <summary>Gets a value indicating whether the confirmation dialog is shown.</summary>
    public bool IsConfirmationOpen => Status is ImportPageStatus.Confirming or ImportPageStatus.Applying;

    /// <summary>Gets a value indicating whether an apply request is in progress.</summary>
    public bool IsApplying => Status == ImportPageStatus.Applying;

    /// <summary>Gets a value indicating whether the Owner may leave the rejected apply and return to the review.</summary>
    public bool CanReturnToReview => Status == ImportPageStatus.ApplyRejected && Failure is { RequiresNewPreview: false };

    /// <summary>Gets whether the apply action is enabled for the current state and, if not, why (requirements 17.10, 17.15).</summary>
    public ImportApplyAvailability ApplyAvailability => Status switch
    {
        ImportPageStatus.Reviewing when Preview is not null => ImportApplyGate.Evaluate(Preview, isApplying: false),
        ImportPageStatus.Applying when Preview is not null => ImportApplyGate.Evaluate(Preview, isApplying: true),
        ImportPageStatus.Confirming => new ImportApplyAvailability(false, "Waiting for your confirmation."),
        ImportPageStatus.ApplyUnknown => new ImportApplyAvailability(false, "The result of the earlier apply is unknown. Retry it or look it up first."),
        _ => new ImportApplyAvailability(false, null),
    };

    /// <summary>Builds the apply request from the counts the Owner reviewed.</summary>
    /// <returns>The request, or <see langword="null"/> when there is no preview.</returns>
    public ApplyImportContract? BuildApplyRequest() => Preview is null
        ? null
        : new ApplyImportContract
        {
            ExpectedCreateRows = Preview.SelectedCreateCount,
            ExpectedUpdateRows = Preview.SelectedUpdateCount,
        };

    /// <summary>Starts an upload. Allowed only from Idle.</summary>
    /// <returns><see langword="true"/> when the state changed.</returns>
    public bool BeginUpload()
    {
        if (Status != ImportPageStatus.Idle)
        {
            return false;
        }

        Failure = null;
        Notice = null;
        Status = ImportPageStatus.Uploading;
        return true;
    }

    /// <summary>Records the preview returned by the upload.</summary>
    /// <param name="preview">The preview.</param>
    /// <returns><see langword="true"/> when the state changed.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="preview"/> is <see langword="null"/>.</exception>
    public bool CompleteUpload(ImportPreviewResponse preview)
    {
        ArgumentNullException.ThrowIfNull(preview);
        if (Status != ImportPageStatus.Uploading)
        {
            return false;
        }

        Preview = preview;
        Status = ImportPageStatus.Reviewing;
        return true;
    }

    /// <summary>Records a failed upload and returns to Idle.</summary>
    /// <param name="error">The error.</param>
    /// <returns><see langword="true"/> when the state changed.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="error"/> is <see langword="null"/>.</exception>
    public bool FailUpload(ApiError error)
    {
        ArgumentNullException.ThrowIfNull(error);
        if (Status != ImportPageStatus.Uploading)
        {
            return false;
        }

        Failure = ImportFailure.From(error);
        Status = ImportPageStatus.Idle;
        return true;
    }

    /// <summary>Replaces the preview after a decision update or a reload. Allowed while the review is shown.</summary>
    /// <param name="preview">The new preview, with its new <c>ETag</c>.</param>
    /// <returns><see langword="true"/> when the preview was replaced.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="preview"/> is <see langword="null"/>.</exception>
    public bool ReplacePreview(ImportPreviewResponse preview)
    {
        ArgumentNullException.ThrowIfNull(preview);
        if (Status != ImportPageStatus.Reviewing)
        {
            return false;
        }

        Preview = preview;
        return true;
    }

    /// <summary>Sets the message about the last review action.</summary>
    /// <param name="message">The message, or <see langword="null"/> to clear it.</param>
    /// <param name="isError">Whether the message reports a problem.</param>
    public void SetNotice(string? message, bool isError)
    {
        Notice = message;
        NoticeIsError = message is not null && isError;
    }

    /// <summary>
    /// Handles a failed review request. An expired preview returns to Idle with the reason; any other
    /// failure stays in review and is shown as a notice.
    /// </summary>
    /// <param name="error">The error.</param>
    /// <returns><see langword="true"/> when the preview is gone and the page returned to Idle.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="error"/> is <see langword="null"/>.</exception>
    public bool FailReview(ApiError error)
    {
        ArgumentNullException.ThrowIfNull(error);
        ImportFailure failure = ImportFailure.From(error);
        if (failure.Kind == ImportFailureKind.PreviewExpired && Status == ImportPageStatus.Reviewing)
        {
            Failure = failure;
            ClearPreview();
            Status = ImportPageStatus.Idle;
            return true;
        }

        SetNotice(failure.Detail ?? failure.Message, isError: true);
        return false;
    }

    /// <summary>Opens the confirmation. Allowed only from Reviewing when the apply gate is open.</summary>
    /// <returns><see langword="true"/> when the state changed.</returns>
    public bool RequestConfirmation()
    {
        if (Status != ImportPageStatus.Reviewing || !ApplyAvailability.CanApply)
        {
            return false;
        }

        Notice = null;
        Status = ImportPageStatus.Confirming;
        return true;
    }

    /// <summary>Closes the confirmation without sending anything.</summary>
    /// <returns><see langword="true"/> when the state changed.</returns>
    public bool CancelConfirmation()
    {
        if (Status != ImportPageStatus.Confirming)
        {
            return false;
        }

        Status = ImportPageStatus.Reviewing;
        return true;
    }

    /// <summary>Starts the apply after the Owner confirmed, generating the idempotency key for this apply.</summary>
    /// <returns><see langword="true"/> when the apply may be sent.</returns>
    public bool BeginApply()
    {
        if (Status != ImportPageStatus.Confirming)
        {
            return false;
        }

        ApplyKey = _keyGenerator.NewKey();
        Failure = null;
        Status = ImportPageStatus.Applying;
        return true;
    }

    /// <summary>Retries an apply whose result is unknown, with the same idempotency key.</summary>
    /// <returns><see langword="true"/> when the retry may be sent.</returns>
    public bool RetryApply()
    {
        if (Status != ImportPageStatus.ApplyUnknown || ApplyKey is null)
        {
            return false;
        }

        Status = ImportPageStatus.Applying;
        return true;
    }

    /// <summary>Records a successful apply.</summary>
    /// <param name="run">The import run.</param>
    /// <returns><see langword="true"/> when the state changed.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="run"/> is <see langword="null"/>.</exception>
    public bool CompleteApply(ImportRunResponse run)
    {
        ArgumentNullException.ThrowIfNull(run);
        if (Status != ImportPageStatus.Applying)
        {
            return false;
        }

        Run = run;
        IsExistingRun = false;
        ApplyKey = null;
        Status = ImportPageStatus.Applied;
        return true;
    }

    /// <summary>
    /// Records an apply that failed. A lost connection or a server failure leaves the result unknown and keeps
    /// the key for a retry; anything else is a rejection.
    /// </summary>
    /// <param name="error">The error.</param>
    /// <returns><see langword="true"/> when the state changed.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="error"/> is <see langword="null"/>.</exception>
    public bool FailApply(ApiError error)
    {
        ArgumentNullException.ThrowIfNull(error);
        if (Status != ImportPageStatus.Applying)
        {
            return false;
        }

        if (IsResultUnknown(error))
        {
            Failure = ImportFailure.From(error);
            Status = ImportPageStatus.ApplyUnknown;
            return true;
        }

        Failure = ImportFailure.From(error);
        ApplyKey = null;
        Status = ImportPageStatus.ApplyRejected;
        return true;
    }

    /// <summary>Shows a run found by a lookup, after an unknown result or an already-applied rejection.</summary>
    /// <param name="run">The run.</param>
    /// <returns><see langword="true"/> when the state changed.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="run"/> is <see langword="null"/>.</exception>
    public bool ShowExistingRun(ImportRunResponse run)
    {
        ArgumentNullException.ThrowIfNull(run);
        if (Status is not (ImportPageStatus.ApplyUnknown or ImportPageStatus.ApplyRejected))
        {
            return false;
        }

        Run = run;
        IsExistingRun = true;
        ApplyKey = null;
        Failure = null;
        Status = ImportPageStatus.Applied;
        return true;
    }

    /// <summary>Returns from a rejected apply that left the preview usable to the review.</summary>
    /// <returns><see langword="true"/> when the state changed.</returns>
    public bool ReturnToReview()
    {
        if (!CanReturnToReview)
        {
            return false;
        }

        Failure = null;
        Status = ImportPageStatus.Reviewing;
        return true;
    }

    /// <summary>Discards the preview and result and returns to Idle, to upload another file or create a new preview.</summary>
    /// <returns><see langword="true"/> when the state changed. A request in progress or in doubt blocks the reset.</returns>
    public bool Reset()
    {
        if (Status is ImportPageStatus.Uploading or ImportPageStatus.Applying or ImportPageStatus.ApplyUnknown)
        {
            return false;
        }

        ClearPreview();
        Run = null;
        IsExistingRun = false;
        Failure = null;
        Status = ImportPageStatus.Idle;
        return true;
    }

    private static bool IsResultUnknown(ApiError error) => error.Kind is ApiErrorKind.Connectivity
        or ApiErrorKind.Server
        or ApiErrorKind.Unexpected
        or ApiErrorKind.RateLimited;

    private void ClearPreview()
    {
        Preview = null;
        ApplyKey = null;
        Notice = null;
        NoticeIsError = false;
    }
}
