using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Wholesale;

namespace PenguinPlank.UnitTests.Wholesale;

public sealed class RetailerNamePolicyTests
{
    [Theory]
    [InlineData("  Cedar   &  Pine  ", "Cedar & Pine")]
    [InlineData("   ", null)]
    [InlineData(null, null)]
    public void Normalize_Name_TrimsAndCollapsesSpaces(string? input, string? expected)
    {
        Assert.Equal(expected, RetailerNamePolicy.Normalize(input).Value);
    }

    [Fact]
    public void Normalize_TooLong_IsRejected()
    {
        Assert.Equal(ErrorCode.Validation, RetailerNamePolicy.Normalize(new string('a', RetailerNamePolicy.MaximumLength + 1)).Error.Code);
    }

    [Theory]
    [InlineData("Slip Store", null, false, false, true)]
    [InlineData("Slip Store", "Old name", false, false, true)]
    [InlineData("Slip Store", "Owner's name", true, false, false)]
    [InlineData("Slip Store", "Owner's name", true, true, true)]
    [InlineData(null, "Owner's name", false, true, false)]
    [InlineData("Same", "Same", false, false, false)]
    public void ImportReplaces_StoredName_KeepsManualNamesUnlessReplacing(string? slip, string? stored, bool manual, bool replace, bool expected)
    {
        Assert.Equal(expected, RetailerNamePolicy.ImportReplaces(slip, stored, manual, replace));
    }
}
