using System.Globalization;
using System.Text;
using PenguinPlank.Domain.Inventory;

namespace PenguinPlank.Infrastructure.Persistence.ReferenceData;

/// <summary>
/// Defines the Phase B reference data that every environment receives through the reviewed
/// migration deployment step, and builds the idempotent T-SQL that inserts it.
/// </summary>
/// <remarks>
/// <para>
/// Requirements 17.7 and 17.8: the Workshop Location, the default Quarantine Location, and the
/// default board Workflow_Template are seeded as <b>editable reference data</b>. Owners can
/// rename, deactivate, reorder, or omit them afterwards, so the script never overwrites an
/// existing row and never re-adds stages to a workflow that already exists.
/// </para>
/// <para>
/// This class seeds no stock, balances, movements, pieces, or sales. Demonstration data must
/// never reach production; any future development/test example data belongs in test fixtures
/// and must be clearly marked and opt-in.
/// </para>
/// <para>
/// The SQL is generated from these constants by a pure function so the content and the
/// idempotency guards can be unit-tested without a database (coding-standards §1).
/// </para>
/// </remarks>
public static class PhaseBReferenceData
{
    /// <summary>The fixed identifier of the seeded Workshop Location.</summary>
    public static readonly Guid WorkshopLocationId = new("5b1c1f0e-2d4a-4c55-9a52-7e0a6f5a0001");

    /// <summary>The fixed identifier of the seeded default Quarantine Location.</summary>
    public static readonly Guid QuarantineLocationId = new("5b1c1f0e-2d4a-4c55-9a52-7e0a6f5a0002");

    /// <summary>The fixed identifier of the seeded default board Workflow_Template.</summary>
    public static readonly Guid DefaultBoardWorkflowId = new("5b1c1f0e-2d4a-4c55-9a52-7e0a6f5a0003");

    /// <summary>The unique location code of the Workshop Location.</summary>
    public const string WorkshopLocationCode = "WORKSHOP";

    /// <summary>The display name of the Workshop Location.</summary>
    public const string WorkshopLocationName = "Workshop";

    /// <summary>The unique location code of the default Quarantine Location.</summary>
    public const string QuarantineLocationCode = "QUARANTINE";

    /// <summary>The display name of the default Quarantine Location.</summary>
    public const string QuarantineLocationName = "Quarantine";

    /// <summary>The name of the default board Workflow_Template.</summary>
    public const string DefaultBoardWorkflowName = "Default board workflow";

    /// <summary>The description of the default board Workflow_Template.</summary>
    public const string DefaultBoardWorkflowDescription =
        "Default stages for a board, from planning to ready. Editable by the Owner.";

    /// <summary>
    /// The default expected wait, in whole hours, for every seeded stage. Wait durations are
    /// optional and business-specific, so the seed leaves them at zero for the Owner to set.
    /// </summary>
    public const int DefaultExpectedWaitHours = 0;

    private static readonly string[] s_defaultBoardStageNames =
    [
        "Planned",
        "Glue-up",
        "Flatten/Dimension",
        "CNC/Detailing",
        "Sanding",
        "Grain raising",
        "Final sanding",
        "Oiling",
        "Conditioning",
        "Quality check",
        "Ready",
    ];

    /// <summary>The ordered stage names of the default board Workflow_Template.</summary>
    public static IReadOnlyList<string> DefaultBoardStageNames => s_defaultBoardStageNames;

    /// <summary>
    /// Builds the idempotent T-SQL that seeds the Phase B reference data. Running it any number
    /// of times leaves exactly one copy and preserves Owner edits.
    /// </summary>
    /// <returns>A T-SQL batch that is safe to run repeatedly.</returns>
    public static string BuildSeedSql()
    {
        StringBuilder sql = new();

        AppendLocationInsert(sql, WorkshopLocationId, WorkshopLocationCode, WorkshopLocationName, LocationType.Workshop);
        sql.AppendLine();
        AppendLocationInsert(sql, QuarantineLocationId, QuarantineLocationCode, QuarantineLocationName, LocationType.Quarantine);
        sql.AppendLine();
        AppendWorkflowInsert(sql);

        return sql.ToString();
    }

    private static void AppendLocationInsert(
        StringBuilder sql,
        Guid id,
        string locationCode,
        string name,
        LocationType type)
    {
        // The code guard also protects against an Owner-created location that already uses the
        // seeded code, which would otherwise violate the unique LocationCode index.
        sql.AppendLine(CultureInfo.InvariantCulture, $"IF NOT EXISTS (SELECT 1 FROM [Locations] WHERE [Id] = {Literal(id)} OR [LocationCode] = {Literal(locationCode)})");
        sql.AppendLine("BEGIN");
        sql.AppendLine("    INSERT INTO [Locations] ([Id], [LocationCode], [Name], [Type], [EventId], [ActiveFlag], [CreatedAtUtc], [UpdatedAtUtc])");
        sql.AppendLine(CultureInfo.InvariantCulture, $"    VALUES ({Literal(id)}, {Literal(locationCode)}, {Literal(name)}, {Literal(type.ToString())}, NULL, 1, TODATETIMEOFFSET(SYSUTCDATETIME(), 0), TODATETIMEOFFSET(SYSUTCDATETIME(), 0));");
        sql.AppendLine("END;");
    }

    private static void AppendWorkflowInsert(StringBuilder sql)
    {
        // Stages are inserted only together with the workflow row, so an Owner who has omitted
        // or reordered stages never has them re-added by a later run.
        sql.AppendLine(CultureInfo.InvariantCulture, $"IF NOT EXISTS (SELECT 1 FROM [ProductionWorkflows] WHERE [Id] = {Literal(DefaultBoardWorkflowId)})");
        sql.AppendLine("BEGIN");
        sql.AppendLine("    INSERT INTO [ProductionWorkflows] ([Id], [Name], [Description], [ActiveFlag], [CreatedAtUtc], [UpdatedAtUtc])");
        sql.AppendLine(CultureInfo.InvariantCulture, $"    VALUES ({Literal(DefaultBoardWorkflowId)}, {Literal(DefaultBoardWorkflowName)}, {Literal(DefaultBoardWorkflowDescription)}, 1, TODATETIMEOFFSET(SYSUTCDATETIME(), 0), TODATETIMEOFFSET(SYSUTCDATETIME(), 0));");
        sql.AppendLine();
        sql.AppendLine("    INSERT INTO [WorkflowStages] ([Id], [ProductionWorkflowId], [Name], [SequenceOrder], [ExpectedWaitHours], [CreatedAtUtc], [UpdatedAtUtc])");
        sql.AppendLine("    VALUES");

        for (int index = 0; index < s_defaultBoardStageNames.Length; index++)
        {
            string terminator = index == s_defaultBoardStageNames.Length - 1 ? ";" : ",";
            sql.AppendLine(CultureInfo.InvariantCulture, $"        (NEWID(), {Literal(DefaultBoardWorkflowId)}, {Literal(s_defaultBoardStageNames[index])}, {index}, {DefaultExpectedWaitHours}, TODATETIMEOFFSET(SYSUTCDATETIME(), 0), TODATETIMEOFFSET(SYSUTCDATETIME(), 0)){terminator}");
        }

        sql.AppendLine("END;");
    }

    private static string Literal(Guid value) =>
        $"'{value.ToString("D", CultureInfo.InvariantCulture).ToUpperInvariant()}'";

    private static string Literal(string value) =>
        $"N'{value.Replace("'", "''", StringComparison.Ordinal)}'";
}
