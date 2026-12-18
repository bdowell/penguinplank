using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PenguinPlank.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddExcludedOrdersTable : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ExcludedOrders",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    FaireOrderId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ExcludedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    ExcludedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Reason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ExcludedOrders", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ExcludedOrders_AspNetUsers_ExcludedByUserId",
                        column: x => x.ExcludedByUserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ExcludedOrders_FaireOrders_FaireOrderId",
                        column: x => x.FaireOrderId,
                        principalTable: "FaireOrders",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ExcludedOrders_ExcludedByUserId",
                table: "ExcludedOrders",
                column: "ExcludedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_ExcludedOrders_FaireOrderId",
                table: "ExcludedOrders",
                column: "FaireOrderId",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ExcludedOrders");
        }
    }
}
