namespace PenguinPlank.Domain.Marketing.Publishing;

/// <summary>
/// Decides whether the platform's live publishing quota allows another publish. The numbers always come from the platform
/// read; this type holds no quota constant of its own.
/// </summary>
public static class PublishQuotaPolicy
{
    /// <summary>Evaluates a quota reading.</summary>
    /// <param name="quotaUsage">The platform's reported usage.</param>
    /// <param name="quotaTotal">The platform's reported total.</param>
    /// <param name="resetsAtUtc">When the quota window resets.</param>
    /// <returns>
    /// Unreadable when either number is negative. Exhausted when usage has reached or passed the total (including a total of zero).
    /// Otherwise Available with <c>quotaTotal - quotaUsage</c> remaining.
    /// </returns>
    public static PublishQuotaDecision Evaluate(int quotaUsage, int quotaTotal, DateTimeOffset resetsAtUtc)
    {
        if (quotaUsage < 0 || quotaTotal < 0)
        {
            return PublishQuotaDecision.Unreadable();
        }

        return quotaUsage >= quotaTotal
            ? PublishQuotaDecision.Exhausted(resetsAtUtc)
            : PublishQuotaDecision.Available(quotaTotal - quotaUsage);
    }
}
