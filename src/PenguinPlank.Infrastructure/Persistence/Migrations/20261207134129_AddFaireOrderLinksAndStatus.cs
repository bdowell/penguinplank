using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PenguinPlank.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddFaireOrderLinksAndStatus : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<byte[]>(
                name: "RowVersion",
                table: "FaireOrders",
                type: "rowversion",
                rowVersion: true,
                nullable: false,
                defaultValue: new byte[0]);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "ShippedAtUtc",
                table: "FaireOrders",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ShopifyOrderReference",
                table: "FaireOrders",
                type: "nvarchar(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "MatchVerifiedAtUtc",
                table: "FaireOrderLines",
                type: "datetimeoffset",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "RowVersion",
                table: "FaireOrders");

            migrationBuilder.DropColumn(
                name: "ShippedAtUtc",
                table: "FaireOrders");

            migrationBuilder.DropColumn(
                name: "ShopifyOrderReference",
                table: "FaireOrders");

            migrationBuilder.DropColumn(
                name: "MatchVerifiedAtUtc",
                table: "FaireOrderLines");
        }
    }
}
