using CsCheck;
using PenguinPlank.Application.Common;
using PenguinPlank.Application.Dashboard;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Dashboard;
namespace UnitTests.Dashboard;
/// <summary>
/// Property 57 (requirement 13.6): a search term drawn from a record's own SKU, piece code, product name, or Event name
/// finds that record. The match itself is a SQL <c>LIKE</c> with <see cref="SearchTermPolicy.EscapeCharacter"/> as the
/// escape character, so the tests apply an independent reading of that <c>LIKE</c> pattern to the generated field.
/// Recall through the real reader and SQL Server is covered by <c>SearchRecallIntegrationTests</c>.
/// </summary>
public class SearchRecallPropertyTests
{
    private const int Iterations = 1000;

    // Letters and digits plus every character that is special in a LIKE pattern or that the policy escapes.
    private static readonly Gen<char> s_genFieldCharacter = Gen.OneOf(
        Gen.Char.AlphaNumeric,
        Gen.Const('-'),
        Gen.Const(' '),
        Gen.Const('%'),
        Gen.Const('_'),
        Gen.Const('['),
        Gen.Const(']'),
        Gen.Const('\\'),
        Gen.Const('\''));

    private static readonly Gen<(string Field, string Term)> s_genFieldAndTerm = Gen.Select(
            Gen.String[s_genFieldCharacter, 1, 40],
            Gen.Int[0, 1000],
            Gen.Int[1, 1000],
            (field, startDraw, lengthDraw) =>
            {
                int start = startDraw % field.Length;
                int length = 1 + (lengthDraw % (field.Length - start));
                return (Field: field, Term: field.Substring(start, length));
            })
        .Where(pair => pair.Term.Trim().Length > 0);

    [Fact]
    public void ToContainsPattern_AnySubstringOfAField_MatchesThatField()
    {
        s_genFieldAndTerm.Sample(
            pair =>
            {
                Result<string> term = SearchTermPolicy.Normalize(pair.Term);
                if (term.IsFailure)
                {
                    return false;
                }

                string pattern = SearchTermPolicy.ToContainsPattern(term.Value);
                return LikeMatches(pattern, pair.Field);
            },
            iter: Iterations);
    }

    [Fact]
    public void ToContainsPattern_AnyTermNotContainedInAField_DoesNotMatchThatField()
    {
        Gen.Select(Gen.String[s_genFieldCharacter, 1, 30], Gen.String[s_genFieldCharacter, 1, 10].Where(term => term.Trim().Length > 0)).Sample(
            pair =>
            {
                (string field, string rawTerm) = pair;
                string term = SearchTermPolicy.Normalize(rawTerm).Value;
                bool matches = LikeMatches(SearchTermPolicy.ToContainsPattern(term), field);
                return matches == field.Contains(term, StringComparison.OrdinalIgnoreCase);
            },
            iter: Iterations);
    }

    [Fact]
    public void Normalize_AnyTermWithinTheLimit_KeepsAllInnerCharacters()
    {
        Gen.Select(Gen.String[Gen.Char.AlphaNumeric, 1, SearchTermPolicy.MaximumTermLength], Gen.Int[0, 3], Gen.Int[0, 3]).Sample(
            sample =>
            {
                (string core, int leading, int trailing) = sample;
                Result<string> result = SearchTermPolicy.Normalize(new string(' ', leading) + core + new string(' ', trailing));
                return result.IsSuccess && result.Value == core;
            },
            iter: Iterations);
    }

    [Fact]
    public async Task SearchAsync_AnyTermDrawnFromARecord_AsksTheReaderForThatSubstringAsync()
    {
        await s_genFieldAndTerm.SampleAsync(
            async pair =>
            {
                var reader = new RecordingSearchReader();
                var useCase = new SearchUseCase(reader);
                Result<Page<SearchResultView>> result = await useCase.SearchAsync(
                    "  " + pair.Term + "  ",
                    PageRequest.Default,
                    CancellationToken.None);
                Assert.True(result.IsSuccess);
                Assert.Equal(pair.Term.Trim(), reader.Term);
            },
            iter: Iterations);
    }

    // Reads a LIKE pattern in which '%' matches any run of characters, '\' escapes the next character, and every other
    // character matches itself ignoring case (the database collation is case-insensitive).
    private static bool LikeMatches(string pattern, string value)
    {
        var tokens = new List<(bool IsWildcard, char Literal)>();
        for (int index = 0; index < pattern.Length; index++)
        {
            if (pattern[index] == '\\' && index + 1 < pattern.Length)
            {
                tokens.Add((false, pattern[++index]));
            }
            else if (pattern[index] == '%')
            {
                tokens.Add((true, '\0'));
            }
            else
            {
                tokens.Add((false, pattern[index]));
            }
        }

        return Matches(tokens, 0, value, 0);
    }

    private static bool Matches(List<(bool IsWildcard, char Literal)> tokens, int tokenIndex, string value, int valueIndex)
    {
        if (tokenIndex == tokens.Count)
        {
            return valueIndex == value.Length;
        }

        if (tokens[tokenIndex].IsWildcard)
        {
            for (int skip = valueIndex; skip <= value.Length; skip++)
            {
                if (Matches(tokens, tokenIndex + 1, value, skip))
                {
                    return true;
                }
            }

            return false;
        }

        return valueIndex < value.Length
            && char.ToUpperInvariant(value[valueIndex]) == char.ToUpperInvariant(tokens[tokenIndex].Literal)
            && Matches(tokens, tokenIndex + 1, value, valueIndex + 1);
    }

    private sealed class RecordingSearchReader : ISearchReader
    {
        public string? Term { get; private set; }

        public Task<Page<SearchResultView>> SearchAsync(string term, PageRequest page, CancellationToken cancellationToken)
        {
            Term = term;
            return Task.FromResult(Page.Empty<SearchResultView>(page));
        }
    }
}
