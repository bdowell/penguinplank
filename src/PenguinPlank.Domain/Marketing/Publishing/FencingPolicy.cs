namespace PenguinPlank.Domain.Marketing.Publishing;

/// <summary>Decides whether a write from a worker is still current. A stale worker's writes are rejected.</summary>
public static class FencingPolicy
{
    /// <summary>
    /// Returns <see langword="true"/> only when both the fencing token and the attempt id equal the job's current values and all four
    /// values are initialised. A fencing token of zero or less, or an attempt id of <see cref="Guid.Empty"/>, is uninitialised on either
    /// side; two matching uninitialised values never authorise an outcome write.
    /// </summary>
    /// <param name="currentFencingToken">The job's current fencing token.</param>
    /// <param name="currentAttemptId">The job's current attempt id.</param>
    /// <param name="presentedToken">The fencing token the writer presented.</param>
    /// <param name="presentedAttemptId">The attempt id the writer presented.</param>
    /// <returns><see langword="true"/> when the write is accepted.</returns>
    public static bool Accept(long currentFencingToken, Guid currentAttemptId, long presentedToken, Guid presentedAttemptId)
    {
        if (currentFencingToken <= 0 || presentedToken <= 0 || currentAttemptId == Guid.Empty || presentedAttemptId == Guid.Empty)
        {
            return false;
        }

        return currentFencingToken == presentedToken && currentAttemptId == presentedAttemptId;
    }
}
