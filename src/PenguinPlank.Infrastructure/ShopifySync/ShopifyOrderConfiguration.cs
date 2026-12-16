using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PenguinPlank.Domain.Catalog;
using PenguinPlank.Domain.Integrations;
namespace PenguinPlank.Infrastructure.ShopifySync;

/// <summary>EF Core mapping for <see cref="ShopifyOrder"/>. One row per connection and Shopify order; rows are never deleted.</summary>
internal sealed class ShopifyOrderConfiguration : IEntityTypeConfiguration<ShopifyOrder>
{
    public void Configure(EntityTypeBuilder<ShopifyOrder> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.ToTable("ShopifyOrders");
        builder.Property(order => order.ShopifyOrderId).IsRequired().HasMaxLength(200);
        builder.Property(order => order.Name).IsRequired().HasMaxLength(100);
        builder.Property(order => order.CustomerName).HasMaxLength(200);
        builder.Property(order => order.FinancialStatus).HasMaxLength(50);
        builder.Property(order => order.FulfillmentStatus).HasMaxLength(50);
        builder.Property(order => order.Tags).HasMaxLength(2000);
        builder.Property(order => order.SourceName).HasMaxLength(200);
        builder.Property(order => order.HoldReason).HasMaxLength(500);
        builder.HasIndex(order => new { order.ConnectionId, order.ShopifyOrderId }).IsUnique();
        builder.HasIndex(order => new { order.ConnectionId, order.Closure });
        builder.HasOne<IntegrationConnection>()
            .WithMany()
            .HasForeignKey(order => order.ConnectionId)
            .OnDelete(DeleteBehavior.Cascade)
            .IsRequired();
    }
}

/// <summary>EF Core mapping for <see cref="ShopifyOrderLine"/>.</summary>
internal sealed class ShopifyOrderLineConfiguration : IEntityTypeConfiguration<ShopifyOrderLine>
{
    public void Configure(EntityTypeBuilder<ShopifyOrderLine> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.ToTable("ShopifyOrderLines", table => table.HasCheckConstraint(
            "CK_ShopifyOrderLines_Quantities", "[CurrentQuantity] >= 0 AND [RemainingAtWorkshop] >= 0 AND [RemainingElsewhere] >= 0"));
        builder.Ignore(line => line.VariantId);
        builder.Property(line => line.ShopifyLineItemId).IsRequired().HasMaxLength(200);
        builder.Property(line => line.Title).IsRequired().HasMaxLength(500);
        builder.Property(line => line.VariantTitle).HasMaxLength(500);
        builder.Property(line => line.Sku).HasMaxLength(200);
        builder.Property(line => line.ShopifyVariantId).HasMaxLength(200);
        builder.HasIndex(line => new { line.ShopifyOrderRecordId, line.ShopifyLineItemId }).IsUnique();
        builder.HasOne<ShopifyOrder>().WithMany().HasForeignKey(line => line.ShopifyOrderRecordId).OnDelete(DeleteBehavior.Cascade).IsRequired();
        builder.HasOne<ProductVariant>().WithMany().HasForeignKey(line => line.LinkedVariantId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ProductVariant>().WithMany().HasForeignKey(line => line.ManualVariantId).OnDelete(DeleteBehavior.Restrict);
    }
}

/// <summary>EF Core mapping for <see cref="ShopifyOrderSyncState"/>. One row per connection.</summary>
internal sealed class ShopifyOrderSyncStateConfiguration : IEntityTypeConfiguration<ShopifyOrderSyncState>
{
    public void Configure(EntityTypeBuilder<ShopifyOrderSyncState> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.ToTable("ShopifyOrderSyncStates");
        builder.Property(state => state.LastError).HasMaxLength(2000);
        builder.Property(state => state.LastNote).HasMaxLength(2000);
        builder.HasIndex(state => state.ConnectionId).IsUnique();
        builder.HasOne<IntegrationConnection>()
            .WithMany()
            .HasForeignKey(state => state.ConnectionId)
            .OnDelete(DeleteBehavior.Cascade)
            .IsRequired();
    }
}
