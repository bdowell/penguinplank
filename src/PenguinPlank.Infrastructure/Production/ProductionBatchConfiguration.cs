using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PenguinPlank.Domain.Production;

namespace PenguinPlank.Infrastructure.Production;

/// <summary>
/// EF Core mapping for the designed-only <see cref="ProductionBatch"/>.
/// </summary>
/// <remarks>
/// Designed-only schema (task 3.4). The workflow FK is typed and Restrict-deleted. The
/// variant link and the <see cref="ProductionBatch.ParentBatchId"/> sublot self-link are
/// designed-only scalar seams with <b>no FK constraint</b> in Phase A. The target-date index
/// supports the design's stage/due-date lookups.
/// </remarks>
internal sealed class ProductionBatchConfiguration : IEntityTypeConfiguration<ProductionBatch>
{
    public void Configure(EntityTypeBuilder<ProductionBatch> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("ProductionBatches");

        builder.Property(batch => batch.Status)
            .HasMaxLength(64);

        builder.Property(batch => batch.WorkflowSnapshot)
            .HasMaxLength(4000);

        builder.Property(batch => batch.CancelReason)
            .HasMaxLength(BatchRemovalPolicy.MaximumReasonLength);

        builder.Property(batch => batch.TargetDate)
            .HasColumnType("datetimeoffset");

        builder.HasOne<ProductionWorkflow>()
            .WithMany()
            .HasForeignKey(batch => batch.ProductionWorkflowId)
            .IsRequired();

        builder.HasIndex(batch => batch.TargetDate);

        // The order a batch was made for, so the board can say which order it serves and Order Planning can find it.
        builder.Property(batch => batch.SourceOrderChannel).HasMaxLength(PenguinPlank.Domain.Production.BatchSourceOrderPolicy.MaximumChannelLength);
        builder.Property(batch => batch.SourceOrderNumber).HasMaxLength(PenguinPlank.Domain.Production.BatchSourceOrderPolicy.MaximumOrderNumberLength);
        builder.HasIndex(batch => batch.SourceOrderId);

        // The Event a stock batch is prepared for. Deleting an Event is not cascaded; the link must be removed first.
        builder.HasOne<PenguinPlank.Domain.Markets.Event>()
            .WithMany()
            .HasForeignKey(batch => batch.EventId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
