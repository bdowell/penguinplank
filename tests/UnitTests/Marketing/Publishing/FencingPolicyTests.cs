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

    [Theory]
    [InlineData(0L)]
    [InlineData(-1L)]
    public void Accept_CurrentTokenUninitialised_ReturnsFalse(long currentToken)
    {
        Assert.False(FencingPolicy.Accept(currentToken, s_attemptA, 5, s_attemptA));
    }

    [Theory]
    [InlineData(0L)]
    [InlineData(-1L)]
    public void Accept_PresentedTokenUninitialised_ReturnsFalse(long presentedToken)
    {
        Assert.False(FencingPolicy.Accept(5, s_attemptA, presentedToken, s_attemptA));
    }

    [Fact]
    public void Accept_CurrentAttemptIdEmpty_ReturnsFalse()
    {
        Assert.False(FencingPolicy.Accept(5, Guid.Empty, 5, s_attemptA));
    }

    [Fact]
    public void Accept_PresentedAttemptIdEmpty_ReturnsFalse()
    {
        Assert.False(FencingPolicy.Accept(5, s_attemptA, 5, Guid.Empty));
    }

    [Theory]
    [InlineData(0L)]
    [InlineData(-3L)]
    public void Accept_MatchingUninitialisedTokens_ReturnsFalse(long token)
    {
        Assert.False(FencingPolicy.Accept(token, s_attemptA, token, s_attemptA));
    }

    [Fact]
    public void Accept_MatchingEmptyAttemptIds_ReturnsFalse()
    {
        Assert.False(FencingPolicy.Accept(5, Guid.Empty, 5, Guid.Empty));
    }

    [Fact]
    public void Accept_MatchingUninitialisedPair_ReturnsFalse()
    {
        Assert.False(FencingPolicy.Accept(0, Guid.Empty, 0, Guid.Empty));
    }
}
