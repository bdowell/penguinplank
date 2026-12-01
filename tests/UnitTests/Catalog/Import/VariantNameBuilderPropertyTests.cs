using CsCheck;
using PenguinPlank.Domain.Catalog;
using PenguinPlank.Domain.Catalog.Import;
using PenguinPlank.Domain.Common;

namespace PenguinPlank.UnitTests.Catalog.Import;

/// <summary>
/// Property 14, derivation half (requirements 4.13, 20.9): the derived Variant_Name equals the
/// non-empty option values joined with <c> / </c> in option order, is absent for the single
/// <c>Default Title</c> value, and is rejected as a validation failure when over 200 characters.
/// The update and create policy half lives in <c>VariantNamePolicyPropertyTests</c>.
/// </summary>
public sealed class VariantNameBuilderPropertyTests
{
    private const int Iterations = 1000;

    private static readonly Gen<string?> s_genOption =
        Gen.Select(Gen.Int[0, 3], Gen.String[Gen.Char["abXY "], 1, 5])
        .Select(parts => parts.Item1 switch
        {
            0 => null,
            1 => "   ",
            _ => parts.Item2,
        });

    private static readonly Gen<string?[]> s_genOptions = s_genOption.Array[0, 3];

    [Fact]
    public void Build_AnyOptionValues_JoinsNonEmptyValuesInOrderOrIsAbsent()
    {
        // Feature: catalog-csv-import, Property 14: Variant name derivation and update policy
        s_genOptions.Sample(
            options =>
            {
                string[] expectedParts = [.. options
                    .Where(option => !string.IsNullOrWhiteSpace(option))
                    .Select(option => option!.Trim())];

                string? name = VariantNameBuilder.Build(options);

                bool onlyDefaultTitle = expectedParts.Length == 1
                    && string.Equals(expectedParts[0], "Default Title", StringComparison.OrdinalIgnoreCase);
                if (expectedParts.Length == 0 || onlyDefaultTitle)
                {
                    Assert.Null(name);
                }
                else
                {
                    Assert.Equal(string.Join(" / ", expectedParts), name);
                }
            },
            iter: Iterations);
    }

    [Fact]
    public void Build_SingleDefaultTitleInAnyCase_IsAbsent()
    {
        // Feature: catalog-csv-import, Property 14: Variant name derivation and update policy
        Gen.Select(Gen.Bool.Array[13], Gen.Int[0, 2], Gen.Int[0, 2]).Sample(
            parts =>
            {
                char[] letters = [.. "Default Title".Select((letter, index) =>
                    parts.Item1[index] ? char.ToUpperInvariant(letter) : char.ToLowerInvariant(letter))];
                string?[] options = [null, new string(letters), null];

                Assert.Null(VariantNameBuilder.Build(options));
            },
            iter: Iterations);
    }

    [Fact]
    public void NormalizeForCreate_DerivedNameAroundLimit_FailsOnlyOverTwoHundredCharacters()
    {
        // Feature: catalog-csv-import, Property 14: Variant name derivation and update policy
        Gen.Select(Gen.Int[80, 120], Gen.Int[80, 120]).Sample(
            lengths =>
            {
                string?[] options = [new string('a', lengths.Item1), new string('b', lengths.Item2), null];

                string? derived = VariantNameBuilder.Build(options);
                Result<string?> result = VariantNamePolicy.NormalizeForCreate(derived);

                int joinedLength = lengths.Item1 + " / ".Length + lengths.Item2;
                Assert.Equal(joinedLength > VariantNameBuilder.MaxLength, !result.IsSuccess);
            },
            iter: Iterations);
    }
}
