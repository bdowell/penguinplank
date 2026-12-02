using PenguinPlank.Application.Common;

namespace PenguinPlank.Application.Production;

/// <summary>The filter and paging intent for listing workflow templates.</summary>
public sealed record WorkflowQuery
{
    /// <summary>When <see langword="true"/>, templates that are no longer active are included.</summary>
    public bool IncludeInactive { get; init; }

    /// <summary>The paging intent. Defaults to the first page at the default size.</summary>
    public PageRequest Page { get; init; } = PageRequest.Default;
}
