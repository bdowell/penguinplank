namespace PenguinPlank.Infrastructure.Marketing.Publishing;
/// <summary>
/// Names of the database triggers of the social publishing tables. The trigger bodies live in migration
/// <c>AddSocialPublishing</c>; the names are declared on the EF model so EF stops using an <c>OUTPUT</c> clause on
/// these tables (SQL Server error 334).
/// </summary>
/// <remarks>
/// Error numbers raised by the triggers: 50001 append-only or never deleted, 50010 immutable column changed,
/// 50011 illegal state or outcome change, 50012 write-once column changed, 50013 approval lifecycle (D3),
/// 50014 job lease without a valid attempt, 50020 migration Down guard.
/// </remarks>
internal static class PublishingTriggers
{
    public const string ApprovalNoInsertApproved = "TR_PublishApprovals_NoInsertApproved";
    public const string ApprovalGuard = "TR_PublishApprovals_Guard";
    public const string ApprovalNoDelete = "TR_PublishApprovals_NoDelete";
    public const string JobGuard = "TR_PublishJobs_Guard";
    public const string JobNoDelete = "TR_PublishJobs_NoDelete";
    public const string JobLeaseAttempt = "TR_PublishJobs_LeaseAttempt";
    public const string AttemptGuard = "TR_PublishAttempts_Guard";
    public const string AttemptNoDelete = "TR_PublishAttempts_NoDelete";
    public const string PreparedImageGuard = "TR_PreparedImages_Guard";
    public const string PreparedImageNoDelete = "TR_PreparedImages_NoDelete";
    public const string EvidenceGuard = "TR_PublishEvidence_Guard";
    public const string EvidenceNoDelete = "TR_PublishEvidence_NoDelete";
    public const string AuditAppendOnly = "TR_PublishAuditEntries_AppendOnly";
}
