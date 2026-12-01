using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PenguinPlank.Domain.Catalog.Import;

namespace PenguinPlank.Infrastructure.Catalog.Import;

/// <summary>
/// EF Core mapping for <see cref="ImportRun"/>, the record of one successful catalog import apply.
/// </summary>
/// <remarks>
/// The unique index on <see cref="ImportRun.PreviewId"/> lets the database enforce that a preview is
/// applied at most once (requirements 8.11 and 9.6). The unique index on
/// <see cref="ImportRun.IdempotencyKey"/> lets a replay with no stored result find its run.
/// </remarks>
internal sealed class ImportRunConfiguration : IEntityTypeConfiguration<ImportRun>
{
    public void Configure(EntityTypeBuilder<ImportRun> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("ImportRuns");

        builder.Property(run => run.FileName)
            .IsRequired()
            .HasMaxLength(255);

        builder.Property(run => run.FileSha256)
            .IsRequired()
            .HasMaxLength(64)
            .IsFixedLength()
            .IsUnicode(false);

        builder.Property(run => run.IdempotencyKey)
            .IsRequired()
            .HasMaxLength(128);

        builder.Property(run => run.AppliedAtUtc)
            .HasColumnType("datetimeoffset");

        builder.HasIndex(run => run.PreviewId)
            .IsUnique();

        builder.HasIndex(run => run.IdempotencyKey)
            .IsUnique();

        builder.HasOne<ImportPreview>()
            .WithMany()
            .HasForeignKey(run => run.PreviewId)
            .IsRequired()
            .OnDelete(DeleteBehavior.Restrict);
    }
}
