namespace PenguinPlank.Domain.Marketing.Publishing;

/// <summary>An exact width-to-height ratio held as a fraction, so boundaries compare without rounding.</summary>
public readonly record struct AspectRatio
{
    /// <summary>Initializes a new instance of the <see cref="AspectRatio"/> struct.</summary>
    /// <param name="numerator">The width part, greater than zero.</param>
    /// <param name="denominator">The height part, greater than zero.</param>
    public AspectRatio(int numerator, int denominator)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(numerator, 0);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(denominator, 0);
        Numerator = numerator;
        Denominator = denominator;
    }

    /// <summary>Gets the 4:5 ratio (0.8).</summary>
    public static AspectRatio FourToFive { get; } = new(4, 5);

    /// <summary>Gets the 1.91:1 ratio.</summary>
    public static AspectRatio OnePointNineOneToOne { get; } = new(191, 100);

    /// <summary>Gets the width part.</summary>
    public int Numerator { get; }

    /// <summary>Gets the height part.</summary>
    public int Denominator { get; }

    /// <summary>Compares the ratio of a pixel size with this ratio exactly.</summary>
    /// <param name="width">The width in pixels, greater than zero.</param>
    /// <param name="height">The height in pixels, greater than zero.</param>
    /// <returns>A negative number when width:height is below this ratio, zero when equal, positive when above.</returns>
    public int CompareDimensions(int width, int height)
    {
        long left = (long)width * Denominator;
        long right = (long)Numerator * height;
        return left.CompareTo(right);
    }
}
