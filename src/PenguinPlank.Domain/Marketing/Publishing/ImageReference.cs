namespace PenguinPlank.Domain.Marketing.Publishing;

/// <summary>A record that refers to a prepared image. Create it with one of the factory methods.</summary>
public sealed record ImageReference
{
    private ImageReference(
        ImageReferenceKind kind,
        PublishStatus? jobStatus = null,
        DateTimeOffset? terminalAtUtc = null,
        ApprovalState? approvalState = null,
        DateTimeOffset? linkExpiresAtUtc = null)
    {
        Kind = kind;
        JobStatus = jobStatus;
        TerminalAtUtc = terminalAtUtc;
        ApprovalState = approvalState;
        LinkExpiresAtUtc = linkExpiresAtUtc;
    }

    /// <summary>Gets the kind of referencing record.</summary>
    public ImageReferenceKind Kind { get; }

    /// <summary>Gets the job status when <see cref="Kind"/> is <see cref="ImageReferenceKind.PublishJob"/>.</summary>
    public PublishStatus? JobStatus { get; }

    /// <summary>Gets when the job reached Published or Cancelled, or <see langword="null"/> when unknown or not terminal.</summary>
    public DateTimeOffset? TerminalAtUtc { get; }

    /// <summary>Gets the approval state when <see cref="Kind"/> is <see cref="ImageReferenceKind.Approval"/>.</summary>
    public ApprovalState? ApprovalState { get; }

    /// <summary>Gets when the delivery link expires when <see cref="Kind"/> is <see cref="ImageReferenceKind.DeliveryLink"/>.</summary>
    public DateTimeOffset? LinkExpiresAtUtc { get; }

    /// <summary>Creates a reference from a publish job.</summary>
    /// <param name="status">The job status.</param>
    /// <param name="terminalAtUtc">When the job became Published or Cancelled. Ignored for other statuses.</param>
    /// <returns>The reference.</returns>
    public static ImageReference ForJob(PublishStatus status, DateTimeOffset? terminalAtUtc = null)
    {
        bool isTerminal = status is PublishStatus.Published or PublishStatus.Cancelled;
        return new ImageReference(ImageReferenceKind.PublishJob, jobStatus: status, terminalAtUtc: isTerminal ? terminalAtUtc : null);
    }

    /// <summary>Creates a reference from an approval.</summary>
    /// <param name="state">The approval state.</param>
    /// <returns>The reference.</returns>
    public static ImageReference ForApproval(ApprovalState state)
    {
        return new ImageReference(ImageReferenceKind.Approval, approvalState: state);
    }

    /// <summary>Creates a reference from a delivery link.</summary>
    /// <param name="expiresAtUtc">When the link expires. The link is expired when now is at or after this instant.</param>
    /// <returns>The reference.</returns>
    public static ImageReference ForDeliveryLink(DateTimeOffset expiresAtUtc)
    {
        return new ImageReference(ImageReferenceKind.DeliveryLink, linkExpiresAtUtc: expiresAtUtc);
    }

    /// <summary>Creates a reference from a queued or running retry.</summary>
    /// <returns>The reference.</returns>
    public static ImageReference ForActiveRetry()
    {
        return new ImageReference(ImageReferenceKind.ActiveRetry);
    }

    /// <summary>Creates a reference from any other retained dependency.</summary>
    /// <returns>The reference.</returns>
    public static ImageReference ForOtherDependency()
    {
        return new ImageReference(ImageReferenceKind.OtherDependency);
    }
}
