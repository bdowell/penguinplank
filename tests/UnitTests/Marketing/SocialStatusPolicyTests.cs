using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Marketing;

namespace UnitTests.Marketing;

/// <summary>Unit tests for <see cref="SocialStatusPolicy"/>.</summary>
public sealed class SocialStatusPolicyTests
{
    [Theory]
    [InlineData(SocialChannelStatus.Scheduled)]
    [InlineData(SocialChannelStatus.Published)]
    public void Validate_AbsoluteHttpsUrl_ReturnsUrl(SocialChannelStatus status)
    {
        Result<string?> result = SocialStatusPolicy.Validate(status, "https://www.facebook.com/page/posts/123");

        Assert.True(result.IsSuccess);
        Assert.Equal("https://www.facebook.com/page/posts/123", result.Value);
    }

    [Theory]
    [InlineData("http://www.facebook.com/page/posts/123")]
    [InlineData("/page/posts/123")]
    [InlineData("www.facebook.com/page")]
    [InlineData("javascript:alert(1)")]
    public void Validate_NotAbsoluteHttps_IsRejected(string url)
    {
        Result<string?> result = SocialStatusPolicy.Validate(SocialChannelStatus.Published, url);

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorCode.Validation, result.Error.Code);
    }

    [Fact]
    public void Validate_UrlLongerThanLimit_IsRejected()
    {
        string url = "https://example.com/" + new string('a', SocialStatusPolicy.MaxPostUrlLength);

        Assert.True(SocialStatusPolicy.Validate(SocialChannelStatus.Published, url).IsFailure);
    }

    [Fact]
    public void Validate_UrlAtLimit_IsAccepted()
    {
        string prefix = "https://example.com/";
        string url = prefix + new string('a', SocialStatusPolicy.MaxPostUrlLength - prefix.Length);

        Assert.True(SocialStatusPolicy.Validate(SocialChannelStatus.Published, url).IsSuccess);
    }

    [Fact]
    public void Validate_DraftWithUrl_ClearsUrl()
    {
        Result<string?> result = SocialStatusPolicy.Validate(SocialChannelStatus.Draft, "https://example.com/post");

        Assert.True(result.IsSuccess);
        Assert.Null(result.Value);
    }

    [Fact]
    public void Validate_WhitespaceUrl_IsTrimmedToNull()
    {
        Result<string?> result = SocialStatusPolicy.Validate(SocialChannelStatus.Scheduled, "   ");

        Assert.True(result.IsSuccess);
        Assert.Null(result.Value);
    }

    [Fact]
    public void Validate_UrlWithSurroundingWhitespace_ReturnsTrimmedUrl()
    {
        Result<string?> result = SocialStatusPolicy.Validate(SocialChannelStatus.Published, "  https://example.com/post \t");

        Assert.Equal("https://example.com/post", result.Value);
    }

    [Fact]
    public void Validate_UndefinedStatus_IsRejected()
    {
        Assert.True(SocialStatusPolicy.Validate((SocialChannelStatus)99, null).IsFailure);
    }

    [Fact]
    public void Normalize_BlankOrNull_ReturnsNull()
    {
        Assert.Null(SocialStatusPolicy.Normalize(null));
        Assert.Null(SocialStatusPolicy.Normalize(" "));
        Assert.Equal("x", SocialStatusPolicy.Normalize(" x "));
    }
}
