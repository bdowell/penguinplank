using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Marketing;

namespace UnitTests.Marketing;

/// <summary>Unit tests for <see cref="SocialPhotoOrderPolicy"/> and <see cref="SocialPhotoFileName"/>.</summary>
public sealed class SocialPhotoPolicyTests
{
    private static readonly Guid s_a = Guid.Parse("00000000-0000-0000-0000-00000000000a");
    private static readonly Guid s_b = Guid.Parse("00000000-0000-0000-0000-00000000000b");
    private static readonly Guid s_c = Guid.Parse("00000000-0000-0000-0000-00000000000c");

    [Theory]
    [InlineData(0, true)]
    [InlineData(9, true)]
    [InlineData(10, false)]
    [InlineData(11, false)]
    [InlineData(-1, false)]
    public void CanAdd_Count_AllowsUpToTheLimit(int count, bool expected)
    {
        Assert.Equal(expected, SocialPhotoOrderPolicy.CanAdd(count));
    }

    [Theory]
    [InlineData(8, 2, true)]
    [InlineData(8, 3, false)]
    public void CanAdd_Several_StaysWithinTheLimit(int count, int additional, bool expected)
    {
        Assert.Equal(expected, SocialPhotoOrderPolicy.CanAdd(count, additional));
    }

    [Fact]
    public void Move_MiddlePhotoLater_SwapsWithNext()
    {
        Result<IReadOnlyList<Guid>> result = SocialPhotoOrderPolicy.Move([s_a, s_b, s_c], s_b, MoveDirection.Later);

        Assert.Equal([s_a, s_c, s_b], result.Value);
    }

    [Fact]
    public void Move_MiddlePhotoEarlier_SwapsWithPrevious()
    {
        Result<IReadOnlyList<Guid>> result = SocialPhotoOrderPolicy.Move([s_a, s_b, s_c], s_b, MoveDirection.Earlier);

        Assert.Equal([s_b, s_a, s_c], result.Value);
    }

    [Fact]
    public void Move_FirstPhotoEarlier_IsNoOp()
    {
        Result<IReadOnlyList<Guid>> result = SocialPhotoOrderPolicy.Move([s_a, s_b, s_c], s_a, MoveDirection.Earlier);

        Assert.Equal([s_a, s_b, s_c], result.Value);
    }

    [Fact]
    public void Move_LastPhotoLater_IsNoOp()
    {
        Result<IReadOnlyList<Guid>> result = SocialPhotoOrderPolicy.Move([s_a, s_b, s_c], s_c, MoveDirection.Later);

        Assert.Equal([s_a, s_b, s_c], result.Value);
    }

    [Fact]
    public void Move_UnknownPhoto_ReturnsNotFound()
    {
        Result<IReadOnlyList<Guid>> result = SocialPhotoOrderPolicy.Move([s_a], s_b, MoveDirection.Later);

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorCode.NotFound, result.Error.Code);
    }

    [Fact]
    public void Reorder_Permutation_ReturnsRequestedOrder()
    {
        Result<IReadOnlyList<Guid>> result = SocialPhotoOrderPolicy.Reorder([s_a, s_b, s_c], [s_c, s_a, s_b]);

        Assert.Equal([s_c, s_a, s_b], result.Value);
    }

    [Fact]
    public void Reorder_MissingId_IsRejected()
    {
        Assert.True(SocialPhotoOrderPolicy.Reorder([s_a, s_b, s_c], [s_a, s_b]).IsFailure);
    }

    [Fact]
    public void Reorder_ExtraId_IsRejected()
    {
        Assert.True(SocialPhotoOrderPolicy.Reorder([s_a, s_b], [s_a, s_b, s_c]).IsFailure);
    }

    [Fact]
    public void Reorder_DuplicateId_IsRejected()
    {
        Assert.True(SocialPhotoOrderPolicy.Reorder([s_a, s_b], [s_a, s_a]).IsFailure);
    }

    [Fact]
    public void Reorder_UnknownIdSameCount_IsRejected()
    {
        Assert.True(SocialPhotoOrderPolicy.Reorder([s_a, s_b], [s_a, s_c]).IsFailure);
    }

    [Fact]
    public void Resequence_Count_ReturnsZeroBasedSequence()
    {
        Assert.Equal([0, 1, 2], SocialPhotoOrderPolicy.Resequence(3));
        Assert.Empty(SocialPhotoOrderPolicy.Resequence(0));
    }

    [Theory]
    [InlineData(1, "Cherry Cutting Board", "image/jpeg", "01-cherry-cutting-board.jpg")]
    [InlineData(10, "Cherry Cutting Board", "image/png", "10-cherry-cutting-board.png")]
    [InlineData(2, "Holiday Market", "image/webp", "02-holiday-market.webp")]
    [InlineData(3, "  Spring --  Market!! 2026 ", "IMAGE/JPEG", "03-spring-market-2026.jpg")]
    [InlineData(4, "Caf\u00E9 & Co.", "image/png", "04-caf-co.png")]
    [InlineData(5, "", "image/png", "05-post.png")]
    [InlineData(6, "!!! ???", "image/png", "06-post.png")]
    public void For_PositionLabelAndMime_BuildsOrderedName(int position, string label, string mimeType, string expected)
    {
        Assert.Equal(expected, SocialPhotoFileName.For(position, label, mimeType));
    }

    [Fact]
    public void For_LongLabel_CutsSlugToFortyCharactersWithoutTrailingHyphen()
    {
        string label = new string('a', 39) + " bbbbbbbbbb";

        string name = SocialPhotoFileName.For(1, label, "image/jpeg");

        Assert.Equal("01-" + new string('a', 39) + ".jpg", name);
    }

    [Fact]
    public void For_LongLabelWithoutBreaks_CutsToExactlyFortyCharacters()
    {
        string name = SocialPhotoFileName.For(1, new string('x', 100), "image/jpeg");

        Assert.Equal("01-" + new string('x', 40) + ".jpg", name);
    }

    [Theory]
    [InlineData("image/gif")]
    [InlineData("")]
    [InlineData("application/pdf")]
    public void For_UnsupportedMimeType_Throws(string mimeType)
    {
        Assert.Throws<ArgumentException>(() => SocialPhotoFileName.For(1, "Board", mimeType));
    }

    [Fact]
    public void For_PositionBelowOne_Throws()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => SocialPhotoFileName.For(0, "Board", "image/png"));
    }
}
