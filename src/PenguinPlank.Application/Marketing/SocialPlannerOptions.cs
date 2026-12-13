using System.Globalization;
using PenguinPlank.Domain.Common;

namespace PenguinPlank.Application.Marketing;

/// <summary>
/// Validated settings for the content planner. The composition root binds the
/// <c>SocialPlanner</c> configuration section to this plain object.
/// </summary>
public sealed class SocialPlannerOptions
{
    /// <summary>The configuration section name.</summary>
    public const string SectionName = "SocialPlanner";

    /// <summary>The default stock freshness limit in hours.</summary>
    public const int DefaultStockFreshnessHours = 24;

    /// <summary>The smallest allowed stock freshness limit in hours.</summary>
    public const int MinimumStockFreshnessHours = 1;

    /// <summary>The largest allowed stock freshness limit in hours.</summary>
    public const int MaximumStockFreshnessHours = 168;

    /// <summary>
    /// The longest age, in hours, of a Shopify stock sync that still counts as fresh. Allowed range is
    /// <see cref="MinimumStockFreshnessHours"/> to <see cref="MaximumStockFreshnessHours"/>.
    /// </summary>
    public int StockFreshnessHours { get; set; } = DefaultStockFreshnessHours;

    /// <summary>The freshness limit as a duration. Only meaningful when <see cref="Validate"/> succeeds.</summary>
    public TimeSpan FreshnessLimit => TimeSpan.FromHours(StockFreshnessHours);

    /// <summary>Checks that every setting is in range.</summary>
    /// <returns>Success, or a validation failure naming the allowed range.</returns>
    public Result Validate()
    {
        if (StockFreshnessHours is < MinimumStockFreshnessHours or > MaximumStockFreshnessHours)
        {
            return Result.Failure(
                ErrorCode.Validation,
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"SocialPlanner:StockFreshnessHours must be between {MinimumStockFreshnessHours} and {MaximumStockFreshnessHours}."));
        }

        return Result.Success();
    }
}
