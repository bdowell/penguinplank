using CsCheck;
using PenguinPlank.Domain.Marketing.Publishing;

namespace UnitTests.Marketing.Publishing;

/// <summary>
/// **Feature: social-publishing-g2, Property 15: Facebook limit evaluation reports violations and unverified limits**
/// <para>
/// For any image facts and any facebook limits where each limit is either a value or unverified, the result lists a
/// violation for each set limit that is exceeded, lists none for a limit that is satisfied, and carries an
/// "unverified" note for each limit that is unset.
/// </para>
/// Validates: Requirements 9.3, 9.4
/// </summary>
public sealed class FacebookLimitEvaluationPropertyTests
{
    private const int Iterations = 1000;

    // Small ranges make values land on the inclusive boundaries often.
    private static readonly Gen<ImageFacts> s_genFacts = Gen.Select(
        Gen.Int[1, 40],
        Gen.Int[1, 40],
        Gen.Long[0L, 60L],
        Gen.Enum<ImageFileFormat>(),
        (width, height, byteSize, format) => new ImageFacts(width, height, byteSize, format));

    private static readonly Gen<AspectRatio> s_genRatio = Gen.Select(
        Gen.Int[1, 6],
        Gen.Int[1, 6],
        (numerator, denominator) => new AspectRatio(numerator, denominator));

    private static readonly Gen<FacebookImageLimits> s_genLimits = Gen.Select(
        OrUnverifiedReference(Gen.Enum<ImageFileFormat>().List[0, 7].Select(formats => (IReadOnlyCollection<ImageFileFormat>)formats)),
        OrUnverified(Gen.Long[0L, 60L]),
        OrUnverified(Gen.Int[1, 40]),
        OrUnverified(Gen.Int[1, 40]),
        OrUnverified(s_genRatio),
        OrUnverified(s_genRatio),
        (formats, bytes, minimumWidth, maximumWidth, minimumRatio, maximumRatio) =>
            new FacebookImageLimits(formats, bytes, minimumWidth, maximumWidth, minimumRatio, maximumRatio));

    private static Gen<T?> OrUnverified<T>(Gen<T> gen)
        where T : struct => Gen.Select(Gen.Bool, gen, (isSet, value) => isSet ? value : (T?)null);

    private static Gen<T?> OrUnverifiedReference<T>(Gen<T> gen)
        where T : class => Gen.Select(Gen.Bool, gen, (isSet, value) => isSet ? value : null);

    [Fact]
    public void Check_AnyFactsAndLimits_ReportsExactlyTheExceededSetLimits()
    {
        Gen.Select(s_genFacts, s_genLimits).Sample(
            sample =>
            {
                (ImageFacts facts, FacebookImageLimits limits) = sample;

                ImageCheckResult result = FacebookImagePolicy.Check(facts, limits);

                return Sorted(result.Violations.Select(violation => violation.Limit))
                    .SequenceEqual(Sorted(ExpectedViolations(facts, limits)));
            },
            iter: Iterations);
    }

    [Fact]
    public void Check_AnyFactsAndLimits_ReportsExactlyTheUnsetLimitsAsUnverified()
    {
        Gen.Select(s_genFacts, s_genLimits).Sample(
            sample =>
            {
                (ImageFacts facts, FacebookImageLimits limits) = sample;

                ImageCheckResult result = FacebookImagePolicy.Check(facts, limits);

                List<ImageLimit> expected = ExpectedUnverified(limits);
                return Sorted(result.UnverifiedLimits).SequenceEqual(Sorted(expected))
                    && result.HasUnverifiedLimits == (expected.Count > 0);
            },
            iter: Iterations);
    }

    [Fact]
    public void Check_AllLimitsUnverified_NeverReportsViolationsForValidFacts()
    {
        s_genFacts.Sample(
            facts =>
            {
                ImageCheckResult result = FacebookImagePolicy.Check(facts, FacebookImageLimits.Unverified);

                return result.IsCompliant && result.UnverifiedLimits.Count == 6;
            },
            iter: Iterations);
    }

    private static IEnumerable<ImageLimit> Sorted(IEnumerable<ImageLimit> limits) => limits.OrderBy(limit => limit);

    private static List<ImageLimit> ExpectedViolations(ImageFacts facts, FacebookImageLimits limits)
    {
        var expected = new List<ImageLimit>();

        if (limits.AcceptedFormats is not null && !limits.AcceptedFormats.Contains(facts.Format))
        {
            expected.Add(ImageLimit.Format);
        }

        if (limits.MaximumBytes is { } maximumBytes && facts.ByteSize > maximumBytes)
        {
            expected.Add(ImageLimit.ByteSize);
        }

        if (limits.MinimumWidth is { } minimumWidth && facts.Width < minimumWidth)
        {
            expected.Add(ImageLimit.MinimumWidth);
        }

        if (limits.MaximumWidth is { } maximumWidth && facts.Width > maximumWidth)
        {
            expected.Add(ImageLimit.MaximumWidth);
        }

        // Compare width/height with numerator/denominator by cross multiplication.
        if (limits.MinimumAspectRatio is { } minimumRatio
            && (long)facts.Width * minimumRatio.Denominator < (long)minimumRatio.Numerator * facts.Height)
        {
            expected.Add(ImageLimit.MinimumAspectRatio);
        }

        if (limits.MaximumAspectRatio is { } maximumRatio
            && (long)facts.Width * maximumRatio.Denominator > (long)maximumRatio.Numerator * facts.Height)
        {
            expected.Add(ImageLimit.MaximumAspectRatio);
        }

        return expected;
    }

    private static List<ImageLimit> ExpectedUnverified(FacebookImageLimits limits)
    {
        var expected = new List<ImageLimit>();

        if (limits.AcceptedFormats is null)
        {
            expected.Add(ImageLimit.Format);
        }

        if (limits.MaximumBytes is null)
        {
            expected.Add(ImageLimit.ByteSize);
        }

        if (limits.MinimumWidth is null)
        {
            expected.Add(ImageLimit.MinimumWidth);
        }

        if (limits.MaximumWidth is null)
        {
            expected.Add(ImageLimit.MaximumWidth);
        }

        if (limits.MinimumAspectRatio is null)
        {
            expected.Add(ImageLimit.MinimumAspectRatio);
        }

        if (limits.MaximumAspectRatio is null)
        {
            expected.Add(ImageLimit.MaximumAspectRatio);
        }

        return expected;
    }
}
