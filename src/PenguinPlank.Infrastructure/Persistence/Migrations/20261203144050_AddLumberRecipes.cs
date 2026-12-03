using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PenguinPlank.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddLumberRecipes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "LumberRecipes",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    VariantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Grain = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false),
                    LengthInches = table.Column<decimal>(type: "decimal(12,4)", precision: 12, scale: 4, nullable: false),
                    WidthInches = table.Column<decimal>(type: "decimal(12,4)", precision: 12, scale: 4, nullable: false),
                    ThicknessInches = table.Column<decimal>(type: "decimal(12,4)", precision: 12, scale: 4, nullable: false),
                    WastePercent = table.Column<decimal>(type: "decimal(12,4)", precision: 12, scale: 4, nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LumberRecipes", x => x.Id);
                    table.CheckConstraint("CK_LumberRecipes_Dimensions", "[LengthInches] > 0 AND [WidthInches] > 0 AND [ThicknessInches] > 0");
                    table.CheckConstraint("CK_LumberRecipes_Grain", "[Grain] IN ('Face', 'Edge', 'End')");
                    table.CheckConstraint("CK_LumberRecipes_Waste", "[WastePercent] >= 0");
                    table.ForeignKey(
                        name: "FK_LumberRecipes_ProductVariants_VariantId",
                        column: x => x.VariantId,
                        principalTable: "ProductVariants",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "LumberRecipeStrips",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    LumberRecipeId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    WoodSpeciesId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Count = table.Column<int>(type: "int", nullable: false),
                    WidthInches = table.Column<decimal>(type: "decimal(12,4)", precision: 12, scale: 4, nullable: false),
                    PricePerBoardFoot = table.Column<decimal>(type: "decimal(19,6)", precision: 19, scale: 6, nullable: true),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LumberRecipeStrips", x => x.Id);
                    table.CheckConstraint("CK_LumberRecipeStrips_Count", "[Count] > 0");
                    table.CheckConstraint("CK_LumberRecipeStrips_Price", "[PricePerBoardFoot] IS NULL OR [PricePerBoardFoot] >= 0");
                    table.CheckConstraint("CK_LumberRecipeStrips_Width", "[WidthInches] > 0");
                    table.ForeignKey(
                        name: "FK_LumberRecipeStrips_LumberRecipes_LumberRecipeId",
                        column: x => x.LumberRecipeId,
                        principalTable: "LumberRecipes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_LumberRecipeStrips_WoodSpecies_WoodSpeciesId",
                        column: x => x.WoodSpeciesId,
                        principalTable: "WoodSpecies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_LumberRecipes_VariantId",
                table: "LumberRecipes",
                column: "VariantId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_LumberRecipeStrips_LumberRecipeId",
                table: "LumberRecipeStrips",
                column: "LumberRecipeId");

            migrationBuilder.CreateIndex(
                name: "IX_LumberRecipeStrips_WoodSpeciesId",
                table: "LumberRecipeStrips",
                column: "WoodSpeciesId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "LumberRecipeStrips");

            migrationBuilder.DropTable(
                name: "LumberRecipes");
        }
    }
}
