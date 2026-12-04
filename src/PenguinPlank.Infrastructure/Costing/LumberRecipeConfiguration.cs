using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PenguinPlank.Domain.Catalog;
using PenguinPlank.Domain.Costing;

namespace PenguinPlank.Infrastructure.Costing;

internal sealed class LumberRecipeConfiguration : IEntityTypeConfiguration<LumberRecipe>
{
    public void Configure(EntityTypeBuilder<LumberRecipe> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.ToTable("LumberRecipes");
        builder.HasIndex(recipe => recipe.VariantId).IsUnique();
        builder.HasOne<ProductVariant>().WithMany().HasForeignKey(recipe => recipe.VariantId).IsRequired();
    }
}
