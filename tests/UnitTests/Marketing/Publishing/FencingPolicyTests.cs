using PenguinPlank.Domain.Marketing.Publishing;

namespace UnitTests.Marketing.Publishing;

public class FencingPolicyTests
{
    private static readonly Guid s_attemptA = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid s_attemptB = Guid.Parse("22222222-2222-2222-2222-222222222222");

    [Fact]
    public void Accept_BothMatch_ReturnsTrue()
    {
        Assert.True(FencingPolicy.Accept(5, s_attemptA, 5, s_attemptA));
    }

    [Fact]
    public void Accept_TokenMismatch_ReturnsFalse()
    {
        Assert.False(FencingPolicy.Accept(5, s_attemptA, 4, s_attemptA));
    }

    [Fact]
    public void Accept_AttemptIdMismatch_ReturnsFalse()
    {
        Assert.False(FencingPolicy.Accept(5, s_attemptA, 5, s_attemptB));
    }

    [Fact]
    public void Accept_BothMismatch_ReturnsFalse()
    {
        Assert.False(FencingPolicy.Accept(5, s_attemptA, 4, s_attemptB));
    }
}
