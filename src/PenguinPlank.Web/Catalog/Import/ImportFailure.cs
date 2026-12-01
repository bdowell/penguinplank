using PenguinPlank.Web.Api;

namespace PenguinPlank.Web.Catalog.Import;

/// <summary>A failure the import page explains: what happened, which rows are affected, and what to do next.</summary>
/// <param name="Kind">The kind of failure.</param>
/// <param name="Title">A short heading.</param>
/// <param name="Message">A plain explanation and the next step.</param>
/// <param name="Detail">The server's caller-safe detail, or <see langword="null"/>.</param>
/// <param name="Rows">The affected rows the server listed, possibly a subset.</param>
/// <param name="RowCount">The total number of affected rows the server reported.</param>
/// <param name="ExistingRunId">For <see cref="ImportFailureKind.AlreadyApplied"/>, the run that applied the preview.</param>
/// <param name="CorrelationId">The id the Owner can quote when asking for support.</param>
public sealed record ImportFailure(
    ImportFailureKind Kind,
    string Title,
    string Message,
    string? Detail,
    IReadOnlyList<ApiErrorRow> Rows,
    int RowCount,
    Guid? ExistingRunId,
    string? CorrelationId)
{
    /// <summary>The stable error code of a rejected file.</summary>
    public const string FileRejectedCode = "ImportFileRejected";

    /// <summary>The stable error code of an expired or unknown preview.</summary>
    public const string PreviewNotFoundCode = "ImportPreviewNotFound";

    /// <summary>The stable error code of a preview that no longer matches the catalog.</summary>
    public const string StalePreviewCode = "ImportStalePreview";

    /// <summary>The stable error code of an apply that was rolled back.</summary>
    public const string ApplyRejectedCode = "ImportApplyRejected";

    /// <summary>The stable error code of a preview that was already applied.</summary>
    public const string AlreadyAppliedCode = "ImportAlreadyApplied";

    /// <summary>Gets how many affected rows exist beyond those listed in <see cref="Rows"/>.</summary>
    public int UnlistedRowCount => Math.Max(0, RowCount - Rows.Count);

    /// <summary>
    /// Gets a value indicating whether the preview is no longer usable, so the Owner must create a new one
    /// (requirement 17.12).
    /// </summary>
    public bool RequiresNewPreview => Kind is ImportFailureKind.PreviewExpired
        or ImportFailureKind.StalePreview
        or ImportFailureKind.ApplyRejected
        or ImportFailureKind.AlreadyApplied;

    /// <summary>Describes an API error in the words the import page shows.</summary>
    /// <param name="error">The API error.</param>
    /// <returns>The failure to show.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="error"/> is <see langword="null"/>.</exception>
    public static ImportFailure From(ApiError error)
    {
        ArgumentNullException.ThrowIfNull(error);
        IReadOnlyList<ApiErrorRow> rows = error.Rows ?? [];
        string? detail = string.IsNullOrWhiteSpace(error.Detail) ? null : error.Detail;

        return error.ErrorCode switch
        {
            FileRejectedCode => new ImportFailure(
                ImportFailureKind.FileRejected,
                "The file could not be used",
                "Nothing was imported and nothing was stored. Fix the file and upload it again.",
                detail,
                [],
                0,
                null,
                error.CorrelationId),
            PreviewNotFoundCode => new ImportFailure(
                ImportFailureKind.PreviewExpired,
                "The preview has expired",
                "Previews are kept for a limited time. Nothing was applied. Upload the file again to create a new preview.",
                null,
                [],
                0,
                null,
                error.CorrelationId),
            StalePreviewCode => new ImportFailure(
                ImportFailureKind.StalePreview,
                "The catalog changed after this preview",
                "Nothing was applied. The rows below no longer match the catalog. Create a new preview to see the current differences.",
                null,
                rows,
                Math.Max(error.RowCount, rows.Count),
                null,
                error.CorrelationId),
            ApplyRejectedCode => new ImportFailure(
                ImportFailureKind.ApplyRejected,
                "The import was rolled back",
                "Nothing was changed. The rows below could not be applied. Create a new preview after you correct the cause.",
                detail,
                rows,
                Math.Max(error.RowCount, rows.Count),
                null,
                error.CorrelationId),
            AlreadyAppliedCode => new ImportFailure(
                ImportFailureKind.AlreadyApplied,
                "This preview was already applied",
                "Nothing more was changed. The earlier import run is shown when it can be loaded.",
                detail,
                [],
                0,
                FindRunId(detail),
                error.CorrelationId),
            _ => new ImportFailure(
                ImportFailureKind.Other,
                error.Title,
                detail ?? "The request did not succeed.",
                null,
                [],
                0,
                null,
                error.CorrelationId),
        };
    }

    /// <summary>Finds the first identifier in a server message, such as the run named by an already-applied failure.</summary>
    /// <param name="message">The message, or <see langword="null"/>.</param>
    /// <returns>The identifier, or <see langword="null"/> when the message holds none.</returns>
    public static Guid? FindRunId(string? message)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            return null;
        }

        char[] separators = [' ', '.', ',', ';', ':', '(', ')', '\'', '"'];
        foreach (string token in message.Split(separators, StringSplitOptions.RemoveEmptyEntries))
        {
            if (Guid.TryParse(token, out Guid id))
            {
                return id;
            }
        }

        return null;
    }
}
