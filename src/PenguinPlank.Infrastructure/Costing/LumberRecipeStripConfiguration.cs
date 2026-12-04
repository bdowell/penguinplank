using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PenguinPlank.Domain.Catalog;
using PenguinPlank.Domain.Costing;
using PenguinPlank.Infrastructure.Persistence;

namespace PenguinPlank.Infrastructure.Costing;

internal sealed class LumberRecipeStripConfiguration : IEntityTypeConfiguration<LumberRecipeStrip>
{
    public void Configure(EntityTypeBuilder<LumberRecipeStrip> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("LumberRecipeStrips", table =>
        {
            table.HasCheckConstraint("CK_LumberRecipeStrips_Count", "[Count] > 0");
            table.HasCheckConstraint("CK_LumberRecipeStrips_Width", "[WidthInches] > 0");
            table.HasCheckConstraint("CK_LumberRecipeStrips_Price", "[PricePerBoardFoot] IS NULL OR [PricePerBoardFoot] >= 0");
        });
        builder.Property(strip => strip.WidthInches).HasPrecision(DecimalPrecision.DimensionPrecision, DecimalPrecision.DimensionScale);
        builder.Property(strip => strip.PricePerBoardFoot).HasPrecision(DecimalPrecision.RatePrecision, DecimalPrecision.RateScale);
        builder.HasOne<LumberRecipePart>().WithMany().HasForeignKey(strip => strip.LumberRecipePartId).IsRequired();
        builder.HasOne<WoodSpecies>().WithMany().HasForeignKey(strip => strip.WoodSpeciesId).IsRequired();
    }
}
