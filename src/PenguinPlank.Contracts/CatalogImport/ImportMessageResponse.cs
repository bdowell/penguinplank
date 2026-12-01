namespace PenguinPlank.Contracts.CatalogImport;

/// <summary>
/// One row or file message produced by the import planner (requirements 5.6, 7.7).
/// </summary>
/// <remarks>
/// A standalone Contracts DTO. <see cref="Code"/> is a stable upper-snake-case string such as
/// <c>SKU_REQUIRED</c>; <see cref="Severity"/> is a stable string ("Info", "Warning", or "Error").
/// </remarks>
public sealed record ImportMessageResponse
{
    /// <summary>The stable message code.</summary>
    public required string Code { get; init; }

    /// <summary>The severity as a stable string ("Info", "Warning", or "Error").</summary>
    public required string Severity { get; init; }

    /// <summary>The one-based record number the message refers to.</summary>
    public required int RecordNumber { get; init; }

    /// <summary>The one-based line number on which the record starts.</summary>
    public required int LineNumber { get; init; }

    /// <summary>The source column the message refers to, when one applies.</summary>
    public string? Column { get; init; }

    /// <summary>The human-readable description.</summary>
    public required string Description { get; init; }
}
