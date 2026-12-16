using CsCheck;
using PenguinPlank.Domain.Marketing;
using PenguinPlank.Domain.Marketing.Publishing;
using PenguinPlank.Infrastructure.Marketing.Publishing;

namespace IntegrationTests.Marketing.Publishing.Stores;

/// <summary>The stored JSON of the approval invalidation fingerprint must round-trip exactly and fail closed on an unknown version.</summary>
public sealed class InvalidationFingerprintJsonTests
{
    private static readonly DateTimeOffset s_planned = new(2027, 6, 1, 14, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Deserialize_AfterSerialize_ReturnsAnEqualFingerprint()
    {
        var facts = new SocialPublicFacts(
            "Spring market",
            new DateTime(2027, 6, 1, 9, 0, 0, DateTimeKind.Unspecified),
            new DateTime(2027, 6, 1, 15, 0, 0, DateTimeKind.Unspecified),
            "America/Los_Angeles",
            "Town square",
            "1 Main St",
            "Cherry board",
            "https://shop.example.test/p/cherry",
            "Finished",
            AvailabilityState.Available);
        var fingerprint = new InvalidationFingerprint(
            "Come see us! \"quotes\" and \u00e9",
            [new FingerprintPhoto("photo-1", "aa"), new FingerprintPhoto("photo-2", "bb")],
            s_planned,
            PublishingPlatform.Instagram,
            facts,
            true);

        InvalidationFingerprint restored = InvalidationFingerprintJson.Deserialize(InvalidationFingerprintJson.Serialize(fingerprint));

        Assert.Equal(fingerprint, restored);
    }

    [Fact]
    public void Deserialize_UnknownVersion_Throws()
    {
        string json = InvalidationFingerprintJson.Serialize(new InvalidationFingerprint("c", [], s_planned, PublishingPlatform.Facebook, new SocialPublicFacts(), false))
            .Replace("\"Version\":1", "\"Version\":2", StringComparison.Ordinal);

        Assert.Throws<InvalidOperationException>(() => InvalidationFingerprintJson.Deserialize(json));
    }

    [Fact]
    public void Deserialize_AnyCaptionAndPhotoList_RoundTripsProperty()
    {
        Gen<(string Caption, string[] Photos, bool Exists)> gen = Gen.String.Select(Gen.String.Array[0, 4], Gen.Bool);
        gen.Sample(
            sample =>
            {
                var fingerprint = new InvalidationFingerprint(
                    sample.Caption,
                    [.. sample.Photos.Select((id, index) => new FingerprintPhoto(id, index.ToString(System.Globalization.CultureInfo.InvariantCulture)))],
                    s_planned,
                    PublishingPlatform.Facebook,
                    new SocialPublicFacts(EventName: sample.Caption),
                    sample.Exists);
                Assert.Equal(fingerprint, InvalidationFingerprintJson.Deserialize(InvalidationFingerprintJson.Serialize(fingerprint)));
            },
            iter: 200);
    }
}
