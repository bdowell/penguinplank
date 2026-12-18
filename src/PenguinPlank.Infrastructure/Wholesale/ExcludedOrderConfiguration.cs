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

        // FK to FaireOrders (Restrict delete behavior - exclusion should not cascade delete order)
        builder.HasOne<FaireOrder>()
            .WithMany()
            .HasForeignKey(e => e.FaireOrderId)
            .OnDelete(DeleteBehavior.Restrict);

        // FK to AppUser (Restrict delete - audit trail preserved even if user deleted)
        builder.HasOne<AppUser>()
            .WithMany()
            .HasForeignKey(e => e.ExcludedByUserId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
