using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PenguinPlank.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddSalesConstraints : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "UX_ProductPieces_Sold",
                table: "ProductPieces");

            migrationBuilder.AlterColumn<decimal>(
                name: "CostSnapshot",
                table: "Sales",
                type: "decimal(19,4)",
                precision: 19,
                scale: 4,
                nullable: true,
                oldClrType: typeof(decimal),
                oldType: "decimal(19,4)",
                oldPrecision: 19,
                oldScale: 4);

            migrationBuilder.AddColumn<string>(
                name: "PaymentMethod",
                table: "Sales",
                type: "nvarchar(16)",
                maxLength: 16,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "ReversalOfSaleId",
                table: "Sales",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "RestockDisposition",
                table: "SaleReturnLines",
                type: "nvarchar(32)",
                maxLength: 32,
                nullable: false,
                defaultValue: "",
                oldClrType: typeof(string),
                oldType: "nvarchar(32)",
                oldMaxLength: 32,
                oldNullable: true);

            migrationBuilder.AlterColumn<decimal>(
                name: "CostSnapshot",
                table: "SaleLines",
                type: "decimal(19,4)",
                precision: 19,
                scale: 4,
                nullable: true,
                oldClrType: typeof(decimal),
                oldType: "decimal(19,4)",
                oldPrecision: 19,
                oldScale: 4);

            migrationBuilder.CreateIndex(
                name: "IX_Sales_EventId",
                table: "Sales",
                column: "EventId");

            migrationBuilder.CreateIndex(
                name: "UX_Sales_ReversalOfSaleId",
                table: "Sales",
                column: "ReversalOfSaleId",
                unique: true,
                filter: "[ReversalOfSaleId] IS NOT NULL");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Sales_PaymentMethod",
                table: "Sales",
                sql: "[PaymentMethod] IS NULL OR [PaymentMethod] IN ('Cash', 'Card')");

            migrationBuilder.AddCheckConstraint(
                name: "CK_SaleReturnLines_RestockDisposition",
                table: "SaleReturnLines",
                sql: "[RestockDisposition] IN ('Restock', 'Quarantine', 'Scrap')");

            migrationBuilder.CreateIndex(
                name: "IX_SaleLines_VariantId",
                table: "SaleLines",
                column: "VariantId");

            migrationBuilder.AddForeignKey(
                name: "FK_Sales_Sales_ReversalOfSaleId",
                table: "Sales",
                column: "ReversalOfSaleId",
                principalTable: "Sales",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Sales_Sales_ReversalOfSaleId",
                table: "Sales");

            migrationBuilder.DropIndex(
                name: "IX_Sales_EventId",
                table: "Sales");

            migrationBuilder.DropIndex(
                name: "UX_Sales_ReversalOfSaleId",
                table: "Sales");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Sales_PaymentMethod",
                table: "Sales");

            migrationBuilder.DropCheckConstraint(
                name: "CK_SaleReturnLines_RestockDisposition",
                table: "SaleReturnLines");

            migrationBuilder.DropIndex(
                name: "IX_SaleLines_VariantId",
                table: "SaleLines");

            migrationBuilder.DropColumn(
                name: "PaymentMethod",
                table: "Sales");

            migrationBuilder.DropColumn(
                name: "ReversalOfSaleId",
                table: "Sales");

            migrationBuilder.AlterColumn<decimal>(
                name: "CostSnapshot",
                table: "Sales",
                type: "decimal(19,4)",
                precision: 19,
                scale: 4,
                nullable: false,
                defaultValue: 0m,
                oldClrType: typeof(decimal),
                oldType: "decimal(19,4)",
                oldPrecision: 19,
                oldScale: 4,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "RestockDisposition",
                table: "SaleReturnLines",
                type: "nvarchar(32)",
                maxLength: 32,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "nvarchar(32)",
                oldMaxLength: 32);

            migrationBuilder.AlterColumn<decimal>(
                name: "CostSnapshot",
                table: "SaleLines",
                type: "decimal(19,4)",
                precision: 19,
                scale: 4,
                nullable: false,
                defaultValue: 0m,
                oldClrType: typeof(decimal),
                oldType: "decimal(19,4)",
                oldPrecision: 19,
                oldScale: 4,
                oldNullable: true);

            migrationBuilder.CreateIndex(
                name: "UX_ProductPieces_Sold",
                table: "ProductPieces",
                column: "Id",
                unique: true,
                filter: "[SaleDisposition] = 'Sold'");
        }
    }
}
