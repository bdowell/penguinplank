using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PenguinPlank.Domain.Catalog;
using PenguinPlank.Domain.Costing;
using PenguinPlank.Infrastructure.Persistence;

namespace PenguinPlank.Infrastructure.Costing;

internal sealed class LumberRecipeConfiguration : IEntityTypeConfiguration<LumberRecipe>
{
    public void Configure(EntityTypeBuilder<LumberRecipe> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("LumberRecipes", table =>
        {
            table.HasCheckConstraint("CK_LumberRecipes_Grain", "[Grain] IN ('Face', 'Edge', 'End')");
            table.HasCheckConstraint("CK_LumberRecipes_Dimensions", "[LengthInches] > 0 AND [WidthInches] > 0 AND [ThicknessInches] > 0");
            table.HasCheckConstraint("CK_LumberRecipes_Waste", "[WastePercent] >= 0");
        });
        builder.Property(recipe => recipe.Grain).HasConversion<string>().HasMaxLength(16);
        builder.Property(recipe => recipe.LengthInches).HasPrecision(DecimalPrecision.DimensionPrecision, DecimalPrecision.DimensionScale);
        builder.Property(recipe => recipe.WidthInches).HasPrecision(DecimalPrecision.DimensionPrecision, DecimalPrecision.DimensionScale);
        builder.Property(recipe => recipe.ThicknessInches).HasPrecision(DecimalPrecision.DimensionPrecision, DecimalPrecision.DimensionScale);
        builder.Property(recipe => recipe.WastePercent).HasPrecision(DecimalPrecision.DimensionPrecision, DecimalPrecision.DimensionScale);
        builder.HasIndex(recipe => recipe.VariantId).IsUnique();
        builder.HasOne<ProductVariant>().WithMany().HasForeignKey(recipe => recipe.VariantId).IsRequired();
    }
}
