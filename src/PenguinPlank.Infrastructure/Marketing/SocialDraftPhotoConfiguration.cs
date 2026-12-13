using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PenguinPlank.Domain.Marketing;
using PenguinPlank.Domain.Media;

namespace PenguinPlank.Infrastructure.Marketing;

/// <summary>
/// EF Core mapping for <see cref="SocialDraftPhoto"/> (migration <c>AddSocialDrafts</c>).
/// </summary>
/// <remarks>
/// Exactly one of <c>MediaAssetId</c> (library photo) and <c>StorageKey</c> (upload) is set, enforced
/// by a check constraint. Both foreign keys restrict deletes. The <c>(SocialDraftId, SortOrder)</c>
/// index is deliberately not unique so a reorder is one transaction without temporary values.
/// </remarks>
internal sealed class SocialDraftPhotoConfiguration : IEntityTypeConfiguration<SocialDraftPhoto>
{
    public void Configure(EntityTypeBuilder<SocialDraftPhoto> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("SocialDraftPhotos", table => table.HasCheckConstraint(
            "CK_SocialDraftPhotos_ExactlyOneSource",
            "([MediaAssetId] IS NOT NULL AND [StorageKey] IS NULL) OR ([MediaAssetId] IS NULL AND [StorageKey] IS NOT NULL)"));

        builder.Property(photo => photo.StorageKey)
            .HasMaxLength(200);

        builder.Property(photo => photo.MimeType)
            .HasMaxLength(100)
            .IsRequired();

        builder.Property(photo => photo.Checksum)
            .HasMaxLength(128)
            .IsRequired();

        builder.HasOne<SocialDraft>()
            .WithMany()
            .HasForeignKey(photo => photo.SocialDraftId)
            .OnDelete(DeleteBehavior.Restrict)
            .IsRequired();

        builder.HasOne<MediaAsset>()
            .WithMany()
            .HasForeignKey(photo => photo.MediaAssetId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(photo => new { photo.SocialDraftId, photo.SortOrder });
    }
}
