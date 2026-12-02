using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PenguinPlank.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddSaleReturnLineReason : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Reason",
                table: "SaleReturnLines",
                type: "nvarchar(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_SaleReturnLines_OriginalSaleLineId",
                table: "SaleReturnLines",
                column: "OriginalSaleLineId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_SaleReturnLines_OriginalSaleLineId",
                table: "SaleReturnLines");

            migrationBuilder.DropColumn(
                name: "Reason",
                table: "SaleReturnLines");
        }
    }
}
