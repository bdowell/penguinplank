using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Marketing.Publishing;

namespace PenguinPlank.Application.Marketing.Publishing;

/// <summary>Validates the image limit settings carried by <see cref="SocialPublishingOptions"/>. Pure.</summary>
internal static class ImageLimitOptionsValidator
{
    internal static Result ValidateInstagram(InstagramImageLimits? limits)
    {
        const string option = nameof(SocialPublishingOptions.InstagramImageLimits);
        if (limits is null)
        {
            return SocialPublishingOptions.Fail(option, "must be present.");
        }

        if (limits.MaximumBytes <= 0)
        {
            return SocialPublishingOptions.Fail($"{option}:{nameof(InstagramImageLimits.MaximumBytes)}", "must be positive.");
        }

        if (limits.MinimumWidth <= 0)
        {
            return SocialPublishingOptions.Fail($"{option}:{nameof(InstagramImageLimits.MinimumWidth)}", "must be positive.");
        }

        if (limits.MaximumWidth < limits.MinimumWidth)
        {
            return SocialPublishingOptions.Fail(
                $"{option}:{nameof(InstagramImageLimits.MaximumWidth)}",
                "must be at least the minimum width.");
        }

        return ValidateRatios(option, limits.MinimumAspectRatio, limits.MaximumAspectRatio);
    }

    internal static Result ValidateFacebook(FacebookImageLimits? limits)
    {
        const string option = nameof(SocialPublishingOptions.FacebookImageLimits);
        if (limits is null)
        {
            return SocialPublishingOptions.Fail(option, "must be present.");
        }

        if (limits.AcceptedFormats is { } formats
            && (formats.Count == 0 || formats.Any(format => !Enum.IsDefined(format))))
        {
            return SocialPublishingOptions.Fail(
                $"{option}:{nameof(FacebookImageLimits.AcceptedFormats)}",
                "must be absent (unverified) or list at least one known format.");
        }

        if (limits.MaximumBytes <= 0)
        {
            return SocialPublishingOptions.Fail($"{option}:{nameof(FacebookImageLimits.MaximumBytes)}", "must be positive when set.");
        }

        if (limits.MinimumWidth <= 0)
        {
            return SocialPublishingOptions.Fail($"{option}:{nameof(FacebookImageLimits.MinimumWidth)}", "must be positive when set.");
        }

        if (limits.MaximumWidth <= 0 || limits.MaximumWidth < limits.MinimumWidth)
        {
            return SocialPublishingOptions.Fail(
                $"{option}:{nameof(FacebookImageLimits.MaximumWidth)}",
                "must be positive and at least the minimum width when set.");
        }

        if (limits.MinimumAspectRatio is { } minimum && !IsValid(minimum))
        {
            return SocialPublishingOptions.Fail($"{option}:{nameof(FacebookImageLimits.MinimumAspectRatio)}", "must be a positive ratio.");
        }

        if (limits.MaximumAspectRatio is { } maximum && !IsValid(maximum))
        {
            return SocialPublishingOptions.Fail($"{option}:{nameof(FacebookImageLimits.MaximumAspectRatio)}", "must be a positive ratio.");
        }

        return limits.MinimumAspectRatio is { } low && limits.MaximumAspectRatio is { } high && IsAbove(low, high)
            ? SocialPublishingOptions.Fail(
                $"{option}:{nameof(FacebookImageLimits.MaximumAspectRatio)}",
                "must be at least the minimum aspect ratio.")
            : Result.Success();
    }

    internal static Result ValidateDecode(ImageDecodeLimits? limits)
    {
        // The type's constructor already rejects non-positive values, so only absence needs a check here.
        return limits is null
            ? SocialPublishingOptions.Fail(nameof(SocialPublishingOptions.ImageDecodeLimits), "must be present.")
            : Result.Success();
    }

    private static Result ValidateRatios(string option, AspectRatio minimum, AspectRatio maximum)
    {
        if (!IsValid(minimum))
        {
            return SocialPublishingOptions.Fail($"{option}:{nameof(InstagramImageLimits.MinimumAspectRatio)}", "must be a positive ratio.");
        }

        if (!IsValid(maximum))
        {
            return SocialPublishingOptions.Fail($"{option}:{nameof(InstagramImageLimits.MaximumAspectRatio)}", "must be a positive ratio.");
        }

        return IsAbove(minimum, maximum)
            ? SocialPublishingOptions.Fail(
                $"{option}:{nameof(InstagramImageLimits.MaximumAspectRatio)}",
                "must be at least the minimum aspect ratio.")
            : Result.Success();
    }

    // A default AspectRatio struct is 0:0; only constructed ratios are usable.
    private static bool IsValid(AspectRatio ratio) => ratio.Numerator > 0 && ratio.Denominator > 0;

    private static bool IsAbove(AspectRatio left, AspectRatio right) =>
        (long)left.Numerator * right.Denominator > (long)right.Numerator * left.Denominator;
}
