using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PenguinPlank.Domain.Marketing;

namespace PenguinPlank.Infrastructure.Marketing;

/// <summary>
/// EF Core mapping for <see cref="SocialDraft"/> (migration <c>AddSocialDrafts</c>).
/// </summary>
/// <remarks>
/// Enums are stored as their member names and guarded by named check constraints. <c>VariantId</c>
/// and <c>SourceId</c> have no foreign key: the source is read, not owned, and may be deleted while
/// the draft remains (the planner then shows a SourceMissing warning).
/// </remarks>
internal sealed class SocialDraftConfiguration : IEntityTypeConfiguration<SocialDraft>
{
    public void Configure(EntityTypeBuilder<SocialDraft> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("SocialDrafts", table =>
        {
            table.HasCheckConstraint(
                "CK_SocialDrafts_SourceType",
                "[SourceType] IN ('Event', 'Product', 'Variant', 'Batch')");
            table.HasCheckConstraint(
                "CK_SocialDrafts_Template",
                "[Template] IN ('MarketAnnouncement', 'ProductRestock', 'BehindTheScenes')");
            table.HasCheckConstraint(
                "CK_SocialDrafts_FacebookStatus",
                "[FacebookStatus] IN ('Draft', 'Scheduled', 'Published')");
            table.HasCheckConstraint(
                "CK_SocialDrafts_InstagramStatus",
                "[InstagramStatus] IN ('Draft', 'Scheduled', 'Published')");
        });

        builder.Property(draft => draft.SourceType)
            .HasConversion<string>()
            .HasMaxLength(16)
            .IsRequired();

        builder.Property(draft => draft.Template)
            .HasConversion<string>()
            .HasMaxLength(32)
            .IsRequired();

        builder.Property(draft => draft.SourceLabel)
            .HasMaxLength(200)
            .IsRequired();

        builder.Property(draft => draft.TargetDate)
            .HasColumnType("date");

        builder.Property(draft => draft.FacebookCaption)
            .HasColumnType("nvarchar(max)")
            .IsRequired();

        builder.Property(draft => draft.InstagramCaption)
            .HasColumnType("nvarchar(max)")
            .IsRequired();

        builder.Property(draft => draft.FacebookStatus)
            .HasConversion<string>()
            .HasMaxLength(16)
            .IsRequired();

        builder.Property(draft => draft.InstagramStatus)
            .HasConversion<string>()
            .HasMaxLength(16)
            .IsRequired();

        builder.Property(draft => draft.FacebookPostUrl)
            .HasMaxLength(2048);

        builder.Property(draft => draft.InstagramPostUrl)
            .HasMaxLength(2048);

        builder.Property(draft => draft.FactsSnapshot)
            .HasColumnType("nvarchar(max)")
            .IsRequired();

        builder.HasIndex(draft => new { draft.TargetDate, draft.UpdatedAtUtc });
        builder.HasIndex(draft => new { draft.SourceType, draft.SourceId });
    }
}
