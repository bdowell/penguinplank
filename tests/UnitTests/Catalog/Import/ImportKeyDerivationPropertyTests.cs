using CsCheck;
using PenguinPlank.Domain.Catalog.Import;

namespace PenguinPlank.UnitTests.Catalog.Import;

/// <summary>
/// Property 20 (requirement 6.16), <em>External key derivation</em>, and the derivation half of
/// Property 14 (requirements 4.13, 20.9), <em>Variant name derivation</em>. Pure value tests; no
/// storage or application startup is needed.
/// </summary>
public sealed class ImportKeyDerivationPropertyTests
{
    private const int Iterations = 1000;

    private const int OptionCount = 3;

    /// <summary>A small alphabet heavy on the characters the key format escapes, plus case and padding.</summary>
    private const string KeyAlphabet = "aA|\\ ";

    private const string DefaultTitle = "Default Title";

    private const string NameSeparator = " / ";

    private static readonly string?[] s_optionChoices =
    [
        null,
        string.Empty,
        "  ",
        "Large",
        " Walnut ",
        "default title",
        DefaultTitle,
        "Red / Blue",
    ];

    private static readonly string[] s_pipeJoined = ["a|b", string.Empty, string.Empty];
    private static readonly string[] s_pipeSplit = ["a", "b", string.Empty];
    private static readonly string[] s_trailingBackslash = ["a\\", "b", string.Empty];
    private static readonly string[] s_leadingBackslash = ["a", "\\b", string.Empty];
    private static readonly string?[] s_largeAndDefaultTitle = ["Large", DefaultTitle];

    private static readonly Gen<string> s_genKeyPart =
        Gen.String[Gen.Char[KeyAlphabet], 0, 4];

    private static readonly Gen<(string Handle, List<string> Options)> s_genTuple =
        Gen.Select(s_genKeyPart, s_genKeyPart.List[OptionCount, OptionCount]);

    private static readonly Gen<string?> s_genOptionValue =
        Gen.Int[0, s_optionChoices.Length - 1].Select(index => s_optionChoices[index]);

    private static readonly Gen<List<string?>> s_genOptionValues =
        s_genOptionValue.List[0, 4];

    [Fact]
    public void VariantKey_AnyTwoTuples_EqualExactlyWhenNormalizedTuplesAreEqual()
    {
        Gen.Select(s_genTuple, s_genTuple).Sample(
            pair =>
            {
                (string Handle, List<string> Options) left = pair.Item1;
                (string Handle, List<string> Options) right = pair.Item2;

                string leftKey = ImportKeyBuilder.VariantKey(left.Handle, left.Options);
                string rightKey = ImportKeyBuilder.VariantKey(right.Handle, right.Options);

                Assert.Equal(AreNormalizedEqual(left, right), leftKey == rightKey);
            },
            iter: Iterations);
    }

    [Fact]
    public void VariantKey_CaseAndPaddingVariantOfSameTuple_ProducesSameKey()
    {
        s_genTuple.Sample(
            tuple =>
            {
                string original = ImportKeyBuilder.VariantKey(tuple.Handle, tuple.Options);
                List<string> variedOptions = tuple.Options.ConvertAll(option => " " + option.ToUpperInvariant() + "\t");

                string varied = ImportKeyBuilder.VariantKey(" " + tuple.Handle.ToUpperInvariant() + " ", variedOptions);

                Assert.Equal(original, varied);
            },
            iter: Iterations);
    }

    [Fact]
    public void ProductKey_AnyHandle_NeverEqualsAVariantKey()
    {
        s_genTuple.Sample(
            tuple =>
            {
                string productKey = ImportKeyBuilder.ProductKey(tuple.Handle);
                string variantKey = ImportKeyBuilder.VariantKey(tuple.Handle, tuple.Options);

                Assert.StartsWith("p:", productKey, StringComparison.Ordinal);
                Assert.StartsWith("v:", variantKey, StringComparison.Ordinal);
                Assert.NotEqual(productKey, variantKey);
            },
            iter: Iterations);
    }

    [Fact]
    public void VariantKey_PartsContainingSeparatorOrEscape_DifferFromTuplesWithDifferentParts()
    {
        // Splitting "a|b" into two parts must not collide with the single part, and a trailing
        // backslash must not swallow the separator that follows it.
        Assert.NotEqual(
            ImportKeyBuilder.VariantKey("h", s_pipeJoined),
            ImportKeyBuilder.VariantKey("h", s_pipeSplit));
        Assert.NotEqual(
            ImportKeyBuilder.VariantKey("h", s_trailingBackslash),
            ImportKeyBuilder.VariantKey("h", s_leadingBackslash));
    }

    [Fact]
    public void IsWithinMaxLength_KeyOverLimit_IsRejectedAndKeyAtLimitAccepted()
    {
        Gen.Int[0, 12].Sample(
            overshoot =>
            {
                string atLimit = new string('a', ImportKeyBuilder.MaxLength - "p:".Length);
                string overLimit = new string('a', ImportKeyBuilder.MaxLength - "p:".Length + 1 + overshoot);

                Assert.True(ImportKeyBuilder.IsWithinMaxLength(ImportKeyBuilder.ProductKey(atLimit)));
                Assert.False(ImportKeyBuilder.IsWithinMaxLength(ImportKeyBuilder.ProductKey(overLimit)));
            },
            iter: Iterations);
    }

    [Fact]
    public void Build_AnyOptionValues_JoinsNonEmptyValuesInOrderOrIsAbsentForDefaultTitle()
    {
        s_genOptionValues.Sample(
            optionValues =>
            {
                List<string> expectedParts = optionValues
                    .Where(value => !string.IsNullOrWhiteSpace(value))
                    .Select(value => value!.Trim())
                    .ToList();
                bool onlyDefaultTitle = expectedParts.Count == 1
                    && string.Equals(expectedParts[0], DefaultTitle, StringComparison.OrdinalIgnoreCase);
                string? expected = expectedParts.Count == 0 || onlyDefaultTitle
                    ? null
                    : string.Join(NameSeparator, expectedParts);

                string? actual = VariantNameBuilder.Build(optionValues);

                Assert.Equal(expected, actual);
            },
            iter: Iterations);
    }

    [Fact]
    public void Build_DefaultTitleAmongOtherValues_IsKeptAsNormalPart()
    {
        Assert.Equal("Large / Default Title", VariantNameBuilder.Build(s_largeAndDefaultTitle));
    }

    [Fact]
    public void Build_JoinedNameOverMaxLength_ExceedsLimitSoCallerCanReject()
    {
        Gen.Int[0, 20].Sample(
            overshoot =>
            {
                int firstLength = VariantNameBuilder.MaxLength - NameSeparator.Length - 1 + overshoot;
                string?[] values = [new string('x', firstLength), "y"];

                string? name = VariantNameBuilder.Build(values);

                Assert.NotNull(name);
                Assert.Equal(firstLength + NameSeparator.Length + 1, name.Length);
                Assert.Equal(overshoot >= 1, name.Length > VariantNameBuilder.MaxLength);
            },
            iter: Iterations);
    }

    private static bool AreNormalizedEqual(
        (string Handle, List<string> Options) left,
        (string Handle, List<string> Options) right)
    {
        return Normalize(left.Handle) == Normalize(right.Handle)
            && left.Options.Select(Normalize).SequenceEqual(right.Options.Select(Normalize));
    }

    private static string Normalize(string value)
    {
        return value.Trim().ToLowerInvariant();
    }
}
