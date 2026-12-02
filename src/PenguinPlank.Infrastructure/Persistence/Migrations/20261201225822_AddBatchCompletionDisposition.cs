using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PenguinPlank.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddBatchCompletionDisposition : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "ReworkQuantity",
                table: "ProductionBatchLines",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "ScrapQuantity",
                table: "ProductionBatchLines",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "ScrapReason",
                table: "ProductionBatchLines",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "ScrapRecordedAtUtc",
                table: "ProductionBatchLines",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "ScrapRecordedByUserId",
                table: "ProductionBatchLines",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_ProductionBatchLines_ReworkQuantity",
                table: "ProductionBatchLines",
                sql: "[ReworkQuantity] >= 0");

            migrationBuilder.AddCheckConstraint(
                name: "CK_ProductionBatchLines_ScrapQuantity",
                table: "ProductionBatchLines",
                sql: "[ScrapQuantity] >= 0");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_ProductionBatchLines_ReworkQuantity",
                table: "ProductionBatchLines");

            migrationBuilder.DropCheckConstraint(
                name: "CK_ProductionBatchLines_ScrapQuantity",
                table: "ProductionBatchLines");

            migrationBuilder.DropColumn(
                name: "ReworkQuantity",
                table: "ProductionBatchLines");

            migrationBuilder.DropColumn(
                name: "ScrapQuantity",
                table: "ProductionBatchLines");

            migrationBuilder.DropColumn(
                name: "ScrapReason",
                table: "ProductionBatchLines");

            migrationBuilder.DropColumn(
                name: "ScrapRecordedAtUtc",
                table: "ProductionBatchLines");

            migrationBuilder.DropColumn(
                name: "ScrapRecordedByUserId",
                table: "ProductionBatchLines");
        }
    }
}
