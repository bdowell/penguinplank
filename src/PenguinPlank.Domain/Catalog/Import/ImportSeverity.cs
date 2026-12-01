namespace PenguinPlank.Domain.Catalog.Import;

/// <summary>The severity of an import Row_Message.</summary>
public enum ImportSeverity
{
    /// <summary>Information only; the row is not affected.</summary>
    Info = 0,

    /// <summary>The row can still be imported, but something was ignored or needs attention.</summary>
    Warning = 1,

    /// <summary>The row cannot be imported.</summary>
    Error = 2,
}
