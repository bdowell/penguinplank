using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using System.Text.Json.Serialization;
using PenguinPlank.Domain.Marketing;

namespace PenguinPlank.Application.Marketing;

/// <summary>
/// Converts <see cref="SocialPublicFacts"/> to and from the JSON saved as a draft's facts snapshot. The JSON holds
/// the allowlisted facts and nothing else; enums are written as names and missing values are left out.
/// </summary>
public static class SocialFactsSnapshotSerializer
{
    private static readonly JsonSerializerOptions s_options = CreateOptions();

    /// <summary>Serializes the facts.</summary>
    /// <param name="facts">The public facts.</param>
    public static string Serialize(SocialPublicFacts facts)
    {
        ArgumentNullException.ThrowIfNull(facts);
        return JsonSerializer.Serialize(facts, s_options);
    }

    /// <summary>Reads a saved snapshot.</summary>
    /// <param name="json">The saved JSON.</param>
    /// <param name="facts">The facts, or <see langword="null"/> when the JSON is empty or unreadable.</param>
    /// <returns><see langword="true"/> when the JSON was read.</returns>
    public static bool TryDeserialize(string? json, [NotNullWhen(true)] out SocialPublicFacts? facts)
    {
        facts = null;
        if (string.IsNullOrWhiteSpace(json))
        {
            return false;
        }

        try
        {
            facts = JsonSerializer.Deserialize<SocialPublicFacts>(json, s_options);
        }
        catch (JsonException)
        {
            // Stored text that is not valid snapshot JSON is reported as unreadable, not thrown.
            facts = null;
        }

        return facts is not null;
    }

    private static JsonSerializerOptions CreateOptions()
    {
        var options = new JsonSerializerOptions
        {
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        };
        options.Converters.Add(new JsonStringEnumConverter());
        return options;
    }
}
