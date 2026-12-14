using PenguinPlank.Domain.Marketing;
using PenguinPlank.Domain.Marketing.Publishing;

namespace UnitTests.Marketing.Publishing;

/// <summary>Tests for canonical <see cref="ImageRemediation"/> parameters and text validity in <see cref="ApprovalContent"/>.</summary>
public sealed class ImageRemediationParametersTests
{
    private static readonly DateTimeOffset s_planned = new(2027, 6, 1, 17, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset s_confirmed = new(2027, 5, 30, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void ForCrop_CropBox_UsesFixedCanonicalForm()
    {
        ImageRemediation remediation = ImageRemediation.ForCrop(new CropBox(10, 20, 300, 400), s_confirmed);

        Assert.Equal(ImageRemediationKind.Crop, remediation.Kind);
        Assert.Equal("crop:x=10;y=20;w=300;h=400", remediation.Parameters);
        Assert.Equal(s_confirmed, remediation.ConfirmedAtUtc);
    }

    [Fact]
    public void ForCrop_OtherCulture_StillUsesInvariantDigits()
    {
        System.Globalization.CultureInfo original = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo("ar-SA");

            ImageRemediation remediation = ImageRemediation.ForCrop(new CropBox(1234, 5, 6, 7), s_confirmed);

            Assert.Equal("crop:x=1234;y=5;w=6;h=7", remediation.Parameters);
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentCulture = original;
        }
    }

    [Theory]
    [InlineData(255, 255, 255, "pad:rgb=FFFFFF")]
    [InlineData(0, 0, 0, "pad:rgb=000000")]
    [InlineData(1, 171, 15, "pad:rgb=01AB0F")]
    public void ForPad_Color_UsesUpperCaseSixDigitHex(byte red, byte green, byte blue, string expected)
    {
        ImageRemediation remediation = ImageRemediation.ForPad(new BackgroundColor(red, green, blue), s_confirmed);

        Assert.Equal(ImageRemediationKind.Pad, remediation.Kind);
        Assert.Equal(expected, remediation.Parameters);
    }

    [Fact]
    public void Hash_EquivalentCropsBuiltTwice_HashIdentically()
    {
        var first = new CropBox(0, 10, 800, 1000);
        var second = new CropBox(Y: 10, X: 0, Height: 1000, Width: 800);

        string hashFirst = ApprovalContentHasher.Hash(Content(ImageRemediation.ForCrop(first, s_confirmed)));
        string hashSecond = ApprovalContentHasher.Hash(Content(ImageRemediation.ForCrop(second, s_confirmed)));

        Assert.Equal(hashFirst, hashSecond);
    }

    [Fact]
    public void Hash_DifferentCropsOrColours_HashDifferently()
    {
        string crop = ApprovalContentHasher.Hash(Content(ImageRemediation.ForCrop(new CropBox(0, 10, 800, 1000), s_confirmed)));
        string otherCrop = ApprovalContentHasher.Hash(Content(ImageRemediation.ForCrop(new CropBox(0, 10, 800, 1001), s_confirmed)));
        string pad = ApprovalContentHasher.Hash(Content(ImageRemediation.ForPad(new BackgroundColor(255, 255, 255), s_confirmed)));
        string otherPad = ApprovalContentHasher.Hash(Content(ImageRemediation.ForPad(new BackgroundColor(255, 255, 254), s_confirmed)));

        Assert.Equal(4, new[] { crop, otherCrop, pad, otherPad }.Distinct().Count());
    }

    [Fact]
    public void Constructor_NullParameters_Throws()
    {
        Assert.Throws<ArgumentNullException>(() => new ImageRemediation(ImageRemediationKind.Crop, null!, s_confirmed));
    }

    [Fact]
    public void Constructor_EmptyParameters_KeepsEmptyString()
    {
        var remediation = new ImageRemediation(null, string.Empty, s_confirmed);

        Assert.Equal(string.Empty, remediation.Parameters);
    }

    [Fact]
    public void Constructor_LoneSurrogateInCaption_Throws()
    {
        ArgumentException exception = Assert.Throws<ArgumentException>(() => Content("bad \uD800 caption", NoRemediation()));

        Assert.Equal("caption", exception.ParamName);
    }

    [Fact]
    public void Constructor_LoneLowSurrogateInCaption_Throws()
    {
        Assert.Throws<ArgumentException>(() => Content("bad \uDC00", NoRemediation()));
    }

    [Fact]
    public void Constructor_LoneSurrogateInRemediationParameters_Throws()
    {
        var remediation = new ImageRemediation(ImageRemediationKind.Crop, "crop:\uD800", s_confirmed);

        ArgumentException exception = Assert.Throws<ArgumentException>(() => Content("ok", remediation));

        Assert.Equal("remediation", exception.ParamName);
    }

    [Fact]
    public void Constructor_ValidSurrogatePairInCaption_IsAcceptedAndHashesDifferentlyFromReplacementCharacter()
    {
        ApprovalContent emoji = Content("Hi \uD83D\uDC27", NoRemediation());
        ApprovalContent replacement = Content("Hi \uFFFD", NoRemediation());

        Assert.NotEqual(ApprovalContentHasher.Hash(emoji), ApprovalContentHasher.Hash(replacement));
    }

    [Fact]
    public void Constructor_LiteralReplacementCharacter_IsAccepted()
    {
        ApprovalContent content = Content("Hi \uFFFD", NoRemediation());

        Assert.Equal("Hi \uFFFD", content.Caption);
    }

    private static ImageRemediation NoRemediation() => new(null, string.Empty, s_confirmed);

    private static ApprovalContent Content(ImageRemediation remediation) => Content("Come see us!", remediation);

    private static ApprovalContent Content(string caption, ImageRemediation remediation) => new(
        PublishingPlatform.Instagram,
        caption,
        new PreparedImageRef(Guid.Parse("11111111-1111-1111-1111-111111111111"), new string('a', 64)),
        s_planned,
        SocialSourceType.Event,
        Guid.Parse("22222222-2222-2222-2222-222222222222"),
        PostIntent.Announcement,
        [SocialWarningCode.StageChanged],
        remediation);
}
