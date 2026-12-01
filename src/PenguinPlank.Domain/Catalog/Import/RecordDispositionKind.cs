namespace PenguinPlank.Domain.Catalog.Import;

/// <summary>How the mapper classified one file record.</summary>
public enum RecordDispositionKind
{
    /// <summary>The record produced a variant candidate.</summary>
    Variant = 0,

    /// <summary>The record carries only image columns and is skipped.</summary>
    ImageOnly = 1,

    /// <summary>The record has only empty fields and is skipped.</summary>
    Empty = 2,

    /// <summary>The parser rejected the record.</summary>
    ParseError = 3,

    /// <summary>The record produced no variant candidate because its Handle or Variant SKU is blank.</summary>
    HandleError = 4,
}
