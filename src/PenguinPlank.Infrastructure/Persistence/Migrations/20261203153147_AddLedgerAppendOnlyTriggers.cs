using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PenguinPlank.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddLedgerAppendOnlyTriggers : Migration
    {
        // Requirement 1.4: the Stock_Ledger is append-only. INSTEAD OF triggers reject every UPDATE and DELETE
        // on both ledger tables for any login, so the rule holds even when a client bypasses the application.
        // The messages deliberately omit row data. EXEC keeps CREATE TRIGGER first in its own batch.
        private const int AppendOnlyErrorNumber = 50001;

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                $"EXEC(N'CREATE TRIGGER [dbo].[TR_InventoryMovements_AppendOnly] ON [dbo].[InventoryMovements] INSTEAD OF UPDATE, DELETE AS BEGIN THROW {AppendOnlyErrorNumber}, N''InventoryMovements is append-only: rows cannot be updated or deleted.'', 1; END');");
            migrationBuilder.Sql(
                $"EXEC(N'CREATE TRIGGER [dbo].[TR_InventoryMovementLines_AppendOnly] ON [dbo].[InventoryMovementLines] INSTEAD OF UPDATE, DELETE AS BEGIN THROW {AppendOnlyErrorNumber}, N''InventoryMovementLines is append-only: rows cannot be updated or deleted.'', 1; END');");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP TRIGGER [dbo].[TR_InventoryMovementLines_AppendOnly];");
            migrationBuilder.Sql("DROP TRIGGER [dbo].[TR_InventoryMovements_AppendOnly];");
        }
    }
}
