namespace PenguinPlank.Domain.Marketing.Publishing;

/// <summary>Decides whether the bytes of a prepared image may be purged. Pure; the caller re-reads the references in its transaction.</summary>
/// <remarks>
/// <para>An image is Purgeable only when none of the reasons in <see cref="PurgeRetentionReason"/> applies. Every applicable reason is reported.</para>
/// <para>An Approved approval protects its image only through its job: with a job, the job reference governs; without one, the image is retained (fail closed).
/// Pending approvals always retain the image. Invalidated and Withdrawn approvals do not.</para>
/// <para>Only Published and Cancelled jobs are terminal. A Failed job stays non-terminal until the Owner cancels or resolves it.</para>
/// <para>
/// Retention boundary: a terminal job allows a purge when <c>now &gt;= terminalAt + retention</c> (inclusive). Exactly at the boundary
/// the image is purgeable; one tick before it is retained. With zero retention a terminal job allows a purge immediately.
/// A terminal job with no recorded terminal time is retained, because the retention clock cannot be evaluated.
/// </para>
/// <para>
/// A delivery link is unexpired while <c>now &lt; expiresAt</c>; at its expiry instant it no longer blocks.
/// With several terminal jobs the latest terminal time governs. Original photographs have no reference and are never evaluated here.
/// </para>
/// </remarks>
public static class PreparedImagePurgePolicy
{
    /// <summary>Evaluates whether the image may be purged.</summary>
    /// <param name="image">The image facts.</param>
    /// <param name="references">Every record that refers to the image.</param>
    /// <param name="now">The current instant.</param>
    /// <param name="retention">How long to keep the image after its latest terminal job. Must not be negative.</param>
    /// <returns>Purgeable, or Retained with every blocking reason.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="retention"/> is negative.</exception>
    public static PreparedImagePurgeResult Evaluate(
        PreparedImageFacts image,
        IReadOnlyList<ImageReference> references,
        DateTimeOffset now,
        TimeSpan retention)
    {
        ArgumentNullException.ThrowIfNull(image);
        ArgumentNullException.ThrowIfNull(references);
        ArgumentOutOfRangeException.ThrowIfLessThan(retention, TimeSpan.Zero);

        HashSet<PurgeRetentionReason> reasons = new();
        if (image.IsPurged)
        {
            reasons.Add(PurgeRetentionReason.AlreadyPurged);
        }

        foreach (ImageReference reference in references)
        {
            ArgumentNullException.ThrowIfNull(reference);
            AddReasons(reference, now, retention, reasons);
        }

        return reasons.Count == 0 ? PreparedImagePurgeResult.Purgeable() : PreparedImagePurgeResult.Retained(reasons);
    }

    private static void AddReasons(ImageReference reference, DateTimeOffset now, TimeSpan retention, HashSet<PurgeRetentionReason> reasons)
    {
        switch (reference.Kind)
        {
            case ImageReferenceKind.PublishJob:
                AddJobReasons(reference, now, retention, reasons);
                break;
            case ImageReferenceKind.Approval:
                AddApprovalReasons(reference, reasons);
                break;
            case ImageReferenceKind.DeliveryLink:
                if (reference.LinkExpiresAtUtc is not { } expiresAt || now < expiresAt)
                {
                    reasons.Add(PurgeRetentionReason.DeliveryLinkUnexpired);
                }

                break;
            case ImageReferenceKind.ActiveRetry:
                reasons.Add(PurgeRetentionReason.ActiveRetry);
                reasons.Add(PurgeRetentionReason.JobNotTerminal);
                break;
            default:
                reasons.Add(PurgeRetentionReason.OtherDependency);
                break;
        }
    }

    private static void AddApprovalReasons(ImageReference reference, HashSet<PurgeRetentionReason> reasons)
    {
        if (reference.ApprovalState == ApprovalState.Pending)
        {
            reasons.Add(PurgeRetentionReason.ApprovalPending);
        }
        else if (reference.ApprovalState == ApprovalState.Approved && reference.ApprovalHasAssociatedJob != true)
        {
            reasons.Add(PurgeRetentionReason.ApprovedWithoutJob);
        }
    }

    private static void AddJobReasons(ImageReference reference, DateTimeOffset now, TimeSpan retention, HashSet<PurgeRetentionReason> reasons)
    {
        switch (reference.JobStatus)
        {
            case PublishStatus.Published:
            case PublishStatus.Cancelled:
                if (reference.TerminalAtUtc is not { } terminalAt || now < terminalAt + retention)
                {
                    reasons.Add(PurgeRetentionReason.RetentionNotElapsed);
                }

                break;
            case PublishStatus.Failed:
                reasons.Add(PurgeRetentionReason.JobNotTerminal);
                break;
            case PublishStatus.PublishingOutcomeUnknown:
                reasons.Add(PurgeRetentionReason.JobNotTerminal);
                reasons.Add(PurgeRetentionReason.JobOutcomeUnknown);
                break;
            default:
                reasons.Add(PurgeRetentionReason.JobNotTerminal);
                reasons.Add(PurgeRetentionReason.ActiveJob);
                break;
        }
    }
}
