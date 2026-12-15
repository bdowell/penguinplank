using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
namespace PenguinPlank.Infrastructure.Marketing.Publishing;
/// <summary>EF Core mapping for <see cref="StoredPreparedImage"/> (migration <c>AddSocialPublishing</c>).</summary>
internal sealed class PreparedImageConfiguration : IEntityTypeConfiguration<StoredPreparedImage>
{
    public void Configure(EntityTypeBuilder<StoredPreparedImage> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.ToTable("PreparedImages", table =>
        {
            table.HasTrigger(PublishingTriggers.PreparedImageGuard);
            table.HasTrigger(PublishingTriggers.PreparedImageNoDelete);
            table.UseSqlOutputClause(false);
            table.HasCheckConstraint("CK_PreparedImages_MimeType", "[MimeType] = 'image/jpeg'");
            table.HasCheckConstraint("CK_PreparedImages_SizeBytes", "[SizeBytes] > 0");
            table.HasCheckConstraint("CK_PreparedImages_Width", "[Width] > 0");
            table.HasCheckConstraint("CK_PreparedImages_Height", "[Height] > 0");
            table.HasCheckConstraint("CK_PreparedImages_Sha256", PublishingSchema.Hex64Check("Sha256"));
        });
        builder.Property(image => image.StorageKey).HasColumnType("nvarchar(200)").UseOrdinalCollation().IsRequired();
        builder.Property(image => image.MimeType).HasColumnType("nvarchar(100)").UseOrdinalCollation().IsRequired();
        builder.Property(image => image.SizeBytes).HasColumnType("bigint");
        builder.Property(image => image.Width).HasColumnType("int");
        builder.Property(image => image.Height).HasColumnType("int");
        builder.Property(image => image.Sha256).HasColumnType("char(64)").UseOrdinalCollation().IsRequired();
        builder.Property(image => image.PurgedAtUtc).HasColumnType("datetimeoffset");
        builder.HasIndex(image => image.StorageKey).IsUnique().HasDatabaseName("UX_PreparedImages_StorageKey");
        builder.HasIndex(image => image.CreatedAtUtc).HasDatabaseName("IX_PreparedImages_Unpurged").HasFilter("[PurgedAtUtc] IS NULL");
    }
}
