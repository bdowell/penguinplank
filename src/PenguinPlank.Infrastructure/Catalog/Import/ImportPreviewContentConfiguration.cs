using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PenguinPlank.Domain.Catalog.Import;

namespace PenguinPlank.Infrastructure.Catalog.Import;

/// <summary>
/// EF Core mapping for <see cref="ImportPreviewContent"/>, the compressed records and plan blobs of
/// a stored catalog import preview.
/// </summary>
/// <remarks>
/// The primary key is also the foreign key to <see cref="ImportPreview"/>, so a preview has at most
/// one content row. The relationship is restrict like every business foreign key; the purge and the
/// apply delete the content row explicitly and keep the header (requirement 7.14).
/// </remarks>
internal sealed class ImportPreviewContentConfiguration : IEntityTypeConfiguration<ImportPreviewContent>
{
    public void Configure(EntityTypeBuilder<ImportPreviewContent> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("ImportPreviewContents");

        builder.HasKey(content => content.PreviewId);

        builder.Property(content => content.PreviewId)
            .HasColumnType("uniqueidentifier")
            .ValueGeneratedNever();

        builder.Property(content => content.RecordsBlob)
            .IsRequired()
            .HasColumnType("varbinary(max)");

        builder.Property(content => content.PlanBlob)
            .IsRequired()
            .HasColumnType("varbinary(max)");

        builder.Property(content => content.FormatVersion)
            .IsRequired();

        builder.HasOne<ImportPreview>()
            .WithOne()
            .HasForeignKey<ImportPreviewContent>(content => content.PreviewId)
            .IsRequired()
            .OnDelete(DeleteBehavior.Restrict);
    }
}
