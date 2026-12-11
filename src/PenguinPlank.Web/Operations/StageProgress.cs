using System.Globalization;

namespace PenguinPlank.Web.Operations;

/// <summary>How far a production line has moved through its stages.</summary>
/// <param name="Filled">The number of filled segments (the current stage number, or 0 when unknown).</param>
/// <param name="Total">The number of stages.</param>
/// <param name="IsContinuous">Whether to draw one continuous bar instead of one segment per stage.</param>
/// <param name="Text">"stage X of Y", or <see langword="null"/> when the stage is unknown.</param>
/// <param name="AccessibleText">A label for assistive technology.</param>
public sealed record StageProgress(int Filled, int Total, bool IsContinuous, string? Text, string AccessibleText);

/// <summary>Builds the <see cref="StageProgress"/> shown for a production line.</summary>
public static class StageProgressBuilder
{
    /// <summary>The largest stage count drawn as separate segments; larger counts use a continuous bar.</summary>
    public const int MaximumSegments = 10;

    /// <summary>
    /// Builds the progress model. Inputs are clamped rather than rejected: a negative stage count is treated as 0,
    /// and a stage number below 0 or above the stage count is treated as unknown (0) when below and as the stage count when above.
    /// </summary>
    /// <param name="stageNumber">The 1-based number of the current stage, or 0 when unknown.</param>
    /// <param name="stageCount">The number of stages in the workflow.</param>
    /// <returns>The progress model.</returns>
    public static StageProgress Build(int stageNumber, int stageCount)
    {
        int total = Math.Max(stageCount, 0);
        int filled = Math.Clamp(stageNumber, 0, total);
        bool isContinuous = total > MaximumSegments;

        if (filled == 0)
        {
            return new StageProgress(0, total, isContinuous, null, "Unknown stage");
        }

        string position = string.Create(CultureInfo.InvariantCulture, $"{filled} of {total}");
        return new StageProgress(filled, total, isContinuous, "stage " + position, "Stage " + position);
    }
}
