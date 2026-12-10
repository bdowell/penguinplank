using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PenguinPlank.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddShopifyCommittedAndOnHand : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "Committed",
                table: "ShopifyInventorySnapshots",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "OnHand",
                table: "ShopifyInventorySnapshots",
                type: "int",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Committed",
                table: "ShopifyInventorySnapshots");

            migrationBuilder.DropColumn(
                name: "OnHand",
                table: "ShopifyInventorySnapshots");
        }
    }
}
