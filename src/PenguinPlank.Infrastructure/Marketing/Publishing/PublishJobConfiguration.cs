using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PenguinPlank.Domain.Marketing.Publishing;
namespace PenguinPlank.Infrastructure.Marketing.Publishing;
/// <summary>
/// EF Core mapping for <see cref="StoredPublishJob"/> (migration <c>AddSocialPublishing</c>). The job row is the only write
/// fence: the token and attempt id live here, and attempt rows are matched on id and job only.
/// </summary>
internal sealed class PublishJobConfiguration : IEntityTypeConfiguration<StoredPublishJob>
{
    public void Configure(EntityTypeBuilder<StoredPublishJob> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.ToTable("PublishJobs", table =>
        {
            table.HasTrigger(PublishingTriggers.JobGuard);
            table.HasTrigger(PublishingTriggers.JobNoDelete);
            table.HasTrigger(PublishingTriggers.JobLeaseAttempt);
            table.UseSqlOutputClause(false);
            table.HasCheckConstraint("CK_PublishJobs_Status", PublishingSchema.EnumCheck<PublishStatus>("Status"));
            table.HasCheckConstraint("CK_PublishJobs_HoldReason", PublishingSchema.EnumCheck<HoldReason>("HoldReason"));
            table.HasCheckConstraint("CK_PublishJobs_FencingToken", "[FencingToken] >= 0");
            table.HasCheckConstraint(
                "CK_PublishJobs_AttemptRequiresToken",
                $"[CurrentAttemptId] IS NULL OR ([FencingToken] > 0 AND [CurrentAttemptId] <> {PublishingSchema.EmptyGuidLiteral})");
            table.HasCheckConstraint(
                "CK_PublishJobs_HoldReasonMatchesStatus",
                "([Status] = 'Held' AND [HoldReason] IS NOT NULL) OR ([Status] <> 'Held' AND [HoldReason] IS NULL)");
            table.HasCheckConstraint(
                "CK_PublishJobs_LeasePair",
                "([ClaimedAtUtc] IS NULL AND [LeaseExpiresAtUtc] IS NULL) OR ([ClaimedAtUtc] IS NOT NULL AND [LeaseExpiresAtUtc] IS NOT NULL)");
            table.HasCheckConstraint(
                "CK_PublishJobs_PublishedHasRemoteReference",
                "[Status] <> 'Published' OR [RemotePostId] IS NOT NULL OR [RemotePostUrl] IS NOT NULL");
            table.HasCheckConstraint(
                "CK_PublishJobs_TerminalAtMatchesStatus",
                "([Status] IN ('Published', 'Cancelled') AND [TerminalAtUtc] IS NOT NULL) OR ([Status] NOT IN ('Published', 'Cancelled') AND [TerminalAtUtc] IS NULL)");
            table.HasCheckConstraint(
                "CK_PublishJobs_FailedAtMatchesStatus",
                "([Status] = 'Failed' AND [FailedAtUtc] IS NOT NULL) OR ([Status] <> 'Failed' AND [FailedAtUtc] IS NULL)");
        });
        builder.Property(job => job.Status).HasConversion<string>().HasMaxLength(32).UseOrdinalCollation().IsRequired();
        builder.Property(job => job.HoldReason).HasConversion<string>().HasMaxLength(32).UseOrdinalCollation();
        builder.Property(job => job.RemoteContainerId).HasColumnType("nvarchar(128)").UseOrdinalCollation();
        builder.Property(job => job.RemotePostId).HasColumnType("nvarchar(128)").UseOrdinalCollation();
        builder.Property(job => job.RemotePostUrl).HasColumnType("nvarchar(2048)").UseOrdinalCollation();
        builder.Property(job => job.ContainerReadyAtUtc).HasColumnType("datetimeoffset");
        builder.Property(job => job.FencingToken).HasColumnType("bigint").HasDefaultValue(0L).ValueGeneratedNever();
        builder.Property(job => job.ClaimedAtUtc).HasColumnType("datetimeoffset");
        builder.Property(job => job.LeaseExpiresAtUtc).HasColumnType("datetimeoffset");
        builder.Property(job => job.NextAttemptAtUtc).HasColumnType("datetimeoffset");
        builder.Property(job => job.FailedAtUtc).HasColumnType("datetimeoffset");
        builder.Property(job => job.TerminalAtUtc).HasColumnType("datetimeoffset");
        builder.Property(job => job.LastErrorRedacted).HasColumnType("nvarchar(2000)");
        builder.HasOne<StoredPublishApproval>().WithMany().HasForeignKey(job => job.ApprovalId);
        builder.HasIndex(job => job.ApprovalId).IsUnique().HasDatabaseName("UX_PublishJobs_ApprovalId");
        builder.HasIndex(job => new { job.Status, job.NextAttemptAtUtc }).HasDatabaseName("IX_PublishJobs_Status_NextAttemptAtUtc");
        builder.HasIndex(job => job.LeaseExpiresAtUtc).HasDatabaseName("IX_PublishJobs_LeaseExpiresAtUtc").HasFilter("[LeaseExpiresAtUtc] IS NOT NULL");
    }
}
