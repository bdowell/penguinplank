using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PenguinPlank.Domain.Marketing;
using PenguinPlank.Domain.Marketing.Publishing;
namespace PenguinPlank.Infrastructure.Marketing.Publishing;
/// <summary>
/// EF Core mapping for <see cref="StoredPublishApproval"/> (migration <c>AddSocialPublishing</c>). The approval lifecycle
/// is enforced by three triggers; the live-approval rule by a filtered unique index.
/// </summary>
internal sealed class PublishApprovalConfiguration : IEntityTypeConfiguration<StoredPublishApproval>
{
    public void Configure(EntityTypeBuilder<StoredPublishApproval> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.ToTable("PublishApprovals", table =>
        {
            table.HasTrigger(PublishingTriggers.ApprovalNoInsertApproved);
            table.HasTrigger(PublishingTriggers.ApprovalGuard);
            table.HasTrigger(PublishingTriggers.ApprovalNoDelete);
            table.UseSqlOutputClause(false);
            table.HasCheckConstraint("CK_PublishApprovals_Platform", PublishingSchema.EnumCheck<PublishingPlatform>("Platform"));
            table.HasCheckConstraint("CK_PublishApprovals_State", PublishingSchema.EnumCheck<ApprovalState>("State"));
            table.HasCheckConstraint("CK_PublishApprovals_FallbackOccurrence", PublishingSchema.EnumCheck<AmbiguousOccurrence>("FallbackOccurrence"));
            table.HasCheckConstraint("CK_PublishApprovals_PostIntent", PublishingSchema.EnumCheck<PostIntent>("PostIntent"));
            table.HasCheckConstraint("CK_PublishApprovals_ImageRemediationKind", PublishingSchema.EnumCheck<ImageRemediationKind>("ImageRemediationKind"));
            table.HasCheckConstraint("CK_PublishApprovals_SourceType", PublishingSchema.EnumCheck<SocialSourceType>("SourceType"));
            table.HasCheckConstraint("CK_PublishApprovals_InvalidatedTrigger", PublishingSchema.EnumCheck<InvalidationTrigger>("InvalidatedTrigger"));
            table.HasCheckConstraint("CK_PublishApprovals_PreparedImageSha256", PublishingSchema.Hex64Check("PreparedImageSha256"));
            table.HasCheckConstraint("CK_PublishApprovals_ContentHash", PublishingSchema.Hex64Check("ContentHash"));
            table.HasCheckConstraint(
                "CK_PublishApprovals_AcknowledgedWarningCodes",
                $"[AcknowledgedWarningCodes] COLLATE {PublishingSchema.OrdinalCollation} NOT LIKE '%[^A-Za-z,]%'");
            table.HasCheckConstraint(
                "CK_PublishApprovals_ApprovedAtMatchesState",
                "([State] = 'Pending' AND [ApprovedAtUtc] IS NULL) OR ([State] = 'Approved' AND [ApprovedAtUtc] IS NOT NULL) OR [State] IN ('Invalidated', 'Withdrawn')");
            table.HasCheckConstraint(
                "CK_PublishApprovals_InvalidatedTriggerMatchesState",
                "([State] = 'Invalidated' AND [InvalidatedTrigger] IS NOT NULL) OR ([State] <> 'Invalidated' AND [InvalidatedTrigger] IS NULL)");
        });
        builder.Property(approval => approval.Platform).HasConversion<string>().HasMaxLength(16).UseOrdinalCollation().IsRequired();
        builder.Property(approval => approval.State).HasConversion<string>().HasMaxLength(16).UseOrdinalCollation().IsRequired();
        builder.Property(approval => approval.Caption).HasColumnType("nvarchar(max)").IsRequired();
        builder.Property(approval => approval.PreparedImageSha256).HasColumnType("char(64)").UseOrdinalCollation().IsRequired();
        builder.Property(approval => approval.PlannedAtUtc).HasColumnType("datetimeoffset");
        builder.Property(approval => approval.PlannedLocalDateTime).HasColumnType("datetime2(7)");
        builder.Property(approval => approval.SchedulingZoneId).HasColumnType("nvarchar(64)").UseOrdinalCollation().IsRequired();
        builder.Property(approval => approval.FallbackOccurrence).HasConversion<string>().HasMaxLength(8).UseOrdinalCollation();
        builder.Property(approval => approval.PostIntent).HasConversion<string>().HasMaxLength(16).UseOrdinalCollation();
        builder.Property(approval => approval.ImageRemediationKind).HasConversion<string>().HasMaxLength(16).UseOrdinalCollation();
        builder.Property(approval => approval.ImageRemediationParameters).HasColumnType("nvarchar(200)").IsRequired();
        builder.Property(approval => approval.ImageConfirmedAtUtc).HasColumnType("datetimeoffset");
        builder.Property(approval => approval.SourceType).HasConversion<string>().HasMaxLength(16).UseOrdinalCollation().IsRequired();
        builder.Property(approval => approval.AcknowledgedWarningCodes).HasColumnType("nvarchar(1000)").UseOrdinalCollation().IsRequired();
        builder.Property(approval => approval.ContentHash).HasColumnType("char(64)").UseOrdinalCollation().IsRequired();
        builder.Property(approval => approval.InvalidationFingerprint).HasColumnType("nvarchar(max)").IsRequired();
        builder.Property(approval => approval.InvalidatedTrigger).HasConversion<string>().HasMaxLength(32).UseOrdinalCollation();
        builder.Property(approval => approval.ApprovedAtUtc).HasColumnType("datetimeoffset");
        builder.Property(approval => approval.StateChangedAtUtc).HasColumnType("datetimeoffset");
        builder.HasOne<SocialDraft>().WithMany().HasForeignKey(approval => approval.DraftId);
        builder.HasOne<StoredPreparedImage>().WithMany().HasForeignKey(approval => approval.PreparedImageId);
        builder.HasIndex(approval => new { approval.DraftId, approval.Platform })
            .IsUnique()
            .HasDatabaseName("UX_PublishApprovals_Live")
            .HasFilter("[State] IN ('Pending', 'Approved')");
        builder.HasIndex(approval => new { approval.DraftId, approval.Platform, approval.CreatedAtUtc })
            .HasDatabaseName("IX_PublishApprovals_DraftId_Platform");
        builder.HasIndex(approval => approval.PreparedImageId).HasDatabaseName("IX_PublishApprovals_PreparedImageId");
    }
}
