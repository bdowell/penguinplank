namespace PenguinPlank.Domain.Catalog.Import;

/// <summary>Stable codes for file-level import failures, where the whole file is rejected.</summary>
public enum ImportFileErrorCode
{
    /// <summary>The file has no content.</summary>
    Empty,

    /// <summary>The file has a header but no data records.</summary>
    NoDataRecords,

    /// <summary>The bytes are not valid UTF-8 or begin with a UTF-16 or UTF-32 byte order mark.</summary>
    Encoding,

    /// <summary>The file has more data records than allowed.</summary>
    TooManyRecords,

    /// <summary>The header has more columns than allowed.</summary>
    TooManyColumns,

    /// <summary>A field is longer than allowed.</summary>
    FieldTooLong,

    /// <summary>A quoted field is never closed.</summary>
    UnclosedQuote,

    /// <summary>The header names the same column twice.</summary>
    DuplicateColumn,

    /// <summary>A required column is missing from the header.</summary>
    MissingRequiredColumn,
}
