using System.Text.Json;
using System.Text.Json.Serialization;
using PenguinPlank.Domain.Marketing;
using PenguinPlank.Domain.Marketing.Publishing;

namespace PenguinPlank.Infrastructure.Marketing.Publishing;

/// <summary>
/// The versioned JSON of <see cref="InvalidationFingerprint"/> stored in <c>PublishApprovals.InvalidationFingerprint</c>.
/// A dedicated document type is used instead of serializing the Domain record, so a Domain refactor cannot silently change
/// stored data. A document with an unknown version fails closed (it throws) instead of being guessed at.
/// </summary>
internal static class InvalidationFingerprintJson
{
    public const int CurrentVersion = 1;

    private static readonly JsonSerializerOptions s_options = CreateOptions();

    public static string Serialize(InvalidationFingerprint fingerprint)
    {
        ArgumentNullException.ThrowIfNull(fingerprint);
        var document = new FingerprintDocument(
            CurrentVersion,
            fingerprint.Caption,
            [.. fingerprint.Photos.Select(photo => new FingerprintPhotoDocument(photo.PhotoId, photo.Checksum))],
            fingerprint.PlannedAtUtc,
            fingerprint.Platform,
            fingerprint.Facts,
            fingerprint.SourceExists);
        return JsonSerializer.Serialize(document, s_options);
    }

    public static InvalidationFingerprint Deserialize(string json)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(json);
        FingerprintDocument document = JsonSerializer.Deserialize<FingerprintDocument>(json, s_options)
            ?? throw new InvalidOperationException("The stored invalidation fingerprint is empty.");
        if (document.Version != CurrentVersion)
        {
            throw new InvalidOperationException("The stored invalidation fingerprint has an unsupported version.");
        }

        return new InvalidationFingerprint(
            document.Caption,
            [.. document.Photos.Select(photo => new FingerprintPhoto(photo.PhotoId, photo.Checksum))],
            document.PlannedAtUtc,
            document.Platform,
            document.Facts,
            document.SourceExists);
    }

    private static JsonSerializerOptions CreateOptions()
    {
        var options = new JsonSerializerOptions { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };
        options.Converters.Add(new JsonStringEnumConverter());
        return options;
    }

    private sealed record FingerprintDocument(
        int Version,
        string Caption,
        List<FingerprintPhotoDocument> Photos,
        DateTimeOffset PlannedAtUtc,
        PublishingPlatform Platform,
        SocialPublicFacts Facts,
        bool SourceExists);

    private sealed record FingerprintPhotoDocument(string PhotoId, string Checksum);
}
