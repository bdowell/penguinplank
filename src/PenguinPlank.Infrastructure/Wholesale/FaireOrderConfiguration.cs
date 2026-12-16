using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PenguinPlank.Domain.Catalog;
using PenguinPlank.Domain.Wholesale;

namespace PenguinPlank.Infrastructure.Wholesale;

internal sealed class FaireOrderConfiguration : IEntityTypeConfiguration<FaireOrder>
{
    public void Configure(EntityTypeBuilder<FaireOrder> builder)
    {
        builder.ToTable("FaireOrders");
        builder.Property(order => order.OrderNumber).HasMaxLength(100).IsRequired();
        builder.Property(order => order.ShopifyOrderReference).HasMaxLength(PenguinPlank.Domain.Wholesale.ShopifyOrderReferencePolicy.MaximumLength);
        builder.Property(order => order.RetailerName).HasMaxLength(RetailerNamePolicy.MaximumLength);
        // Faire and Etsy number their orders independently, so a number is unique within its source.
        builder.HasIndex(order => new { order.Source, order.OrderNumber }).IsUnique();
    }
}

internal sealed class EtsyListingMatchConfiguration : IEntityTypeConfiguration<EtsyListingMatch>
{
    public void Configure(EntityTypeBuilder<EtsyListingMatch> builder)
    {
        builder.ToTable("EtsyListingMatches");
        builder.Property(match => match.ListingKey).HasMaxLength(EtsyListingKey.MaximumLength).IsRequired();
        builder.HasIndex(match => match.ListingKey).IsUnique();
        builder.HasOne<ProductVariant>().WithMany().HasForeignKey(match => match.VariantId).IsRequired();
    }
}

internal sealed class FaireOrderLineConfiguration : IEntityTypeConfiguration<FaireOrderLine>
{
    public void Configure(EntityTypeBuilder<FaireOrderLine> builder)
    {
        builder.ToTable("FaireOrderLines", table => table.HasCheckConstraint("CK_FaireOrderLines_Quantity", "[Quantity] > 0"));
        builder.Property(line => line.Sku).HasMaxLength(200);
        builder.Property(line => line.Description).HasMaxLength(500).IsRequired();
        builder.Property(line => line.UnitPrice).HasPrecision(19, 4);
        builder.HasIndex(line => new { line.FaireOrderId, line.Position }).IsUnique();
        builder.HasOne<FaireOrder>().WithMany().HasForeignKey(line => line.FaireOrderId).IsRequired();
        builder.HasOne<ProductVariant>().WithMany().HasForeignKey(line => line.VariantId);
    }
}

internal sealed class FaireOrderSyncStateConfiguration : IEntityTypeConfiguration<FaireOrderSyncState>
{
    public void Configure(EntityTypeBuilder<FaireOrderSyncState> builder)
    {
        builder.ToTable("FaireOrderSyncStates");
        builder.Property(state => state.LastErrorMessage).HasMaxLength(2000);
    }
}
