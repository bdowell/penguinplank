using CsCheck;
using PenguinPlank.Domain.Marketing.Publishing;

namespace UnitTests.Marketing.Publishing;

/// <summary>
/// **Feature: social-publishing-g2, Property 10: Page tasks gate the Facebook connection**
/// <para>
/// For any set of Page tasks returned for the configured Page, <see cref="PageTaskPolicy"/> allows the connection if and only
/// if the set contains CREATE_CONTENT, MANAGE and MODERATE; otherwise the decision names exactly the missing tasks. Names are
/// trimmed and compared case-insensitively, unknown tasks neither grant nor block, a null list fails closed, and order and
/// duplicates never change the result.
/// </para>
/// Validates: Requirements 6.3, 6.4
/// </summary>
public sealed class PageTaskPropertyTests
{
    private const int Iterations = 1000;

    private static readonly string[] s_required = ["CREATE_CONTENT", "MANAGE", "MODERATE"];

    // Kinds 0-2 are the required tasks and 3-8 are look-alike or unrelated tasks that must be ignored.
    private static readonly string[] s_nonRequired = ["ANALYZE", "ADVERTISE", "CREATE", "MANAGE_ALL", "CREATE CONTENT", "MODERATE_X"];

    private static readonly string?[] s_blanks = [null, string.Empty, " ", "\t", " \r\n "];

    private static readonly string[] s_padding = [string.Empty, " ", "  ", "\t", "\r\n"];

    private static readonly Gen<(int Kind, int Casing, int Lead, int Trail)> s_genEntry = Gen.Select(
        Gen.Int[0, s_required.Length + s_nonRequired.Length + s_blanks.Length - 1],
        Gen.Int[0, 2],
        Gen.Int[0, s_padding.Length - 1],
        Gen.Int[0, s_padding.Length - 1]);

    private static readonly Gen<List<(int Kind, int Casing, int Lead, int Trail)>> s_genEntries = s_genEntry.List[0, 12];

    private static readonly Gen<List<(int Kind, int Casing, int Lead, int Trail)>> s_genNonRequiredEntries =
        Gen.Select(
            Gen.Int[s_required.Length, s_required.Length + s_nonRequired.Length - 1],
            Gen.Int[0, 2],
            Gen.Int[0, s_padding.Length - 1],
            Gen.Int[0, s_padding.Length - 1]).List[0, 12];

    private static string? Render((int Kind, int Casing, int Lead, int Trail) entry)
    {
        int blankStart = s_required.Length + s_nonRequired.Length;
        if (entry.Kind >= blankStart)
        {
            return s_blanks[entry.Kind - blankStart];
        }

        string name = entry.Kind < s_required.Length ? s_required[entry.Kind] : s_nonRequired[entry.Kind - s_required.Length];
        string cased = entry.Casing switch
        {
            0 => name,
            1 => name.ToLowerInvariant(),
            _ => string.Concat(name.Select((c, i) => i % 2 == 0 ? char.ToLowerInvariant(c) : char.ToUpperInvariant(c))),
        };

        return s_padding[entry.Lead] + cased + s_padding[entry.Trail];
    }

    private static List<string?> RenderAll(List<(int Kind, int Casing, int Lead, int Trail)> entries)
    {
        return [.. entries.Select(Render)];
    }

    // Independent model: which required tasks have at least one entry of that kind.
    private static string[] ExpectedMissing(List<(int Kind, int Casing, int Lead, int Trail)> entries)
    {
        return [.. s_required.Where((_, index) => !entries.Any(entry => entry.Kind == index))];
    }

    [Fact]
    public void Evaluate_AnyTaskList_AllowsExactlyWhenAllRequiredPresentAndNamesMissing()
    {
        s_genEntries.Sample(
            entries =>
            {
                PageTaskDecision decision = PageTaskPolicy.Evaluate(RenderAll(entries));
                string[] expected = ExpectedMissing(entries);

                return decision.IsAllowed == (expected.Length == 0)
                    && decision.MissingTasks.SequenceEqual(expected)
                    && decision.MissingTasks.SequenceEqual(decision.MissingTasks.Distinct().Order(StringComparer.Ordinal));
            },
            iter: Iterations);
    }

    [Fact]
    public void Evaluate_NullList_IsNeverAllowedAndReportsAllThreeMissing()
    {
        Gen.Int[0, 100].Sample(
            _ =>
            {
                PageTaskDecision decision = PageTaskPolicy.Evaluate(null);

                return !decision.IsAllowed && decision.MissingTasks.SequenceEqual(s_required);
            },
            iter: Iterations);
    }

    [Fact]
    public void Evaluate_OnlyUnknownOrBlankTasks_NeverGrantsAccess()
    {
        s_genNonRequiredEntries.Sample(
            entries =>
            {
                PageTaskDecision decision = PageTaskPolicy.Evaluate(RenderAll(entries));

                return !decision.IsAllowed && decision.MissingTasks.SequenceEqual(s_required);
            },
            iter: Iterations);
    }

    [Fact]
    public void Evaluate_AddingUnknownOrBlankTasks_NeverChangesTheResult()
    {
        Gen.Select(s_genEntries, s_genNonRequiredEntries).Sample(
            sample =>
            {
                (var entries, var extras) = sample;
                PageTaskDecision before = PageTaskPolicy.Evaluate(RenderAll(entries));
                PageTaskDecision after = PageTaskPolicy.Evaluate(RenderAll([.. entries, .. extras]));

                return before.IsAllowed == after.IsAllowed && before.MissingTasks.SequenceEqual(after.MissingTasks);
            },
            iter: Iterations);
    }

    [Fact]
    public void Evaluate_ReorderedOrDuplicatedTasks_GiveTheSameResult()
    {
        Gen.Select(s_genEntries, Gen.Int[0, 12]).Sample(
            sample =>
            {
                (var entries, int rotation) = sample;
                PageTaskDecision original = PageTaskPolicy.Evaluate(RenderAll(entries));

                var reversed = RenderAll(entries);
                reversed.Reverse();
                int offset = entries.Count == 0 ? 0 : rotation % entries.Count;
                var rotated = RenderAll([.. entries.Skip(offset), .. entries.Take(offset)]);
                var duplicated = RenderAll([.. entries, .. entries]);

                return new[] { reversed, rotated, duplicated }.All(
                    list =>
                    {
                        PageTaskDecision other = PageTaskPolicy.Evaluate(list);
                        return other.IsAllowed == original.IsAllowed && other.MissingTasks.SequenceEqual(original.MissingTasks);
                    });
            },
            iter: Iterations);
    }
}
