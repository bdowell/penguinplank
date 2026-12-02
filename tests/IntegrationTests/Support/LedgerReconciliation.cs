using Microsoft.Data.SqlClient;

namespace IntegrationTests.Support;

/// <summary>One variant and Location whose stored balance differs from the replayed ledger.</summary>
/// <param name="VariantId">The variant.</param>
/// <param name="LocationId">The Location.</param>
/// <param name="BalanceQuantity">The stored <c>InventoryBalance</c> quantity (zero when no row exists).</param>
/// <param name="ReplayedQuantity">The signed sum of the ledger lines (zero when no lines exist).</param>
public sealed record LedgerMismatch(Guid VariantId, Guid LocationId, int BalanceQuantity, int ReplayedQuantity);

/// <summary>
/// Compares the <c>InventoryBalances</c> projection with a replay of the append-only ledger for every
/// variant and Location in a database (requirements 1.9 and 18.11). A movement adds its line quantity
/// to its destination Location and removes it from its source Location. The replay is computed in SQL,
/// independently of the application code that writes the balances, so a defect in a write path cannot
/// hide itself.
/// </summary>
public static class LedgerReconciliation
{
    private const string MismatchSql = """
        WITH Signed AS (
            SELECT line.VariantId, movement.DestinationLocationId AS LocationId, CAST(line.Quantity AS bigint) AS Quantity
            FROM InventoryMovementLines AS line
            JOIN InventoryMovements AS movement ON movement.Id = line.InventoryMovementId
            WHERE movement.DestinationLocationId IS NOT NULL
            UNION ALL
            SELECT line.VariantId, movement.SourceLocationId, -CAST(line.Quantity AS bigint)
            FROM InventoryMovementLines AS line
            JOIN InventoryMovements AS movement ON movement.Id = line.InventoryMovementId
            WHERE movement.SourceLocationId IS NOT NULL
        ),
        Replay AS (
            SELECT VariantId, LocationId, SUM(Quantity) AS Quantity
            FROM Signed
            GROUP BY VariantId, LocationId
        )
        SELECT COALESCE(balance.VariantId, replay.VariantId),
               COALESCE(balance.LocationId, replay.LocationId),
               ISNULL(balance.Quantity, 0),
               ISNULL(replay.Quantity, 0)
        FROM InventoryBalances AS balance
        FULL OUTER JOIN Replay AS replay
            ON replay.VariantId = balance.VariantId AND replay.LocationId = balance.LocationId
        WHERE ISNULL(balance.Quantity, 0) <> ISNULL(replay.Quantity, 0);
        """;

    private const string LineCountSql = "SELECT COUNT_BIG(*) FROM InventoryMovementLines;";

    /// <summary>Finds every variant and Location whose balance does not equal its replayed ledger.</summary>
    /// <param name="connectionString">The database to inspect.</param>
    /// <param name="cancellationToken">A token to cancel the query.</param>
    /// <returns>The mismatches; empty when the balances reconcile.</returns>
    public static async Task<IReadOnlyList<LedgerMismatch>> FindMismatchesAsync(
        string connectionString,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        await using SqlConnection connection = new(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using SqlCommand command = new(MismatchSql, connection);
        List<LedgerMismatch> mismatches = [];
        await using SqlDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            mismatches.Add(new LedgerMismatch(
                reader.GetGuid(0),
                reader.GetGuid(1),
                reader.GetInt32(2),
                checked((int)reader.GetInt64(3))));
        }

        return mismatches;
    }

    /// <summary>Counts ledger lines, so a reconciliation over an empty ledger cannot pass vacuously.</summary>
    /// <param name="connectionString">The database to inspect.</param>
    /// <param name="cancellationToken">A token to cancel the query.</param>
    /// <returns>The number of <c>InventoryMovementLines</c> rows.</returns>
    public static async Task<long> CountLedgerLinesAsync(string connectionString, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        await using SqlConnection connection = new(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using SqlCommand command = new(LineCountSql, connection);
        return (long)(await command.ExecuteScalarAsync(cancellationToken))!;
    }
}
