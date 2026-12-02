using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PenguinPlank.Domain.Catalog;
using PenguinPlank.Domain.Integrations;

namespace PenguinPlank.Infrastructure.ShopifySync;

/// <summary>
/// EF Core mapping for <see cref="ShopifyVariantLink"/>. A Shopify variant and a local variant each appear once
/// per connection, which is what stops a repeat sync from creating duplicates.
/// </summary>
internal sealed class ShopifyVariantLinkConfiguration : IEntityTypeConfiguration<ShopifyVariantLink>
{
    public void Configure(EntityTypeBuilder<ShopifyVariantLink> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("ShopifyVariantLinks");

        builder.Property(link => link.ShopifyVariantId)
            .IsRequired()
            .HasMaxLength(200);

        builder.Property(link => link.ShopifyInventoryItemId)
            .IsRequired()
            .HasMaxLength(200);

        builder.HasIndex(link => new { link.ConnectionId, link.ShopifyVariantId })
            .IsUnique();

        builder.HasIndex(link => new { link.ConnectionId, link.VariantId })
            .IsUnique();

        builder.HasIndex(link => new { link.ConnectionId, link.ShopifyInventoryItemId })
            .IsUnique();

        builder.HasOne<IntegrationConnection>()
            .WithMany()
            .HasForeignKey(link => link.ConnectionId)
            .IsRequired();

        builder.HasOne<ProductVariant>()
            .WithMany()
            .HasForeignKey(link => link.VariantId)
            .IsRequired();
    }
}
