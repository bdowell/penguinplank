using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PenguinPlank.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddMarketsConstraints : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "AllocationId",
                table: "EventPackingItems",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_Events_DateRange",
                table: "Events",
                sql: "[EndDate] >= [StartDate]");

            migrationBuilder.CreateIndex(
                name: "IX_EventPackingItems_AllocationId",
                table: "EventPackingItems",
                column: "AllocationId");

            migrationBuilder.AddCheckConstraint(
                name: "CK_EventPackingItems_ActualQuantity",
                table: "EventPackingItems",
                sql: "[ActualQuantity] >= 0");

            migrationBuilder.AddCheckConstraint(
                name: "CK_EventPackingItems_PlannedQuantity",
                table: "EventPackingItems",
                sql: "[PlannedQuantity] > 0");

            migrationBuilder.AddForeignKey(
                name: "FK_EventPackingItems_InventoryAllocations_AllocationId",
                table: "EventPackingItems",
                column: "AllocationId",
                principalTable: "InventoryAllocations",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_EventPackingItems_InventoryAllocations_AllocationId",
                table: "EventPackingItems");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Events_DateRange",
                table: "Events");

            migrationBuilder.DropIndex(
                name: "IX_EventPackingItems_AllocationId",
                table: "EventPackingItems");

            migrationBuilder.DropCheckConstraint(
                name: "CK_EventPackingItems_ActualQuantity",
                table: "EventPackingItems");

            migrationBuilder.DropCheckConstraint(
                name: "CK_EventPackingItems_PlannedQuantity",
                table: "EventPackingItems");

            migrationBuilder.DropColumn(
                name: "AllocationId",
                table: "EventPackingItems");
        }
    }
}
