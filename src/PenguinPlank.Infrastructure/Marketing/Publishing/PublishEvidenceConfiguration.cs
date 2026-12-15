using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
namespace PenguinPlank.Infrastructure.Marketing.Publishing;
/// <summary>
/// EF Core mapping for <see cref="StoredPublishEvidence"/> (migration <c>AddSocialPublishing</c>). There is deliberately no
/// foreign key to the prepared image: the evidence must outlive the image bytes and the image row.
/// </summary>
internal sealed class PublishEvidenceConfiguration : IEntityTypeConfiguration<StoredPublishEvidence>
{
    public void Configure(EntityTypeBuilder<StoredPublishEvidence> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.ToTable("PublishEvidence", table =>
        {
            table.HasTrigger(PublishingTriggers.EvidenceGuard);
            table.HasTrigger(PublishingTriggers.EvidenceNoDelete);
            table.UseSqlOutputClause(false);
            table.HasCheckConstraint("CK_PublishEvidence_ImageMimeType", "[ImageMimeType] = 'image/jpeg'");
            table.HasCheckConstraint("CK_PublishEvidence_ImageSha256", PublishingSchema.Hex64Check("ImageSha256"));
            table.HasCheckConstraint("CK_PublishEvidence_ApprovedContentHash", PublishingSchema.Hex64Check("ApprovedContentHash"));
            table.HasCheckConstraint("CK_PublishEvidence_ImageWidth", "[ImageWidth] > 0");
            table.HasCheckConstraint("CK_PublishEvidence_ImageHeight", "[ImageHeight] > 0");
            table.HasCheckConstraint("CK_PublishEvidence_ImageSizeBytes", "[ImageSizeBytes] > 0");
            table.HasCheckConstraint(
                "CK_PublishEvidence_PublicationPair",
                "([RemotePublicationId] IS NULL AND [PublishedAtUtc] IS NULL) OR ([RemotePublicationId] IS NOT NULL AND [PublishedAtUtc] IS NOT NULL)");
        });
        builder.Property(evidence => evidence.ImageSha256).HasColumnType("char(64)").UseOrdinalCollation().IsRequired();
        builder.Property(evidence => evidence.ImageSizeBytes).HasColumnType("bigint");
        builder.Property(evidence => evidence.ImageMimeType).HasColumnType("nvarchar(100)").UseOrdinalCollation().IsRequired();
        builder.Property(evidence => evidence.ApprovedContentHash).HasColumnType("char(64)").UseOrdinalCollation().IsRequired();
        builder.Property(evidence => evidence.RemotePublicationId).HasColumnType("nvarchar(128)").UseOrdinalCollation();
        builder.Property(evidence => evidence.PublishedAtUtc).HasColumnType("datetimeoffset");
        builder.HasOne<StoredPublishApproval>().WithMany().HasForeignKey(evidence => evidence.ApprovalId);
        builder.HasIndex(evidence => evidence.ApprovalId).IsUnique().HasDatabaseName("UX_PublishEvidence_ApprovalId");
    }
}
