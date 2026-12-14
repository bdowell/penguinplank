using System.Globalization;
using PenguinPlank.Domain.Marketing;
using PenguinPlank.Domain.Marketing.Publishing;

namespace UnitTests.Marketing.Publishing;

/// <summary>Unit tests for <see cref="ApprovalContentHasher"/>, <see cref="ApprovalContent"/> and <see cref="ApprovalSnapshot"/>.</summary>
public sealed class ApprovalContentHasherTests
{
    private static readonly Guid s_imageId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid s_sourceId = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly string s_sha = new('a', 64);
    private static readonly DateTimeOffset s_planned = new(2027, 6, 1, 17, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset s_confirmed = new(2027, 5, 30, 12, 0, 0, TimeSpan.Zero);

    public static TheoryData<string, ApprovalContent> ChangedContents => new()
    {
        { "platform", Build(platform: PublishingPlatform.Facebook) },
        { "caption", Build(caption: "Hello!") },
        { "imageId", Build(imageId: Guid.Parse("33333333-3333-3333-3333-333333333333")) },
        { "imageSha", Build(sha: new string('b', 64)) },
        { "planned", Build(planned: s_planned.AddTicks(1)) },
        { "sourceType", Build(sourceType: SocialSourceType.Product) },
        { "sourceId", Build(sourceId: Guid.Parse("44444444-4444-4444-4444-444444444444")) },
        { "intentValue", Build(intent: PostIntent.Recap) },
        { "intentNull", Build(intent: null) },
        { "warningAdded", Build(codes: [SocialWarningCode.StageChanged, SocialWarningCode.EventNameChanged, SocialWarningCode.AvailabilityChanged]) },
        { "warningRemoved", Build(codes: [SocialWarningCode.StageChanged]) },
        { "warningReplaced", Build(codes: [SocialWarningCode.StageChanged, SocialWarningCode.EventDateChanged]) },
        { "remediationKind", Build(kind: ImageRemediationKind.Pad) },
        { "remediationNone", Build(kind: null) },
        { "remediationParameters", Build(parameters: "10,10,100,100") },
        { "remediationConfirmedAt", Build(confirmed: s_confirmed.AddTicks(1)) },
    };

    [Fact]
    public void Hash_EqualContent_ReturnsEqualLowerCaseSha256Hex()
    {
        string first = ApprovalContentHasher.Hash(Build());
        string second = ApprovalContentHasher.Hash(Build());

        Assert.Equal(first, second);
        Assert.Equal(64, first.Length);
        Assert.Equal(first.ToLowerInvariant(), first);
        Assert.All(first, character => Assert.True(char.IsAsciiHexDigit(character)));
    }

    [Theory]
    [MemberData(nameof(ChangedContents))]
    public void Hash_AnyFieldChanged_ChangesHash(string field, ApprovalContent changed)
    {
        Assert.NotEmpty(field);
        Assert.NotEqual(ApprovalContentHasher.Hash(Build()), ApprovalContentHasher.Hash(changed));
    }

    [Fact]
    public void Hash_WarningCodesReordered_DoesNotChangeHash()
    {
        string original = ApprovalContentHasher.Hash(Build(codes: [SocialWarningCode.StageChanged, SocialWarningCode.EventNameChanged]));
        string reordered = ApprovalContentHasher.Hash(Build(codes: [SocialWarningCode.EventNameChanged, SocialWarningCode.StageChanged]));
        string duplicated = ApprovalContentHasher.Hash(
            Build(codes: [SocialWarningCode.EventNameChanged, SocialWarningCode.StageChanged, SocialWarningCode.EventNameChanged]));

        Assert.Equal(original, reordered);
        Assert.Equal(original, duplicated);
    }

    [Fact]
    public void Hash_PlannedTimeInOtherOffset_SameInstantGivesSameHash()
    {
        string utc = ApprovalContentHasher.Hash(Build(planned: s_planned));
        string offset = ApprovalContentHasher.Hash(Build(planned: s_planned.ToOffset(TimeSpan.FromHours(-7))));

        Assert.Equal(utc, offset);
    }

    [Fact]
    public void Hash_DifferentCurrentCulture_GivesSameHash()
    {
        CultureInfo original = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("tr-TR");
            string turkish = ApprovalContentHasher.Hash(Build(caption: "IİıI 1,5"));
            CultureInfo.CurrentCulture = new CultureInfo("de-DE");
            string german = ApprovalContentHasher.Hash(Build(caption: "IİıI 1,5"));

            Assert.Equal(turkish, german);
        }
        finally
        {
            CultureInfo.CurrentCulture = original;
        }
    }

    [Fact]
    public void Hash_CaptionAndParametersShiftedAcrossBoundary_GivesDifferentHash()
    {
        string first = ApprovalContentHasher.Hash(Build(caption: "ab", parameters: "c"));
        string second = ApprovalContentHasher.Hash(Build(caption: "a", parameters: "bc"));

        Assert.NotEqual(first, second);
    }

    [Fact]
    public void Hash_NullContent_Throws()
    {
        Assert.Throws<ArgumentNullException>(() => ApprovalContentHasher.Hash(null!));
    }

    [Fact]
    public void Create_ValidInputs_ComputesHashAndKeepsValues()
    {
        ApprovalContent content = Build();
        InvalidationFingerprint fingerprint = ApprovalInvalidationPolicyTests.Fingerprint();
        DateTimeOffset approvedAt = new(2027, 5, 30, 12, 0, 0, TimeSpan.FromHours(-7));

        ApprovalSnapshot snapshot = ApprovalSnapshot.Create(content, approvedAt, fingerprint);

        Assert.Same(content, snapshot.Content);
        Assert.Equal(ApprovalContentHasher.Hash(content), snapshot.ContentHash);
        Assert.Equal(approvedAt, snapshot.ApprovedAtUtc);
        Assert.Equal(TimeSpan.Zero, snapshot.ApprovedAtUtc.Offset);
        Assert.Same(fingerprint, snapshot.Fingerprint);
    }

    [Fact]
    public void Snapshot_PublicSurface_HasNoSettersAndNoPublicConstructor()
    {
        Type type = typeof(ApprovalSnapshot);

        Assert.Empty(type.GetConstructors());
        Assert.All(
            type.GetProperties(),
            property => Assert.True(property.SetMethod is null, $"{property.Name} must not have a setter."));
    }

    [Fact]
    public void Constructor_WarningCodesUnsorted_StoresSortedDistinct()
    {
        ApprovalContent content = Build(codes: [SocialWarningCode.StageChanged, SocialWarningCode.SourceMissing, SocialWarningCode.StageChanged]);

        Assert.Equal([SocialWarningCode.SourceMissing, SocialWarningCode.StageChanged], content.AcknowledgedWarningCodes);
    }

    [Theory]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("zzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzz")]
    public void PreparedImageRef_InvalidChecksum_Throws(string sha)
    {
        Assert.Throws<ArgumentException>(() => new PreparedImageRef(s_imageId, sha));
    }

    [Fact]
    public void PreparedImageRef_EmptyId_Throws()
    {
        Assert.Throws<ArgumentException>(() => new PreparedImageRef(Guid.Empty, s_sha));
    }

    [Fact]
    public void PreparedImageRef_UpperCaseChecksum_IsStoredLowerCase()
    {
        var reference = new PreparedImageRef(s_imageId, new string('A', 64));

        Assert.Equal(new string('a', 64), reference.Sha256);
    }

    private static ApprovalContent Build(
        PublishingPlatform platform = PublishingPlatform.Instagram,
        string caption = "Come see us!",
        Guid? imageId = null,
        string? sha = null,
        DateTimeOffset? planned = null,
        SocialSourceType sourceType = SocialSourceType.Event,
        Guid? sourceId = null,
        PostIntent? intent = PostIntent.Announcement,
        IReadOnlyList<SocialWarningCode>? codes = null,
        ImageRemediationKind? kind = ImageRemediationKind.Crop,
        string parameters = "0,0,10,10",
        DateTimeOffset? confirmed = null)
    {
        return new ApprovalContent(
            platform,
            caption,
            new PreparedImageRef(imageId ?? s_imageId, sha ?? s_sha),
            planned ?? s_planned,
            sourceType,
            sourceId ?? s_sourceId,
            intent,
            codes ?? [SocialWarningCode.StageChanged, SocialWarningCode.EventNameChanged],
            new ImageRemediation(kind, parameters, confirmed ?? s_confirmed));
    }
}
