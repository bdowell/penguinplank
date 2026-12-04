using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PenguinPlank.Domain.Costing;
using PenguinPlank.Infrastructure.Persistence;

namespace PenguinPlank.Infrastructure.Costing;

internal sealed class LumberRecipePartConfiguration : IEntityTypeConfiguration<LumberRecipePart>
{
    public void Configure(EntityTypeBuilder<LumberRecipePart> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.ToTable("LumberRecipeParts", table =>
        {
            table.HasCheckConstraint("CK_LumberRecipeParts_Grain", "[Grain] IN ('Face', 'Edge', 'End')");
            table.HasCheckConstraint("CK_LumberRecipeParts_Dimensions", "[LengthInches] > 0 AND [WidthInches] > 0 AND [ThicknessInches] > 0");
            table.HasCheckConstraint("CK_LumberRecipeParts_Waste", "[WastePercent] >= 0");
            table.HasCheckConstraint("CK_LumberRecipeParts_Quantity", "[Quantity] >= 1");
            table.HasCheckConstraint("CK_LumberRecipeParts_SortOrder", "[SortOrder] >= 0");
        });
        builder.Property(part => part.Name).IsRequired().HasMaxLength(100);
        builder.Property(part => part.Grain).HasConversion<string>().HasMaxLength(16);
        builder.Property(part => part.LengthInches).HasPrecision(DecimalPrecision.DimensionPrecision, DecimalPrecision.DimensionScale);
        builder.Property(part => part.WidthInches).HasPrecision(DecimalPrecision.DimensionPrecision, DecimalPrecision.DimensionScale);
        builder.Property(part => part.ThicknessInches).HasPrecision(DecimalPrecision.DimensionPrecision, DecimalPrecision.DimensionScale);
        builder.Property(part => part.WastePercent).HasPrecision(DecimalPrecision.DimensionPrecision, DecimalPrecision.DimensionScale);
        builder.HasIndex(part => new { part.LumberRecipeId, part.Name }).IsUnique();
        builder.HasOne<LumberRecipe>().WithMany().HasForeignKey(part => part.LumberRecipeId).IsRequired();
    }
}
