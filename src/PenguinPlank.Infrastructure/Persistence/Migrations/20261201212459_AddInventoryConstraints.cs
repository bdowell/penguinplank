using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PenguinPlank.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddInventoryConstraints : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "CurrentLocationId",
                table: "ProductPieces",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SaleDisposition",
                table: "ProductPieces",
                type: "nvarchar(32)",
                maxLength: 32,
                nullable: false,
                defaultValue: "None");

            // Backfill so the NOT NULL + CHECK constraints cannot fail on pre-existing rows.
            migrationBuilder.Sql(
                "UPDATE [InventoryAllocations] SET [State] = 'Reserved' WHERE [State] IS NULL OR [State] NOT IN ('Reserved', 'Fulfilled', 'Released')");

            migrationBuilder.AlterColumn<string>(
                name: "State",
                table: "InventoryAllocations",
                type: "nvarchar(32)",
                maxLength: 32,
                nullable: false,
                defaultValue: "Reserved",
                oldClrType: typeof(string),
                oldType: "nvarchar(32)",
                oldMaxLength: 32,
                oldNullable: true);

            migrationBuilder.AddColumn<int>(
                name: "FulfilledQuantity",
                table: "InventoryAllocations",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.CreateIndex(
                name: "IX_ProductPieces_CurrentLocationId",
                table: "ProductPieces",
                column: "CurrentLocationId");

            migrationBuilder.CreateIndex(
                name: "UX_ProductPieces_Sold",
                table: "ProductPieces",
                column: "Id",
                unique: true,
                filter: "[SaleDisposition] = 'Sold'");

            migrationBuilder.AddCheckConstraint(
                name: "CK_ProductPieces_SaleDisposition",
                table: "ProductPieces",
                sql: "[SaleDisposition] IN ('None', 'Sold', 'Returned')");

            migrationBuilder.CreateIndex(
                name: "UX_Locations_EventId_Event",
                table: "Locations",
                column: "EventId",
                unique: true,
                filter: "[Type] = 'Event'");

            migrationBuilder.CreateIndex(
                name: "IX_InventoryMovementLines_PieceId",
                table: "InventoryMovementLines",
                column: "PieceId",
                filter: "[PieceId] IS NOT NULL");

            migrationBuilder.AddCheckConstraint(
                name: "CK_InventoryMovementLines_Quantity",
                table: "InventoryMovementLines",
                sql: "[Quantity] > 0");

            migrationBuilder.AddCheckConstraint(
                name: "CK_InventoryBalances_Quantity",
                table: "InventoryBalances",
                sql: "[Quantity] >= 0");

            migrationBuilder.CreateIndex(
                name: "IX_InventoryAllocations_EventId_VariantId",
                table: "InventoryAllocations",
                columns: new[] { "EventId", "VariantId" });

            migrationBuilder.AddCheckConstraint(
                name: "CK_InventoryAllocations_AllocatedQuantity",
                table: "InventoryAllocations",
                sql: "[AllocatedQuantity] > 0");

            migrationBuilder.AddCheckConstraint(
                name: "CK_InventoryAllocations_FulfilledQuantity",
                table: "InventoryAllocations",
                sql: "[FulfilledQuantity] >= 0 AND [FulfilledQuantity] <= [AllocatedQuantity]");

            migrationBuilder.AddCheckConstraint(
                name: "CK_InventoryAllocations_State",
                table: "InventoryAllocations",
                sql: "[State] IN ('Reserved', 'Fulfilled', 'Released')");

            migrationBuilder.AddForeignKey(
                name: "FK_ProductPieces_Locations_CurrentLocationId",
                table: "ProductPieces",
                column: "CurrentLocationId",
                principalTable: "Locations",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_ProductPieces_Locations_CurrentLocationId",
                table: "ProductPieces");

            migrationBuilder.DropIndex(
                name: "IX_ProductPieces_CurrentLocationId",
                table: "ProductPieces");

            migrationBuilder.DropIndex(
                name: "UX_ProductPieces_Sold",
                table: "ProductPieces");

            migrationBuilder.DropCheckConstraint(
                name: "CK_ProductPieces_SaleDisposition",
                table: "ProductPieces");

            migrationBuilder.DropIndex(
                name: "UX_Locations_EventId_Event",
                table: "Locations");

            migrationBuilder.DropIndex(
                name: "IX_InventoryMovementLines_PieceId",
                table: "InventoryMovementLines");

            migrationBuilder.DropCheckConstraint(
                name: "CK_InventoryMovementLines_Quantity",
                table: "InventoryMovementLines");

            migrationBuilder.DropCheckConstraint(
                name: "CK_InventoryBalances_Quantity",
                table: "InventoryBalances");

            migrationBuilder.DropIndex(
                name: "IX_InventoryAllocations_EventId_VariantId",
                table: "InventoryAllocations");

            migrationBuilder.DropCheckConstraint(
                name: "CK_InventoryAllocations_AllocatedQuantity",
                table: "InventoryAllocations");

            migrationBuilder.DropCheckConstraint(
                name: "CK_InventoryAllocations_FulfilledQuantity",
                table: "InventoryAllocations");

            migrationBuilder.DropCheckConstraint(
                name: "CK_InventoryAllocations_State",
                table: "InventoryAllocations");

            migrationBuilder.DropColumn(
                name: "CurrentLocationId",
                table: "ProductPieces");

            migrationBuilder.DropColumn(
                name: "SaleDisposition",
                table: "ProductPieces");

            migrationBuilder.DropColumn(
                name: "FulfilledQuantity",
                table: "InventoryAllocations");

            migrationBuilder.AlterColumn<string>(
                name: "State",
                table: "InventoryAllocations",
                type: "nvarchar(32)",
                maxLength: 32,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "nvarchar(32)",
                oldMaxLength: 32);
        }
    }
}
