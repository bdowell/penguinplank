using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PenguinPlank.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddPackingItemDetails : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "DisplayName",
                table: "PackingTemplateItems",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DisplayName",
                table: "EventPackingItems",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Instructions",
                table: "EventPackingItems",
                type: "nvarchar(2000)",
                maxLength: 2000,
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_PackingTemplateItems_PlannedQuantity",
                table: "PackingTemplateItems",
                sql: "[PlannedQuantity] > 0");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_PackingTemplateItems_PlannedQuantity",
                table: "PackingTemplateItems");

            migrationBuilder.DropColumn(
                name: "DisplayName",
                table: "PackingTemplateItems");

            migrationBuilder.DropColumn(
                name: "DisplayName",
                table: "EventPackingItems");

            migrationBuilder.DropColumn(
                name: "Instructions",
                table: "EventPackingItems");
        }
    }
}
