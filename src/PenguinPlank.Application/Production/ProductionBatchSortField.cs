namespace PenguinPlank.Application.Production;

/// <summary>The fields a production batch list can be sorted by (requirement 3.9).</summary>
public enum ProductionBatchSortField
{
    /// <summary>The target completion date. This is the default.</summary>
    TargetDate,

    /// <summary>The batch priority.</summary>
    Priority,

    /// <summary>The batch status label.</summary>
    Status,

    /// <summary>The instant the batch was created.</summary>
    CreatedAt,
}
