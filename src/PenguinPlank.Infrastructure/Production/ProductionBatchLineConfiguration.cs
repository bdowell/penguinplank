using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PenguinPlank.Domain.Production;

namespace PenguinPlank.Infrastructure.Production;

/// <summary>
/// EF Core mapping for the designed-only <see cref="ProductionBatchLine"/>.
/// </summary>
/// <remarks>
/// Designed-only schema (task 3.4). The batch FK is typed and Restrict-deleted so production
/// history is preserved. <see cref="ProductionBatchLine.CurrentStageId"/> is left an ordinary
/// nullable scalar (no relationship) to keep the mapping minimal. This is the row the Catalog
/// <c>ProductPiece.ProductionBatchLineId</c> seam will reference additively in a later phase;
/// Catalog is intentionally left unmodified in Phase A so that seam stays a documented scalar.
/// </remarks>
internal sealed class ProductionBatchLineConfiguration : IEntityTypeConfiguration<ProductionBatchLine>
{
    public void Configure(EntityTypeBuilder<ProductionBatchLine> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("ProductionBatchLines");

        builder.Property(line => line.Disposition)
            .HasMaxLength(64);

        builder.HasOne<ProductionBatch>()
            .WithMany()
            .HasForeignKey(line => line.ProductionBatchId)
            .IsRequired();

        builder.Property(line => line.WaitUntilUtc)
            .HasColumnType("datetimeoffset");

        // Quality disposition recorded at completion (requirements 5.8, 5.14).
        builder.Property(line => line.ReworkQuantity)
            .HasDefaultValue(0);

        builder.Property(line => line.ScrapQuantity)
            .HasDefaultValue(0);

        builder.Property(line => line.ScrapReason)
            .HasMaxLength(StageHistory.MaximumTextLength);

        builder.Property(line => line.ScrapRecordedAtUtc)
            .HasColumnType("datetimeoffset");

        builder.ToTable(table =>
        {
            table.HasCheckConstraint("CK_ProductionBatchLines_ReworkQuantity", "[ReworkQuantity] >= 0");
            table.HasCheckConstraint("CK_ProductionBatchLines_ScrapQuantity", "[ScrapQuantity] >= 0");
        });

        // Sublot parent link. Restrict keeps a split parent from being deleted while sublots exist.
        builder.HasOne<ProductionBatchLine>()
            .WithMany()
            .HasForeignKey(line => line.ParentBatchLineId)
            .OnDelete(DeleteBehavior.Restrict);

        // The variant filter of the batch list (requirement 3.9). No FK: see ProductionBatchLine.VariantId.
        builder.HasIndex(line => line.VariantId);

        builder.HasIndex(line => new { line.CurrentStageId, line.ProductionBatchId })
            .HasDatabaseName("IX_ProductionBatchLines_CurrentStageId_ProductionBatchId");
    }
}
