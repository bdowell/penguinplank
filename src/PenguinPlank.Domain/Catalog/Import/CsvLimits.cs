namespace PenguinPlank.Domain.Catalog.Import;

/// <summary>
/// The bounds applied to an uploaded CSV file (requirement 1). Supplied explicitly to the pure
/// parser; it is never read from configuration inside domain code.
/// </summary>
/// <param name="MaxFileBytes">Largest accepted file size in bytes.</param>
/// <param name="MaxRecords">Largest accepted number of data records.</param>
/// <param name="MaxColumns">Largest accepted number of header columns.</param>
/// <param name="MaxFieldLength">Largest accepted field length in characters.</param>
public sealed record CsvLimits(int MaxFileBytes, int MaxRecords, int MaxColumns, int MaxFieldLength)
{
    /// <summary>The default maximum file size, 10 MiB.</summary>
    public const int DefaultMaxFileBytes = 10_485_760;

    /// <summary>The default maximum number of data records.</summary>
    public const int DefaultMaxRecords = 10_000;

    /// <summary>The default maximum number of columns.</summary>
    public const int DefaultMaxColumns = 250;

    /// <summary>The default maximum field length in characters.</summary>
    public const int DefaultMaxFieldLength = 65_536;

    /// <summary>The limits required by requirement 1.</summary>
    public static CsvLimits Default { get; } = new(
        DefaultMaxFileBytes,
        DefaultMaxRecords,
        DefaultMaxColumns,
        DefaultMaxFieldLength);

    /// <summary>Gets the largest accepted file size in bytes.</summary>
    public int MaxFileBytes { get; init; } = Require(MaxFileBytes, nameof(MaxFileBytes));

    /// <summary>Gets the largest accepted number of data records.</summary>
    public int MaxRecords { get; init; } = Require(MaxRecords, nameof(MaxRecords));

    /// <summary>Gets the largest accepted number of header columns.</summary>
    public int MaxColumns { get; init; } = Require(MaxColumns, nameof(MaxColumns));

    /// <summary>Gets the largest accepted field length in characters.</summary>
    public int MaxFieldLength { get; init; } = Require(MaxFieldLength, nameof(MaxFieldLength));

    private static int Require(int value, string name)
    {
        if (value <= 0)
        {
            throw new ArgumentOutOfRangeException(name, value, "A CSV limit must be positive.");
        }

        return value;
    }
}
