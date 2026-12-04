using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PenguinPlank.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddDefaultRecipeWaste : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "DefaultRecipeWastePercent",
                table: "BusinessSettings",
                type: "decimal(12,4)",
                precision: 12,
                scale: 4,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.Sql(
                """
                IF NOT EXISTS (SELECT 1 FROM [BusinessSettings])
                    INSERT INTO [BusinessSettings]
                        ([Id], [DefaultLaborRate], [DefaultOverheadRate], [CreatedAtUtc], [UpdatedAtUtc])
                    VALUES (NEWID(), 0, 0, SYSDATETIMEOFFSET(), SYSDATETIMEOFFSET());
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "DefaultRecipeWastePercent",
                table: "BusinessSettings");
        }
    }
}
