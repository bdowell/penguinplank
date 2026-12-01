using PenguinPlank.Domain.Catalog;
using PenguinPlank.Domain.Common;

namespace UnitTests.Catalog;

/// <summary>
/// Example tests for <see cref="VariantNamePolicy"/> (requirements 20.3, 20.4, 20.9). Property 14
/// is covered separately by the property tests.
/// </summary>
public class VariantNamePolicyTests
{
    [Fact]
    public void ResolveForUpdate_NullRequested_KeepsExisting()
    {
        Result<string?> result = VariantNamePolicy.ResolveForUpdate("Large walnut", null);

        Assert.True(result.IsSuccess);
        Assert.Equal("Large walnut", result.Value);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void ResolveForUpdate_BlankRequested_ClearsName(string requested)
    {
        Result<string?> result = VariantNamePolicy.ResolveForUpdate("Large walnut", requested);

        Assert.True(result.IsSuccess);
        Assert.Null(result.Value);
    }

    [Fact]
    public void ResolveForUpdate_PaddedRequested_StoresTrimmedName()
    {
        Result<string?> result = VariantNamePolicy.ResolveForUpdate(null, "  Small oak  ");

        Assert.True(result.IsSuccess);
        Assert.Equal("Small oak", result.Value);
    }

    [Fact]
    public void ResolveForUpdate_TooLong_FailsValidation()
    {
        string requested = new('a', VariantNamePolicy.MaximumLength + 1);

        Result<string?> result = VariantNamePolicy.ResolveForUpdate("Large walnut", requested);

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorCode.Validation, result.Error.Code);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" \t ")]
    public void NormalizeForCreate_AbsentOrBlank_ReturnsNull(string? requested)
    {
        Result<string?> result = VariantNamePolicy.NormalizeForCreate(requested);

        Assert.True(result.IsSuccess);
        Assert.Null(result.Value);
    }

    [Fact]
    public void NormalizeForCreate_ExactlyMaximumAfterTrim_Succeeds()
    {
        string name = new('b', VariantNamePolicy.MaximumLength);

        Result<string?> result = VariantNamePolicy.NormalizeForCreate("  " + name + "  ");

        Assert.True(result.IsSuccess);
        Assert.Equal(name, result.Value);
    }

    [Fact]
    public void NormalizeForCreate_TooLong_FailsValidation()
    {
        string requested = new('c', VariantNamePolicy.MaximumLength + 1);

        Result<string?> result = VariantNamePolicy.NormalizeForCreate(requested);

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorCode.Validation, result.Error.Code);
    }
}
