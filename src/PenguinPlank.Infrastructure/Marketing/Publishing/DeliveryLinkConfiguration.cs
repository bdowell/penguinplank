using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
namespace PenguinPlank.Infrastructure.Marketing.Publishing;
/// <summary>EF Core mapping for <see cref="StoredDeliveryLink"/> (migration <c>AddSocialPublishing</c>). The table has no trigger.</summary>
internal sealed class DeliveryLinkConfiguration : IEntityTypeConfiguration<StoredDeliveryLink>
{
    public void Configure(EntityTypeBuilder<StoredDeliveryLink> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.ToTable("DeliveryLinks", table =>
        {
            table.HasCheckConstraint("CK_DeliveryLinks_ExpiresAfterIssued", "[ExpiresAtUtc] > [IssuedAtUtc]");
            table.HasCheckConstraint("CK_DeliveryLinks_ServeCount", "[ServeCount] >= 0");
            table.HasCheckConstraint("CK_DeliveryLinks_RevokedNotBeforeIssued", "[RevokedAtUtc] IS NULL OR [RevokedAtUtc] >= [IssuedAtUtc]");
        });
        builder.Property(link => link.TokenHash).HasColumnType("binary(32)").IsRequired();
        builder.Property(link => link.IssuedAtUtc).HasColumnType("datetimeoffset");
        builder.Property(link => link.ExpiresAtUtc).HasColumnType("datetimeoffset");
        builder.Property(link => link.RevokedAtUtc).HasColumnType("datetimeoffset");
        builder.Property(link => link.ServeCount).HasDefaultValue(0).ValueGeneratedNever();
        builder.HasOne<StoredPreparedImage>().WithMany().HasForeignKey(link => link.PreparedImageId);
        builder.HasOne<StoredPublishApproval>().WithMany().HasForeignKey(link => link.ApprovalId);
        builder.HasIndex(link => link.TokenHash).IsUnique().HasDatabaseName("UX_DeliveryLinks_TokenHash");
        builder.HasIndex(link => link.ExpiresAtUtc).HasDatabaseName("IX_DeliveryLinks_ExpiresAtUtc");
        builder.HasIndex(link => link.PreparedImageId).HasDatabaseName("IX_DeliveryLinks_PreparedImageId");
        builder.HasIndex(link => link.ApprovalId).HasDatabaseName("IX_DeliveryLinks_ApprovalId");
    }
}
