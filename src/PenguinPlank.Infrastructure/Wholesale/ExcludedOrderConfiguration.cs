using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PenguinPlank.Domain.Wholesale;
using PenguinPlank.Infrastructure.IdentityAdministration;

namespace PenguinPlank.Infrastructure.Wholesale;

internal sealed class ExcludedOrderConfiguration : IEntityTypeConfiguration<ExcludedOrder>
{
    public void Configure(EntityTypeBuilder<ExcludedOrder> builder)
    {
        builder.ToTable("ExcludedOrders");
        builder.HasKey(e => e.Id);
        builder.Property(e => e.FaireOrderId).IsRequired();
        builder.Property(e => e.ExcludedAtUtc).IsRequired();
        builder.Property(e => e.ExcludedByUserId).IsRequired();
        builder.Property(e => e.Reason).HasMaxLength(500);

        // Unique constraint: one exclusion per order
        builder.HasIndex(e => e.FaireOrderId).IsUnique();

        // Index on ExcludedByUserId for audit queries
        builder.HasIndex(e => e.ExcludedByUserId);

        // No FK to FaireOrders - allow order deletion while preserving exclusion record
        // This prevents re-import during sync while keeping the audit trail

        // FK to AppUser (Restrict delete - audit trail preserved even if user deleted)
        builder.HasOne<AppUser>()
            .WithMany()
            .HasForeignKey(e => e.ExcludedByUserId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
