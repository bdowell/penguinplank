using System.Globalization;
using PenguinPlank.Application.Idempotency;
using PenguinPlank.Domain.Common;

namespace PenguinPlank.Application.Sales;

/// <summary>
/// Stores and replays the outcome of a reconciliation command under its idempotency key. A success stores its
/// identifier, and a rejection stores its error code, so a retry returns the original result without a second write.
/// </summary>
internal static class ReconciliationCommandReplay
{
    private const string RejectedPrefix = "rejected:";

    /// <summary>Builds the reference stored for a command outcome.</summary>
    public static ResultRef ToReference(Result<Guid> result) =>
        result.IsSuccess
            ? new ResultRef(result.Value.ToString("D", CultureInfo.InvariantCulture))
            : new ResultRef(RejectedPrefix + result.Error.Code);

    /// <summary>Rebuilds the outcome of the original command from its stored reference.</summary>
    public static Result<Guid> Replay(ResultRef? stored)
    {
        string text = stored?.Value ?? string.Empty;
        if (text.StartsWith(RejectedPrefix, StringComparison.Ordinal))
        {
            ErrorCode code = Enum.TryParse(text[RejectedPrefix.Length..], out ErrorCode parsed) && parsed != ErrorCode.None
                ? parsed
                : ErrorCode.Validation;
            return Result.Failure<Guid>(code, "The original request with this idempotency key was rejected.");
        }

        return Guid.TryParse(text, out Guid identifier)
            ? Result.Success(identifier)
            : Result.Failure<Guid>(
                ErrorCode.Validation,
                "The stored result of the original request cannot be replayed.");
    }
}
