using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PenguinPlank.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddRetailerNamesAndBatchEvents : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "EventId",
                table: "ProductionBatches",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "TargetDateFromEvent",
                table: "ProductionBatches",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "RetailerName",
                table: "FaireOrders",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "RetailerNameSetManually",
                table: "FaireOrders",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateIndex(
                name: "IX_ProductionBatches_EventId",
                table: "ProductionBatches",
                column: "EventId");

            migrationBuilder.AddForeignKey(
                name: "FK_ProductionBatches_Events_EventId",
                table: "ProductionBatches",
                column: "EventId",
                principalTable: "Events",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_ProductionBatches_Events_EventId",
                table: "ProductionBatches");

            migrationBuilder.DropIndex(
                name: "IX_ProductionBatches_EventId",
                table: "ProductionBatches");

            migrationBuilder.DropColumn(
                name: "EventId",
                table: "ProductionBatches");

            migrationBuilder.DropColumn(
                name: "TargetDateFromEvent",
                table: "ProductionBatches");

            migrationBuilder.DropColumn(
                name: "RetailerName",
                table: "FaireOrders");

            migrationBuilder.DropColumn(
                name: "RetailerNameSetManually",
                table: "FaireOrders");
        }
    }
}
