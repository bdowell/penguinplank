namespace PenguinPlank.Contracts.Production;

/// <summary>The transport shape of one StageHistory entry of a line or sublot.</summary>
public sealed record StageHistoryEntryResponse
{
    /// <summary>The history entry identifier.</summary>
    public Guid HistoryId { get; init; }

    /// <summary>Whether the entry is a <c>Transition</c> or an Owner <c>Correction</c>.</summary>
    public string EntryType { get; init; } = string.Empty;

    /// <summary>The stage the line left, or <see langword="null"/> when none was recorded.</summary>
    public Guid? PriorStageId { get; init; }

    /// <summary>The stage the line entered.</summary>
    public Guid StageId { get; init; }

    /// <summary>The user who submitted the entry.</summary>
    public Guid ActorUserId { get; init; }

    /// <summary>The instant the line entered the stage.</summary>
    public DateTimeOffset EnteredAtUtc { get; init; }

    /// <summary>The optional note the actor supplied.</summary>
    public string? Note { get; init; }

    /// <summary>The wait override reason or correction reason, or <see langword="null"/>.</summary>
    public string? Reason { get; init; }

    /// <summary>The disposition note recorded with the entry, or <see langword="null"/>.</summary>
    public string? Disposition { get; init; }
}
