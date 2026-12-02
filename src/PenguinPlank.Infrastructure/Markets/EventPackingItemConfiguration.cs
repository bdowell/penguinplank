using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PenguinPlank.Domain.Inventory;
using PenguinPlank.Domain.Markets;

namespace PenguinPlank.Infrastructure.Markets;

/// <summary>
/// EF Core mapping for the designed-only <see cref="EventPackingItem"/>.
/// </summary>
/// <remarks>
/// Designed-only schema (task 3.4), activated in Phase B (task 8.2). The event FK is typed and
/// Restrict-deleted. The referenced-item link is a scalar seam (no FK); the allocation link is
/// a real Restrict FK. Planned quantity must be positive and packed quantity non-negative.
/// </remarks>
internal sealed class EventPackingItemConfiguration : IEntityTypeConfiguration<EventPackingItem>
{
    public void Configure(EntityTypeBuilder<EventPackingItem> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("EventPackingItems");

        builder.Property(item => item.ReferenceType)
            .IsRequired()
            .HasMaxLength(32);

        builder.Property(item => item.DisplayName)
            .HasMaxLength(200);

        builder.Property(item => item.Instructions)
            .HasMaxLength(2000);

        builder.HasOne<Event>()
            .WithMany()
            .HasForeignKey(item => item.EventId)
            .IsRequired();

        // Phase B: the allocation this line draws down (requirement 8.2). Restrict so allocation
        // history is never cascade-deleted (requirement 17.6).
        builder.HasOne<InventoryAllocation>()
            .WithMany()
            .HasForeignKey(item => item.AllocationId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.ToTable(table =>
        {
            table.HasCheckConstraint("CK_EventPackingItems_PlannedQuantity", "[PlannedQuantity] > 0");
            table.HasCheckConstraint("CK_EventPackingItems_ActualQuantity", "[ActualQuantity] >= 0");
        });
    }
}
