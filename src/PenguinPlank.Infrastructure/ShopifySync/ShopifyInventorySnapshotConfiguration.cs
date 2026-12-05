using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PenguinPlank.Domain.Integrations;
namespace PenguinPlank.Infrastructure.ShopifySync;

/// <summary>EF Core mapping for <see cref="ShopifyInventorySnapshot"/>. One row per connection, item and Shopify location.</summary>
internal sealed class ShopifyInventorySnapshotConfiguration : IEntityTypeConfiguration<ShopifyInventorySnapshot>
{
    public void Configure(EntityTypeBuilder<ShopifyInventorySnapshot> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.ToTable("ShopifyInventorySnapshots");
        builder.Property(row => row.ShopifyInventoryItemId).IsRequired().HasMaxLength(200);
        builder.Property(row => row.ShopifyLocationId).IsRequired().HasMaxLength(200);
        builder.Property(row => row.LocationName).IsRequired().HasMaxLength(200);
        builder.HasIndex(row => new { row.ConnectionId, row.ShopifyInventoryItemId, row.ShopifyLocationId }).IsUnique();
        builder.HasOne<IntegrationConnection>()
            .WithMany()
            .HasForeignKey(row => row.ConnectionId)
            .OnDelete(DeleteBehavior.Cascade)
            .IsRequired();
    }
}
