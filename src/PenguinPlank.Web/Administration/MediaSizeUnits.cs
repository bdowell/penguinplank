namespace PenguinPlank.Web.Administration;

/// <summary>
/// Converts media size thresholds between the stored byte count and the megabyte value shown on the
/// Settings page (1 MB = 1,048,576 bytes). An unchanged shown value keeps the loaded byte count so that
/// display rounding never alters a stored value.
/// </summary>
public static class MediaSizeUnits
{
    /// <summary>The number of bytes in one megabyte.</summary>
    public const long BytesPerMegabyte = 1_048_576;

    /// <summary>The number of decimal places shown for a value that is not a whole number of megabytes.</summary>
    public const int MegabyteDecimals = 2;

    /// <summary>Converts a byte count to the megabyte value shown to the user.</summary>
    /// <param name="bytes">The stored byte count.</param>
    /// <returns>
    /// The exact whole number of megabytes when the bytes divide evenly, otherwise the value rounded to
    /// two decimals with <see cref="MidpointRounding.AwayFromZero"/>.
    /// </returns>
    public static decimal ToMegabytes(long bytes)
    {
        if (bytes % BytesPerMegabyte == 0)
        {
            return bytes / BytesPerMegabyte;
        }

        return Math.Round((decimal)bytes / BytesPerMegabyte, MegabyteDecimals, MidpointRounding.AwayFromZero);
    }

    /// <summary>Converts a megabyte value entered by the user to a byte count.</summary>
    /// <param name="megabytes">The entered megabytes, or <see langword="null"/> when the field is empty.</param>
    /// <returns>
    /// The byte count rounded to the nearest byte with <see cref="MidpointRounding.AwayFromZero"/>, or
    /// <see langword="null"/> when the value is empty, zero, negative, below one byte after rounding, or too
    /// large to store as a byte count.
    /// </returns>
    public static long? ToBytes(decimal? megabytes)
    {
        if (megabytes is not { } value || value <= 0m)
        {
            return null;
        }

        if (value > (decimal)long.MaxValue / BytesPerMegabyte)
        {
            return null;
        }

        decimal bytes = Math.Round(value * BytesPerMegabyte, 0, MidpointRounding.AwayFromZero);
        return bytes < 1m ? null : (long)bytes;
    }

    /// <summary>Chooses the byte count to save for a size field.</summary>
    /// <param name="shownMegabytes">The megabyte value currently in the field.</param>
    /// <param name="loadedBytes">The byte count loaded from the server.</param>
    /// <returns>
    /// <paramref name="loadedBytes"/> when the field still shows <see cref="ToMegabytes(long)"/> of a positive
    /// loaded value; otherwise the result of <see cref="ToBytes(decimal?)"/> for the shown value.
    /// </returns>
    public static long? Resolve(decimal? shownMegabytes, long loadedBytes)
    {
        if (loadedBytes > 0 && shownMegabytes == ToMegabytes(loadedBytes))
        {
            return loadedBytes;
        }

        return ToBytes(shownMegabytes);
    }
}
