using System.Text;
using PenguinPlank.Domain.Common;

namespace PenguinPlank.Domain.Dashboard;

/// <summary>
/// Pure rules for the free-text search term (requirement 13.6): validation and escaping so user input is only ever
/// matched literally and never acts as a SQL <c>LIKE</c> wildcard.
/// </summary>
public static class SearchTermPolicy
{
    /// <summary>The longest accepted search term, after trimming.</summary>
    public const int MaximumTermLength = 100;

    /// <summary>The escape character declared in the <c>LIKE</c> clause that uses <see cref="ToContainsPattern"/>.</summary>
    public const string EscapeCharacter = "\\";

    /// <summary>Trims a raw term and rejects a missing or over-long one.</summary>
    /// <param name="rawTerm">The term as submitted, possibly <see langword="null"/>.</param>
    /// <returns>The trimmed term, or a <see cref="ErrorCode.Validation"/> failure.</returns>
    public static Result<string> Normalize(string? rawTerm)
    {
        string term = rawTerm?.Trim() ?? string.Empty;
        if (term.Length == 0)
        {
            return Result.Failure<string>(ErrorCode.Validation, "A search term is required.");
        }

        if (term.Length > MaximumTermLength)
        {
            return Result.Failure<string>(
                ErrorCode.Validation,
                $"A search term must be at most {MaximumTermLength} characters.");
        }

        return Result.Success(term);
    }

    /// <summary>Escapes the <c>LIKE</c> metacharacters <c>%</c>, <c>_</c>, <c>[</c> and the escape character itself.</summary>
    /// <param name="term">The literal text to match.</param>
    /// <returns>The text with each metacharacter prefixed by <see cref="EscapeCharacter"/>.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="term"/> is <see langword="null"/>.</exception>
    public static string EscapeLike(string term)
    {
        ArgumentNullException.ThrowIfNull(term);

        var builder = new StringBuilder(term.Length + 4);
        foreach (char character in term)
        {
            if (character is '\\' or '%' or '_' or '[')
            {
                builder.Append('\\');
            }

            builder.Append(character);
        }

        return builder.ToString();
    }

    /// <summary>Builds a literal "contains" pattern for <c>LIKE ... ESCAPE '\'</c>.</summary>
    /// <param name="term">The literal text to match.</param>
    /// <returns>The escaped term wrapped in <c>%</c> wildcards.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="term"/> is <see langword="null"/>.</exception>
    public static string ToContainsPattern(string term) => "%" + EscapeLike(term) + "%";
}
