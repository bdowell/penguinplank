using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PenguinPlank.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddWoodTypePrices : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "PricePerBoardFoot",
                table: "WoodSpecies",
                type: "decimal(19,6)",
                precision: 19,
                scale: 6,
                nullable: true);

            migrationBuilder.AddColumn<byte[]>(
                name: "RowVersion",
                table: "WoodSpecies",
                type: "rowversion",
                rowVersion: true,
                nullable: false,
                defaultValue: new byte[0]);

            migrationBuilder.AddCheckConstraint(
                name: "CK_WoodSpecies_Price",
                table: "WoodSpecies",
                sql: "[PricePerBoardFoot] IS NULL OR [PricePerBoardFoot] >= 0");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_WoodSpecies_Price",
                table: "WoodSpecies");

            migrationBuilder.DropColumn(
                name: "PricePerBoardFoot",
                table: "WoodSpecies");

            migrationBuilder.DropColumn(
                name: "RowVersion",
                table: "WoodSpecies");
        }
    }
}
