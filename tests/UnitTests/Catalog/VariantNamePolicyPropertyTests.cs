using CsCheck;
using PenguinPlank.Domain.Catalog;
using PenguinPlank.Domain.Common;

namespace UnitTests.Catalog;

/// <summary>
/// Property 14 (requirements 20.3, 20.4, 20.9), the update and create half: <em>Variant name
/// update policy.</em> For any existing and requested name, <see cref="VariantNamePolicy.ResolveForUpdate"/>
/// keeps the existing name for <see langword="null"/>, clears it for a blank request, stores the
/// trimmed value otherwise, and rejects a trimmed value over 200 characters;
/// <see cref="VariantNamePolicy.NormalizeForCreate"/> trims and treats blank as absent. Pure value
/// test; no storage or application startup is needed. The derivation half is covered by task 6.2.
/// </summary>
public sealed class VariantNamePolicyPropertyTests
{
    private const int Iterations = 1000;

    private const string NameAlphabet = "aB1-/ \t\u00A0";

    private const string WhitespaceAlphabet = " \t\r\n\u00A0";

    /// <summary>Arbitrary short text mixing letters and whitespace, so blank values are common.</summary>
    private static readonly Gen<string> s_genShortText =
        Gen.String[Gen.Char[NameAlphabet], 0, 6];

    /// <summary>Arbitrary text that is whitespace only, including the empty string.</summary>
    private static readonly Gen<string> s_genBlank =
        Gen.String[Gen.Char[WhitespaceAlphabet], 0, 6];

    private static readonly Gen<string?> s_genNullableText =
        Gen.Select(Gen.Bool, s_genShortText).Select(pair => pair.Item1 ? null : (string?)pair.Item2);

    /// <summary>
    /// Text whose trimmed length is within five of the 200-character limit, surrounded by
    /// whitespace padding that must not count toward the limit.
    /// </summary>
    private static readonly Gen<(string Requested, int TrimmedLength)> s_genAroundLimit =
        Gen.Select(
            Gen.Int[VariantNamePolicy.MaximumLength - 5, VariantNamePolicy.MaximumLength + 5],
            Gen.String[Gen.Char[WhitespaceAlphabet], 0, 4],
            Gen.String[Gen.Char[WhitespaceAlphabet], 0, 4])
        .Select(parts =>
            (parts.Item2 + new string('x', parts.Item1) + parts.Item3, parts.Item1));

    [Fact]
    public void ResolveForUpdate_NullRequest_ReturnsExistingNameUnchanged()
    {
        s_genNullableText.Sample(
            existing =>
            {
                Result<string?> result = VariantNamePolicy.ResolveForUpdate(existing, null);

                Assert.True(result.IsSuccess);
                Assert.Equal(existing, result.Value);
            },
            iter: Iterations);
    }

    [Fact]
    public void ResolveForUpdate_BlankRequest_ClearsTheName()
    {
        Gen.Select(s_genNullableText, s_genBlank).Sample(
            input =>
            {
                Result<string?> result = VariantNamePolicy.ResolveForUpdate(input.Item1, input.Item2);

                Assert.True(result.IsSuccess);
                Assert.Null(result.Value);
            },
            iter: Iterations);
    }

    [Fact]
    public void ResolveForUpdate_NonBlankRequest_ReturnsTrimmedRequestIgnoringExisting()
    {
        Gen.Select(s_genNullableText, s_genShortText).Sample(
            input =>
            {
                (string? existing, string requested) = input;
                Result<string?> result = VariantNamePolicy.ResolveForUpdate(existing, requested);

                if (string.IsNullOrWhiteSpace(requested))
                {
                    Assert.True(result.IsSuccess);
                    Assert.Null(result.Value);
                    return;
                }

                Assert.True(result.IsSuccess);
                Assert.Equal(requested.Trim(), result.Value);
            },
            iter: Iterations);
    }

    [Fact]
    public void ResolveForUpdate_AnyLengthAroundLimit_RejectsOnlyWhenTrimmedValueExceedsLimit()
    {
        Gen.Select(s_genNullableText, s_genAroundLimit).Sample(
            input =>
            {
                (string? existing, (string requested, int trimmedLength)) = input;
                Result<string?> result = VariantNamePolicy.ResolveForUpdate(existing, requested);

                if (trimmedLength > VariantNamePolicy.MaximumLength)
                {
                    Assert.True(result.IsFailure);
                    Assert.Equal(ErrorCode.Validation, result.Error.Code);
                    return;
                }

                Assert.True(result.IsSuccess);
                Assert.Equal(requested.Trim(), result.Value);
            },
            iter: Iterations);
    }

    [Fact]
    public void NormalizeForCreate_AnyText_TrimsAndTreatsBlankAsAbsent()
    {
        s_genNullableText.Sample(
            requested =>
            {
                Result<string?> result = VariantNamePolicy.NormalizeForCreate(requested);

                Assert.True(result.IsSuccess);
                Assert.Equal(
                    string.IsNullOrWhiteSpace(requested) ? null : requested.Trim(),
                    result.Value);
            },
            iter: Iterations);
    }

    [Fact]
    public void NormalizeForCreate_AnyLengthAroundLimit_RejectsOnlyWhenTrimmedValueExceedsLimit()
    {
        s_genAroundLimit.Sample(
            input =>
            {
                Result<string?> result = VariantNamePolicy.NormalizeForCreate(input.Requested);

                if (input.TrimmedLength > VariantNamePolicy.MaximumLength)
                {
                    Assert.True(result.IsFailure);
                    Assert.Equal(ErrorCode.Validation, result.Error.Code);
                    return;
                }

                Assert.True(result.IsSuccess);
                Assert.Equal(input.Requested.Trim(), result.Value);
            },
            iter: Iterations);
    }

    [Fact]
    public void ResolveForUpdate_AnyInput_AgreesWithNormalizeForCreateWhenRequestIsPresent()
    {
        Gen.Select(s_genNullableText, s_genAroundLimit).Sample(
            input =>
            {
                Result<string?> update = VariantNamePolicy.ResolveForUpdate(input.Item1, input.Item2.Requested);
                Result<string?> create = VariantNamePolicy.NormalizeForCreate(input.Item2.Requested);

                Assert.Equal(create.IsSuccess, update.IsSuccess);
                if (create.IsSuccess)
                {
                    Assert.Equal(create.Value, update.Value);
                }
            },
            iter: Iterations);
    }
}
