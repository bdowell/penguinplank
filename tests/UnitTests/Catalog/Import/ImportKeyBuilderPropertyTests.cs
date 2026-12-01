using CsCheck;
using PenguinPlank.Domain.Catalog.Import;

namespace PenguinPlank.UnitTests.Catalog.Import;

/// <summary>
/// Property 20: <em>External key derivation.</em> Two (Handle, option values) tuples produce the
/// same variant key if and only if they are equal after trimming and lowercasing; a product key
/// never equals a variant key; parts containing <c>|</c> or <c>\</c> never collide with other
/// tuples; and a key over 200 characters is outside the allowed length. Pure value tests.
/// </summary>
public sealed class ImportKeyBuilderPropertyTests
{
    private const int Iterations = 1000;

    // Small alphabet with separators, escape characters, case pairs and padding so collisions are common.
    private const string PartAlphabet = "aA|\\ \t";

    private static readonly Gen<string> s_genPart = Gen.String[Gen.Char[PartAlphabet], 0, 4];

    private static readonly Gen<Tuple> s_genTuple =
        Gen.Select(s_genPart, s_genPart, s_genPart, s_genPart)
        .Select(parts => new Tuple(parts.Item1, [parts.Item2, parts.Item3, parts.Item4]));

    private static readonly Gen<(Tuple First, Tuple Second)> s_genPair =
        Gen.Select(s_genTuple, s_genTuple, Gen.Bool, Gen.Bool)
        .Select(parts => (parts.Item1, parts.Item3 ? Perturb(parts.Item1, parts.Item4) : parts.Item2));

    [Fact]
    public void VariantKey_AnyTwoTuples_EqualIffEqualAfterTrimAndLowercase()
    {
        // Feature: catalog-csv-import, Property 20: External key derivation
        s_genPair.Sample(
            pair =>
            {
                string firstKey = ImportKeyBuilder.VariantKey(pair.First.Handle, pair.First.Options);
                string secondKey = ImportKeyBuilder.VariantKey(pair.Second.Handle, pair.Second.Options);

                bool tuplesEqual = pair.First.Normalized().SequenceEqual(pair.Second.Normalized());

                Assert.Equal(tuplesEqual, firstKey == secondKey);
            },
            iter: Iterations);
    }

    [Fact]
    public void ProductKey_AnyTwoHandles_EqualIffEqualAfterTrimAndLowercase()
    {
        // Feature: catalog-csv-import, Property 20: External key derivation
        Gen.Select(s_genPart, s_genPart).Sample(
            handles =>
            {
                bool handlesEqual = ImportKeyBuilder.Normalize(handles.Item1) == ImportKeyBuilder.Normalize(handles.Item2);

                Assert.Equal(
                    handlesEqual,
                    ImportKeyBuilder.ProductKey(handles.Item1) == ImportKeyBuilder.ProductKey(handles.Item2));
            },
            iter: Iterations);
    }

    [Fact]
    public void Keys_AnyTuple_ProductKeyNeverEqualsVariantKey()
    {
        // Feature: catalog-csv-import, Property 20: External key derivation
        Gen.Select(s_genTuple, s_genTuple).Sample(
            pair =>
            {
                string productKey = ImportKeyBuilder.ProductKey(pair.Item1.Handle);
                string variantKey = ImportKeyBuilder.VariantKey(pair.Item2.Handle, pair.Item2.Options);

                Assert.NotEqual(productKey, variantKey);
                Assert.NotEqual(
                    ImportKeyBuilder.ProductIdentifierKey(pair.Item1.Handle),
                    ImportKeyBuilder.VariantIdentifierKey(pair.Item2.Handle));
            },
            iter: Iterations);
    }

    [Fact]
    public void IsWithinMaxLength_HandleAroundLimit_RejectsKeysOver200Characters()
    {
        // Feature: catalog-csv-import, Property 20: External key derivation
        Gen.Int[190, 210].Sample(
            handleLength =>
            {
                string key = ImportKeyBuilder.ProductKey(new string('x', handleLength));

                // "p:" adds two characters to the handle.
                Assert.Equal(handleLength + 2 <= ImportKeyBuilder.MaxLength, ImportKeyBuilder.IsWithinMaxLength(key));
            },
            iter: Iterations);
    }

    private static Tuple Perturb(Tuple source, bool upperCase)
    {
        static string Change(string value, bool upper)
        {
            return " " + (upper ? value.ToUpperInvariant() : value.ToLowerInvariant()) + "\t";
        }

        return new Tuple(
            Change(source.Handle, upperCase),
            [.. source.Options.Select(option => Change(option, upperCase))]);
    }

    private sealed record Tuple(string Handle, IReadOnlyList<string> Options)
    {
        public IEnumerable<string> Normalized()
        {
            yield return ImportKeyBuilder.Normalize(Handle);
            foreach (string option in Options)
            {
                yield return ImportKeyBuilder.Normalize(option);
            }
        }
    }
}
