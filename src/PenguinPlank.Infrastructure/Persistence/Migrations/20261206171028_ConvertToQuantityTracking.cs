using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PenguinPlank.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ConvertToQuantityTracking : Migration
    {
        // Shopify counts stock per variant, so every variant becomes quantity-tracked and the individual pieces are
        // removed. This is the designed migration TrackingModeChangePolicy allows. The ledger and sale lines are
        // history, so the migration refuses to run when any of them, or any allocation or cost estimate, refers to a
        // piece; nothing is rewritten. Each statement is wrapped in EXEC so it runs in its own batch under sqlcmd -I.
        private const int PieceHistoryErrorNumber = 50010;

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                "EXEC(N'IF EXISTS (SELECT 1 FROM [dbo].[InventoryMovementLines] WHERE [PieceId] IS NOT NULL) "
                + "OR EXISTS (SELECT 1 FROM [dbo].[SaleLines] WHERE [PieceId] IS NOT NULL) "
                + "OR EXISTS (SELECT 1 FROM [dbo].[InventoryAllocations] WHERE [PieceId] IS NOT NULL) "
                + "OR EXISTS (SELECT 1 FROM [dbo].[ChannelAllocations] WHERE [PieceId] IS NOT NULL) "
                + "OR EXISTS (SELECT 1 FROM [dbo].[CostEstimates] WHERE [PieceId] IS NOT NULL) "
                + $"THROW {PieceHistoryErrorNumber}, N''Pieces have stock, sale, allocation or cost history; convert them by hand before applying ConvertToQuantityTracking.'', 1;');");
            migrationBuilder.Sql(
                "EXEC(N'DELETE m FROM [dbo].[PieceMedia] m WHERE EXISTS (SELECT 1 FROM [dbo].[ProductPieces] p WHERE p.[Id] = m.[OwnerId]);');");
            migrationBuilder.Sql("EXEC(N'DELETE FROM [dbo].[PieceWoods];');");
            migrationBuilder.Sql("EXEC(N'DELETE FROM [dbo].[ProductPieces];');");
            migrationBuilder.Sql(
                "EXEC(N'UPDATE [dbo].[ProductVariants] SET [TrackingMode] = N''Quantity'' WHERE [TrackingMode] = N''Serialized'';');");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Not reversible: the deleted pieces and the variants' previous tracking modes are not kept.
        }
    }
}
