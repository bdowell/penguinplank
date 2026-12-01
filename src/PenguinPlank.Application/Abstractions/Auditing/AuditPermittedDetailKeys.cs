namespace PenguinPlank.Application.Abstractions.Auditing;

/// <summary>
/// The closed set of detail keys an <see cref="AuditChange"/> may carry. Anything outside this
/// list is rejected so audit summaries cannot accumulate arbitrary or sensitive values.
/// </summary>
public static class AuditPermittedDetailKeys
{
    /// <summary>The identifier of the import run.</summary>
    public const string ImportRunId = "ImportRunId";

    /// <summary>The variant name before an update.</summary>
    public const string VariantNameOld = "VariantName.Old";

    /// <summary>The variant name after an update.</summary>
    public const string VariantNameNew = "VariantName.New";

    /// <summary>The uploaded file name.</summary>
    public const string FileName = "FileName";

    /// <summary>The SHA-256 of the uploaded file.</summary>
    public const string FileSha256 = "FileSha256";

    /// <summary>Row or outcome counts.</summary>
    public const string Counts = "Counts";

    /// <summary>A stable error code.</summary>
    public const string ErrorCode = "ErrorCode";

    /// <summary>The integration connection identifier.</summary>
    public const string ConnectionId = "ConnectionId";

    /// <summary>The product handle.</summary>
    public const string Handle = "Handle";

    /// <summary>The variant SKU.</summary>
    public const string Sku = "Sku";

    /// <summary>The user who created the preview, recorded on an import run applied by a different Owner.</summary>
    public const string PreviewCreatedBy = "PreviewCreatedBy";

    private static readonly HashSet<string> s_allowed = new(System.StringComparer.Ordinal)
    {
        ImportRunId,
        VariantNameOld,
        VariantNameNew,
        FileName,
        FileSha256,
        Counts,
        ErrorCode,
        ConnectionId,
        Handle,
        Sku,
        PreviewCreatedBy,
    };

    /// <summary>Gets the allowlisted keys.</summary>
    public static IReadOnlyCollection<string> All => s_allowed;

    /// <summary>Returns whether <paramref name="key"/> is an allowlisted detail key (case-sensitive).</summary>
    /// <param name="key">The key to test.</param>
    /// <returns><see langword="true"/> when the key is allowed.</returns>
    public static bool IsAllowed(string? key)
    {
        return key is not null && s_allowed.Contains(key);
    }
}
