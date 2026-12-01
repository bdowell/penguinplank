using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PenguinPlank.Domain.Catalog.Import;
using PenguinPlank.Domain.Integrations;

namespace PenguinPlank.Infrastructure.Catalog.Import;

/// <summary>
/// EF Core mapping for <see cref="ImportPreview"/>, the header row of a stored catalog import preview.
/// </summary>
/// <remarks>
/// The <c>(Status, ExpiresAtUtc)</c> index serves the retention purge scan, and the
/// <c>(ConnectionId, FileSha256)</c> index serves the earlier-apply lookup (requirement 7.15).
/// The connection foreign key is restrict, so a connection with previews cannot be deleted.
/// </remarks>
internal sealed class ImportPreviewConfiguration : IEntityTypeConfiguration<ImportPreview>
{
    public void Configure(EntityTypeBuilder<ImportPreview> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("ImportPreviews");

        builder.Property(preview => preview.Platform)
            .IsRequired()
            .HasMaxLength(64);

        builder.Property(preview => preview.Account)
            .IsRequired()
            .HasMaxLength(200);

        builder.Property(preview => preview.FileName)
            .IsRequired()
            .HasMaxLength(255);

        builder.Property(preview => preview.FileSha256)
            .IsRequired()
            .HasMaxLength(64)
            .IsFixedLength()
            .IsUnicode(false);

        builder.Property(preview => preview.UnitOfMeasure)
            .IsRequired()
            .HasMaxLength(32);

        builder.Property(preview => preview.DecisionsJson)
            .IsRequired();

        builder.Property(preview => preview.OutcomeCountsJson)
            .IsRequired()
            .HasMaxLength(1000);

        builder.Property(preview => preview.Status)
            .HasConversion<string>()
            .IsRequired()
            .HasMaxLength(16);

        builder.Property(preview => preview.ExpiresAtUtc)
            .HasColumnType("datetimeoffset");

        builder.HasIndex(preview => new { preview.Status, preview.ExpiresAtUtc });

        builder.HasIndex(preview => new { preview.ConnectionId, preview.FileSha256 });

        builder.HasOne<IntegrationConnection>()
            .WithMany()
            .HasForeignKey(preview => preview.ConnectionId)
            .IsRequired()
            .OnDelete(DeleteBehavior.Restrict);
    }
}
