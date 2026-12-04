using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PenguinPlank.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    /// <remarks>
    /// Moves a recipe's grain, dimensions and waste onto a new LumberRecipeParts table. Each existing recipe becomes
    /// one part named "Main"; the part reuses the recipe's identifier, so existing strips keep pointing at the
    /// right row without a lookup. Down keeps only the first part of each recipe.
    /// </remarks>
    public partial class AddLumberRecipeParts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "LumberRecipeParts",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    LumberRecipeId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    SortOrder = table.Column<int>(type: "int", nullable: false),
                    Quantity = table.Column<int>(type: "int", nullable: false),
                    Grain = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false),
                    LengthInches = table.Column<decimal>(type: "decimal(12,4)", precision: 12, scale: 4, nullable: false),
                    WidthInches = table.Column<decimal>(type: "decimal(12,4)", precision: 12, scale: 4, nullable: false),
                    ThicknessInches = table.Column<decimal>(type: "decimal(12,4)", precision: 12, scale: 4, nullable: false),
                    WastePercent = table.Column<decimal>(type: "decimal(12,4)", precision: 12, scale: 4, nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LumberRecipeParts", x => x.Id);
                    table.CheckConstraint("CK_LumberRecipeParts_Dimensions", "[LengthInches] > 0 AND [WidthInches] > 0 AND [ThicknessInches] > 0");
                    table.CheckConstraint("CK_LumberRecipeParts_Grain", "[Grain] IN ('Face', 'Edge', 'End')");
                    table.CheckConstraint("CK_LumberRecipeParts_Quantity", "[Quantity] >= 1");
                    table.CheckConstraint("CK_LumberRecipeParts_SortOrder", "[SortOrder] >= 0");
                    table.CheckConstraint("CK_LumberRecipeParts_Waste", "[WastePercent] >= 0");
                    table.ForeignKey(
                        name: "FK_LumberRecipeParts_LumberRecipes_LumberRecipeId",
                        column: x => x.LumberRecipeId,
                        principalTable: "LumberRecipes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_LumberRecipeParts_LumberRecipeId_Name",
                table: "LumberRecipeParts",
                columns: new[] { "LumberRecipeId", "Name" },
                unique: true);

            migrationBuilder.Sql(
                """
                EXEC(N'
                INSERT INTO [LumberRecipeParts]
                    ([Id], [LumberRecipeId], [Name], [SortOrder], [Quantity], [Grain],
                     [LengthInches], [WidthInches], [ThicknessInches], [WastePercent], [CreatedAtUtc], [UpdatedAtUtc])
                SELECT [Id], [Id], N''Main'', 0, 1, [Grain],
                       [LengthInches], [WidthInches], [ThicknessInches], [WastePercent], [CreatedAtUtc], [UpdatedAtUtc]
                FROM [LumberRecipes];
                ');
                """);

            migrationBuilder.DropForeignKey(
                name: "FK_LumberRecipeStrips_LumberRecipes_LumberRecipeId",
                table: "LumberRecipeStrips");

            migrationBuilder.RenameColumn(
                name: "LumberRecipeId",
                table: "LumberRecipeStrips",
                newName: "LumberRecipePartId");

            migrationBuilder.RenameIndex(
                name: "IX_LumberRecipeStrips_LumberRecipeId",
                table: "LumberRecipeStrips",
                newName: "IX_LumberRecipeStrips_LumberRecipePartId");

            migrationBuilder.AddForeignKey(
                name: "FK_LumberRecipeStrips_LumberRecipeParts_LumberRecipePartId",
                table: "LumberRecipeStrips",
                column: "LumberRecipePartId",
                principalTable: "LumberRecipeParts",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.DropCheckConstraint(
                name: "CK_LumberRecipes_Dimensions",
                table: "LumberRecipes");

            migrationBuilder.DropCheckConstraint(
                name: "CK_LumberRecipes_Grain",
                table: "LumberRecipes");

            migrationBuilder.DropCheckConstraint(
                name: "CK_LumberRecipes_Waste",
                table: "LumberRecipes");

            migrationBuilder.DropColumn(
                name: "Grain",
                table: "LumberRecipes");

            migrationBuilder.DropColumn(
                name: "LengthInches",
                table: "LumberRecipes");

            migrationBuilder.DropColumn(
                name: "ThicknessInches",
                table: "LumberRecipes");

            migrationBuilder.DropColumn(
                name: "WastePercent",
                table: "LumberRecipes");

            migrationBuilder.DropColumn(
                name: "WidthInches",
                table: "LumberRecipes");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_LumberRecipeStrips_LumberRecipeParts_LumberRecipePartId",
                table: "LumberRecipeStrips");

            migrationBuilder.AddColumn<string>(
                name: "Grain",
                table: "LumberRecipes",
                type: "nvarchar(16)",
                maxLength: 16,
                nullable: false,
                defaultValue: "Edge");

            migrationBuilder.AddColumn<decimal>(
                name: "LengthInches",
                table: "LumberRecipes",
                type: "decimal(12,4)",
                precision: 12,
                scale: 4,
                nullable: false,
                defaultValue: 1m);

            migrationBuilder.AddColumn<decimal>(
                name: "ThicknessInches",
                table: "LumberRecipes",
                type: "decimal(12,4)",
                precision: 12,
                scale: 4,
                nullable: false,
                defaultValue: 1m);

            migrationBuilder.AddColumn<decimal>(
                name: "WastePercent",
                table: "LumberRecipes",
                type: "decimal(12,4)",
                precision: 12,
                scale: 4,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "WidthInches",
                table: "LumberRecipes",
                type: "decimal(12,4)",
                precision: 12,
                scale: 4,
                nullable: false,
                defaultValue: 1m);

            migrationBuilder.Sql(
                """
                EXEC(N'
                UPDATE r
                SET r.[Grain] = p.[Grain], r.[LengthInches] = p.[LengthInches], r.[WidthInches] = p.[WidthInches],
                    r.[ThicknessInches] = p.[ThicknessInches], r.[WastePercent] = p.[WastePercent]
                FROM [LumberRecipes] r
                JOIN [LumberRecipeParts] p ON p.[LumberRecipeId] = r.[Id] AND p.[SortOrder] = 0;

                DELETE s
                FROM [LumberRecipeStrips] s
                JOIN [LumberRecipeParts] p ON p.[Id] = s.[LumberRecipePartId]
                WHERE p.[SortOrder] > 0;

                UPDATE s
                SET s.[LumberRecipePartId] = p.[LumberRecipeId]
                FROM [LumberRecipeStrips] s
                JOIN [LumberRecipeParts] p ON p.[Id] = s.[LumberRecipePartId];
                ');
                """);

            migrationBuilder.DropTable(
                name: "LumberRecipeParts");

            migrationBuilder.RenameColumn(
                name: "LumberRecipePartId",
                table: "LumberRecipeStrips",
                newName: "LumberRecipeId");

            migrationBuilder.RenameIndex(
                name: "IX_LumberRecipeStrips_LumberRecipePartId",
                table: "LumberRecipeStrips",
                newName: "IX_LumberRecipeStrips_LumberRecipeId");

            migrationBuilder.AddCheckConstraint(
                name: "CK_LumberRecipes_Dimensions",
                table: "LumberRecipes",
                sql: "[LengthInches] > 0 AND [WidthInches] > 0 AND [ThicknessInches] > 0");

            migrationBuilder.AddCheckConstraint(
                name: "CK_LumberRecipes_Grain",
                table: "LumberRecipes",
                sql: "[Grain] IN ('Face', 'Edge', 'End')");

            migrationBuilder.AddCheckConstraint(
                name: "CK_LumberRecipes_Waste",
                table: "LumberRecipes",
                sql: "[WastePercent] >= 0");

            migrationBuilder.AddForeignKey(
                name: "FK_LumberRecipeStrips_LumberRecipes_LumberRecipeId",
                table: "LumberRecipeStrips",
                column: "LumberRecipeId",
                principalTable: "LumberRecipes",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }
    }
}
