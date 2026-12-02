using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PenguinPlank.Domain.Catalog;
using PenguinPlank.Domain.Sales;

namespace PenguinPlank.Infrastructure.Sales;

/// <summary>
/// EF Core mapping for <see cref="EventReconciliationLine"/>.
/// </summary>
/// <remarks>
/// Phase B additive table (requirements 12.7, 17.1, 17.4). Both foreign keys are required and
/// Restrict-deleted so reconciliation history is preserved (design invariant 5). One row is
/// allowed per reconciliation and variant. The resolver is a scalar user id with no FK, matching
/// other recorded-by columns.
/// </remarks>
internal sealed class EventReconciliationLineConfiguration : IEntityTypeConfiguration<EventReconciliationLine>
{
    /// <summary>Maximum length of the variance resolution reason.</summary>
    public const int MaximumReasonLength = 2000;

    public void Configure(EntityTypeBuilder<EventReconciliationLine> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("EventReconciliationLines");

        builder.Property(line => line.VarianceResolutionReason)
            .HasMaxLength(MaximumReasonLength);

        builder.HasOne<EventReconciliation>()
            .WithMany()
            .HasForeignKey(line => line.EventReconciliationId)
            .OnDelete(DeleteBehavior.Restrict)
            .IsRequired();

        builder.HasOne<ProductVariant>()
            .WithMany()
            .HasForeignKey(line => line.VariantId)
            .OnDelete(DeleteBehavior.Restrict)
            .IsRequired();

        builder.HasIndex(line => new { line.EventReconciliationId, line.VariantId })
            .IsUnique()
            .HasDatabaseName("UX_EventReconciliationLines_Reconciliation_Variant");

        builder.HasIndex(line => line.VariantId)
            .HasDatabaseName("IX_EventReconciliationLines_VariantId");

        builder.ToTable(table =>
        {
            table.HasCheckConstraint(
                "CK_EventReconciliationLines_CountedQuantity",
                "[CountedQuantity] IS NULL OR [CountedQuantity] >= 0");
            table.HasCheckConstraint(
                "CK_EventReconciliationLines_ResolutionPair",
                "([VarianceResolutionReason] IS NULL AND [VarianceResolvedBy] IS NULL)"
                + " OR ([VarianceResolutionReason] IS NOT NULL AND [VarianceResolvedBy] IS NOT NULL)");
        });
    }
}
