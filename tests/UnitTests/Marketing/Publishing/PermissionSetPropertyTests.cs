using CsCheck;
using PenguinPlank.Domain.Marketing.Publishing;

namespace UnitTests.Marketing.Publishing;

/// <summary>
/// **Feature: social-publishing-g2, Property 4: Granted-permission evaluation is exact set comparison**
/// <para>
/// For any expected permission set and any granted permission set, <see cref="PermissionSetEvaluator"/> reports as missing
/// exactly the expected permissions that are not granted and as extra exactly the granted permissions that are not expected.
/// Names are compared after trimming and lower-casing, blank names are ignored, duplicates collapse, results are sorted, and
/// the order and duplication of the inputs never change the result.
/// </para>
/// Validates: Requirements 3.7, 8.6
/// </summary>
public sealed class PermissionSetPropertyTests
{
    private const int Iterations = 1000;
    private const int MaximumEntries = 14;

    // Canonical (already normalized) fake permission names: the four MVP names plus fake extras.
    private static readonly string[] s_pool =
    [
        "pages_manage_posts",
        "instagram_basic",
        "instagram_content_publish",
        "pages_read_engagement",
        "fake_future_scope",
        "fake_extra_permission",
        "fake_beta_scope",
        "fake_admin_scope",
    ];

    private static readonly string[] s_padding = ["", "", " ", "  ", "\t", "\r\n", " \t "];
    private static readonly string?[] s_blanks = [null, "", " ", "   ", "\t", "\r\n"];

    // One input entry: a pool index, a casing mode and padding on each side, or a blank.
    private static readonly Gen<string?> s_genEntry = Gen.Frequency(
        (1, Gen.OneOfConst(s_blanks)),
        (9, Gen.Select(Gen.Int[0, s_pool.Length - 1], Gen.Int[0, 3], Gen.Int[0, s_padding.Length - 1], Gen.Int[0, s_padding.Length - 1])
            .Select<(int, int, int, int), string?>(parts => Variant(parts.Item1, parts.Item2, parts.Item3, parts.Item4))));

    private static readonly Gen<List<string?>> s_genNames = s_genEntry.List[0, MaximumEntries];

    private static string Variant(int poolIndex, int casing, int left, int right)
    {
        string name = s_pool[poolIndex];
        string cased = casing switch
        {
            0 => name,
            1 => name.ToUpperInvariant(),
            2 => char.ToUpperInvariant(name[0]) + name[1..],
            _ => string.Concat(name.Select((c, i) => i % 2 == 0 ? char.ToUpperInvariant(c) : c)),
        };
        return s_padding[left] + cased + s_padding[right];
    }

    // Independent model: every non-blank entry contains exactly one pool name, so the set is read from the content.
    private static HashSet<string> ModelSet(IEnumerable<string?> names)
    {
        var set = new HashSet<string>(StringComparer.Ordinal);
        foreach (string? name in names)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                continue;
            }

            string match = s_pool.Single(canonical => name.Contains(canonical, StringComparison.OrdinalIgnoreCase));
            set.Add(match);
        }

        return set;
    }

    private static List<string> Ordered(IEnumerable<string> names) => [.. names.Order(StringComparer.Ordinal)];

    [Fact]
    public void Evaluate_AnyExpectedAndGranted_MissingAndExtraAreExactSetDifferences()
    {
        Gen.Select(s_genNames, s_genNames).Sample(
            sample =>
            {
                (List<string?> expected, List<string?> granted) = sample;
                HashSet<string> expectedSet = ModelSet(expected);
                HashSet<string> grantedSet = ModelSet(granted);

                PermissionSetEvaluation result = PermissionSetEvaluator.Evaluate(expected, granted);

                return result.Missing.SequenceEqual(Ordered(expectedSet.Except(grantedSet)))
                    && result.Extra.SequenceEqual(Ordered(grantedSet.Except(expectedSet)));
            },
            iter: Iterations);
    }

    [Fact]
    public void Evaluate_AnyExpectedAndGranted_FlagsFollowTheEmptinessOfMissingAndExtra()
    {
        Gen.Select(s_genNames, s_genNames).Sample(
            sample =>
            {
                (List<string?> expected, List<string?> granted) = sample;
                HashSet<string> expectedSet = ModelSet(expected);
                HashSet<string> grantedSet = ModelSet(granted);

                PermissionSetEvaluation result = PermissionSetEvaluator.Evaluate(expected, granted);

                bool missingEmpty = expectedSet.IsSubsetOf(grantedSet);
                bool extraEmpty = grantedSet.IsSubsetOf(expectedSet);
                return result.HasAllRequired == missingEmpty
                    && result.IsExactMatch == (missingEmpty && extraEmpty)
                    && result.IsExactMatch == expectedSet.SetEquals(grantedSet);
            },
            iter: Iterations);
    }

    [Fact]
    public void Evaluate_AnyInputs_ResultsAreSortedAndDistinctNormalizedNames()
    {
        Gen.Select(s_genNames, s_genNames).Sample(
            sample =>
            {
                (List<string?> expected, List<string?> granted) = sample;

                PermissionSetEvaluation result = PermissionSetEvaluator.Evaluate(expected, granted);

                return IsSortedDistinctAndNormalized(result.Missing) && IsSortedDistinctAndNormalized(result.Extra);
            },
            iter: Iterations);
    }

    [Fact]
    public void Evaluate_ReorderedOrDuplicatedInputs_ReturnTheSameResult()
    {
        Gen.Select(s_genNames, s_genNames).Sample(
            sample =>
            {
                (List<string?> expected, List<string?> granted) = sample;
                PermissionSetEvaluation baseline = PermissionSetEvaluator.Evaluate(expected, granted);

                List<string?> expectedReversed = [.. expected];
                expectedReversed.Reverse();
                List<string?> grantedReversed = [.. granted];
                grantedReversed.Reverse();
                PermissionSetEvaluation reordered = PermissionSetEvaluator.Evaluate(expectedReversed, grantedReversed);
                PermissionSetEvaluation duplicated = PermissionSetEvaluator.Evaluate([.. expected, .. expected], [.. granted, .. granted, .. granted]);

                return SameResult(baseline, reordered) && SameResult(baseline, duplicated);
            },
            iter: Iterations);
    }

    [Fact]
    public void Evaluate_GrantedOnly_ComparesAgainstTheMvpSet()
    {
        s_genNames.Sample(
            granted =>
            {
                HashSet<string> mvp = ModelSet(
                    ["pages_manage_posts", "instagram_basic", "instagram_content_publish", "pages_read_engagement"]);
                HashSet<string> grantedSet = ModelSet(granted);

                PermissionSetEvaluation result = PermissionSetEvaluator.Evaluate(granted);

                return result.Missing.SequenceEqual(Ordered(mvp.Except(grantedSet)))
                    && result.Extra.SequenceEqual(Ordered(grantedSet.Except(mvp)));
            },
            iter: Iterations);
    }

    private static bool SameResult(PermissionSetEvaluation left, PermissionSetEvaluation right)
    {
        return left.Missing.SequenceEqual(right.Missing, StringComparer.Ordinal)
            && left.Extra.SequenceEqual(right.Extra, StringComparer.Ordinal);
    }

    private static bool IsSortedDistinctAndNormalized(IReadOnlyList<string> names)
    {
        return names.SequenceEqual(names.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal), StringComparer.Ordinal)
            && names.All(name => name.Length > 0 && name == name.Trim() && !name.Any(char.IsUpper));
    }
}
