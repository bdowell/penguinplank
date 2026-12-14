using PenguinPlank.Domain.Marketing;
using PenguinPlank.Domain.Marketing.Publishing;

namespace UnitTests.Marketing.Publishing;

/// <summary>Tests for the immutability and consistency rules of <see cref="ApprovalSnapshot"/> and <see cref="InvalidationFingerprint"/>.</summary>
public sealed class ApprovalSnapshotTests
{
    private static readonly DateTimeOffset s_planned = new(2027, 6, 1, 17, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset s_confirmed = new(2027, 5, 30, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Constructor_CallerListMutatedAfterwards_FingerprintPhotosUnchanged()
    {
        var photos = new List<FingerprintPhoto> { new("p1", "c1") };
        InvalidationFingerprint fingerprint = ApprovalInvalidationPolicyTests.Fingerprint(photos: photos);

        photos.Add(new FingerprintPhoto("p2", "c2"));
        photos[0] = new FingerprintPhoto("other", "other");

        Assert.Equal([new FingerprintPhoto("p1", "c1")], fingerprint.Photos);
    }

    [Fact]
    public void Constructor_CallerArrayMutatedAfterwards_FingerprintPhotosUnchanged()
    {
        FingerprintPhoto[] photos = [new("p1", "c1")];
        InvalidationFingerprint fingerprint = ApprovalInvalidationPolicyTests.Fingerprint(photos: photos);

        photos[0] = new FingerprintPhoto("other", "other");

        Assert.Equal("p1", Assert.Single(fingerprint.Photos).PhotoId);
    }

    [Fact]
    public void Photos_CastToMutableList_IsNotWritable()
    {
        InvalidationFingerprint fingerprint = ApprovalInvalidationPolicyTests.Fingerprint();

        Assert.False(fingerprint.Photos is List<FingerprintPhoto>);
        Assert.True(fingerprint.Photos is ICollection<FingerprintPhoto> { IsReadOnly: true });
    }

    [Fact]
    public void With_PhotosReplacedByMutableList_CopiesTheList()
    {
        InvalidationFingerprint original = ApprovalInvalidationPolicyTests.Fingerprint();
        var replacement = new List<FingerprintPhoto> { new("p9", "c9") };

        InvalidationFingerprint changed = original with { Photos = replacement };
        replacement.Clear();

        Assert.Equal([new FingerprintPhoto("p9", "c9")], changed.Photos);
        Assert.Equal([new FingerprintPhoto("p1", "c1")], original.Photos);
    }

    [Fact]
    public void Constructor_NullPhotos_Throws()
    {
        Assert.Throws<ArgumentNullException>(() => ApprovalInvalidationPolicyTests.Fingerprint() with { Photos = null! });
    }

    [Fact]
    public void Equals_SamePhotosInDifferentLists_AreEqualWithEqualHashCodes()
    {
        InvalidationFingerprint first = ApprovalInvalidationPolicyTests.Fingerprint(photos: [new FingerprintPhoto("p1", "c1")]);
        InvalidationFingerprint second = ApprovalInvalidationPolicyTests.Fingerprint(photos: new List<FingerprintPhoto> { new("p1", "c1") });

        Assert.Equal(first, second);
        Assert.Equal(first.GetHashCode(), second.GetHashCode());
    }

    [Fact]
    public void Equals_DifferentPhotoOrderOrCaption_AreNotEqual()
    {
        FingerprintPhoto[] two = [new("p1", "c1"), new("p2", "c2")];
        InvalidationFingerprint ordered = ApprovalInvalidationPolicyTests.Fingerprint(photos: two);
        InvalidationFingerprint reversed = ApprovalInvalidationPolicyTests.Fingerprint(photos: [two[1], two[0]]);

        Assert.NotEqual(ordered, reversed);
        Assert.NotEqual(ordered, ApprovalInvalidationPolicyTests.Fingerprint(photos: two, caption: "Other"));
    }

    [Fact]
    public void Snapshot_CallerListMutatedAfterCreate_PolicySeesNoChange()
    {
        var photos = new List<FingerprintPhoto> { new("p1", "c1") };
        ApprovalSnapshot snapshot = ApprovalSnapshot.Create(
            Content(),
            s_confirmed,
            ApprovalInvalidationPolicyTests.Fingerprint(photos: photos));
        InvalidationFingerprint current = ApprovalInvalidationPolicyTests.Fingerprint();

        photos[0] = new FingerprintPhoto("p1", "tampered");
        ApprovalInvalidationResult result = ApprovalInvalidationPolicy.Evaluate(ApprovalState.Approved, snapshot.Fingerprint, current);

        Assert.Equal(ApprovalState.Approved, result.State);
        Assert.Empty(result.Triggers);
    }

    [Fact]
    public void Create_FingerprintCaptionDiffersFromContent_Throws()
    {
        InvalidationFingerprint fingerprint = ApprovalInvalidationPolicyTests.Fingerprint(caption: "Different caption");

        ArgumentException exception = Assert.Throws<ArgumentException>(() => ApprovalSnapshot.Create(Content(), s_confirmed, fingerprint));

        Assert.Equal("fingerprint", exception.ParamName);
    }

    [Fact]
    public void Create_FingerprintCaptionDiffersOnlyByCase_Throws()
    {
        InvalidationFingerprint fingerprint = ApprovalInvalidationPolicyTests.Fingerprint(caption: "come see us!");

        Assert.Throws<ArgumentException>(() => ApprovalSnapshot.Create(Content(), s_confirmed, fingerprint));
    }

    [Fact]
    public void Create_FingerprintPlatformDiffersFromContent_Throws()
    {
        InvalidationFingerprint fingerprint = ApprovalInvalidationPolicyTests.Fingerprint(platform: PublishingPlatform.Facebook);

        Assert.Throws<ArgumentException>(() => ApprovalSnapshot.Create(Content(), s_confirmed, fingerprint));
    }

    [Fact]
    public void Create_FingerprintPlannedTimeDiffersFromContent_Throws()
    {
        InvalidationFingerprint fingerprint = ApprovalInvalidationPolicyTests.Fingerprint(planned: s_planned.AddTicks(1));

        Assert.Throws<ArgumentException>(() => ApprovalSnapshot.Create(Content(), s_confirmed, fingerprint));
    }

    [Fact]
    public void Create_FingerprintPlannedTimeSameInstantInOtherOffset_Succeeds()
    {
        InvalidationFingerprint fingerprint = ApprovalInvalidationPolicyTests.Fingerprint(planned: s_planned.ToOffset(TimeSpan.FromHours(-7)));

        ApprovalSnapshot snapshot = ApprovalSnapshot.Create(Content(), s_confirmed, fingerprint);

        Assert.Same(fingerprint, snapshot.Fingerprint);
    }

    private static ApprovalContent Content() => new(
        PublishingPlatform.Instagram,
        "Come see us!",
        new PreparedImageRef(Guid.Parse("11111111-1111-1111-1111-111111111111"), new string('a', 64)),
        s_planned,
        SocialSourceType.Event,
        Guid.Parse("22222222-2222-2222-2222-222222222222"),
        PostIntent.Announcement,
        [SocialWarningCode.StageChanged],
        ImageRemediation.ForCrop(new CropBox(0, 0, 10, 10), s_confirmed));
}
