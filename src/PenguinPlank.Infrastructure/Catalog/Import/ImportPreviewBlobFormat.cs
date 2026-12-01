using System.Globalization;
using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Serialization;
using PenguinPlank.Application.CatalogImport;
using PenguinPlank.Domain.Catalog;
using PenguinPlank.Domain.Catalog.Import;

namespace PenguinPlank.Infrastructure.Catalog.Import;

/// <summary>
/// The stored format of an import preview: gzip-compressed UTF-8 JSON for the two blobs, and plain JSON
/// for the decisions and outcome counts kept on the header row.
/// </summary>
/// <remarks>
/// <para>
/// JSON uses <see cref="JsonSerializerDefaults.Web"/>, enums as strings, and decimals as invariant strings,
/// so a stored value never depends on the server culture and a later reader can read it back exactly.
/// <see cref="CurrentFormatVersion"/> is stored beside the blobs; a reader rejects any other version rather
/// than guess at its layout (requirements 7.14, 7.16).
/// </para>
/// <para>
/// The functions are pure: they take and return ordinary values, so a round trip is testable without a database.
/// Only retained columns exist in <see cref="ImportContent"/>, so no discarded column can reach a blob.
/// </para>
/// </remarks>
public static class ImportPreviewBlobFormat
{
    /// <summary>The blob format version written by this build.</summary>
    public const int CurrentFormatVersion = 1;

    private static readonly JsonSerializerOptions s_options = CreateOptions();

    /// <summary>Serializes and compresses the retained-records content.</summary>
    /// <param name="content">The content to store.</param>
    /// <returns>The compressed blob.</returns>
    public static byte[] WriteContent(ImportContent content)
    {
        ArgumentNullException.ThrowIfNull(content);
        return Compress(JsonSerializer.SerializeToUtf8Bytes(content, s_options));
    }

    /// <summary>Decompresses and deserializes the retained-records content.</summary>
    /// <param name="blob">The stored blob.</param>
    /// <param name="formatVersion">The version stored beside the blob.</param>
    /// <returns>The content.</returns>
    /// <exception cref="NotSupportedException">Thrown when <paramref name="formatVersion"/> is not supported.</exception>
    /// <exception cref="InvalidDataException">Thrown when the blob does not hold content.</exception>
    public static ImportContent ReadContent(byte[] blob, int formatVersion)
    {
        return Read<ImportContent>(blob, formatVersion);
    }

    /// <summary>Serializes and compresses a computed plan.</summary>
    /// <param name="plan">The plan to store.</param>
    /// <returns>The compressed blob.</returns>
    public static byte[] WritePlan(ImportPlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        return Compress(JsonSerializer.SerializeToUtf8Bytes(plan, s_options));
    }

    /// <summary>Decompresses and deserializes a computed plan.</summary>
    /// <param name="blob">The stored blob.</param>
    /// <param name="formatVersion">The version stored beside the blob.</param>
    /// <returns>The plan.</returns>
    /// <exception cref="NotSupportedException">Thrown when <paramref name="formatVersion"/> is not supported.</exception>
    /// <exception cref="InvalidDataException">Thrown when the blob does not hold a plan.</exception>
    public static ImportPlan ReadPlan(byte[] blob, int formatVersion)
    {
        return Read<ImportPlan>(blob, formatVersion);
    }

    /// <summary>Serializes the Owner decisions for the header row.</summary>
    /// <param name="decisions">The decisions.</param>
    /// <returns>The JSON text. Sets are written in ascending order so equal decisions give equal text.</returns>
    public static string WriteDecisions(ImportDecisions decisions)
    {
        ArgumentNullException.ThrowIfNull(decisions);

        var dto = new DecisionsDto
        {
            IncludeArchived = decisions.IncludeArchived,
            TypeTracking = new Dictionary<string, TrackingMode>(decisions.TypeTracking, StringComparer.Ordinal),
            AcceptedSuggestions = [.. decisions.AcceptedSuggestions.Order()],
            DeclinedSuggestions = [.. decisions.DeclinedSuggestions.Order()],
            SelectionOverrides = new Dictionary<int, bool>(decisions.SelectionOverrides),
        };

        return JsonSerializer.Serialize(dto, s_options);
    }

    /// <summary>Deserializes the Owner decisions from the header row.</summary>
    /// <param name="json">The stored JSON text.</param>
    /// <returns>The decisions.</returns>
    /// <exception cref="InvalidDataException">Thrown when the text does not hold decisions.</exception>
    public static ImportDecisions ReadDecisions(string json)
    {
        ArgumentNullException.ThrowIfNull(json);

        DecisionsDto dto = JsonSerializer.Deserialize<DecisionsDto>(json, s_options)
            ?? throw new InvalidDataException("The stored import decisions are empty.");

        return new ImportDecisions(
            dto.IncludeArchived,
            new Dictionary<string, TrackingMode>(dto.TypeTracking, StringComparer.Ordinal),
            new HashSet<int>(dto.AcceptedSuggestions),
            new HashSet<int>(dto.DeclinedSuggestions),
            new Dictionary<int, bool>(dto.SelectionOverrides));
    }

    /// <summary>Serializes the per-outcome row counts for the header row.</summary>
    /// <param name="outcomeCounts">The counts.</param>
    /// <returns>The JSON text.</returns>
    public static string WriteOutcomeCounts(IReadOnlyDictionary<ImportRowOutcome, int> outcomeCounts)
    {
        ArgumentNullException.ThrowIfNull(outcomeCounts);
        return JsonSerializer.Serialize(new Dictionary<ImportRowOutcome, int>(outcomeCounts), s_options);
    }

    /// <summary>Deserializes the per-outcome row counts from the header row.</summary>
    /// <param name="json">The stored JSON text.</param>
    /// <returns>The counts.</returns>
    /// <exception cref="InvalidDataException">Thrown when the text does not hold counts.</exception>
    public static IReadOnlyDictionary<ImportRowOutcome, int> ReadOutcomeCounts(string json)
    {
        ArgumentNullException.ThrowIfNull(json);

        return JsonSerializer.Deserialize<Dictionary<ImportRowOutcome, int>>(json, s_options)
            ?? throw new InvalidDataException("The stored import outcome counts are empty.");
    }

    private static T Read<T>(byte[] blob, int formatVersion)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(blob);

        if (formatVersion != CurrentFormatVersion)
        {
            throw new NotSupportedException(
                $"Import preview blob format version {formatVersion} is not supported.");
        }

        using var compressed = new MemoryStream(blob);
        using var gzip = new GZipStream(compressed, CompressionMode.Decompress);

        return JsonSerializer.Deserialize<T>(gzip, s_options)
            ?? throw new InvalidDataException("The stored import preview blob is empty.");
    }

    private static byte[] Compress(byte[] json)
    {
        using var output = new MemoryStream();

        using (var gzip = new GZipStream(output, CompressionLevel.Optimal, leaveOpen: true))
        {
            gzip.Write(json);
        }

        return output.ToArray();
    }

    private static JsonSerializerOptions CreateOptions()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        options.Converters.Add(new JsonStringEnumConverter(allowIntegerValues: false));
        options.Converters.Add(new InvariantDecimalConverter());
        return options;
    }

    /// <summary>Writes a decimal as an invariant-culture string and reads a string or a number.</summary>
    private sealed class InvariantDecimalConverter : JsonConverter<decimal>
    {
        public override decimal Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            if (reader.TokenType == JsonTokenType.Number)
            {
                return reader.GetDecimal();
            }

            string? text = reader.GetString();

            if (!decimal.TryParse(text, NumberStyles.Number, CultureInfo.InvariantCulture, out decimal value))
            {
                throw new JsonException("The stored decimal is not a valid invariant-culture number.");
            }

            return value;
        }

        public override void Write(Utf8JsonWriter writer, decimal value, JsonSerializerOptions options)
        {
            writer.WriteStringValue(value.ToString(CultureInfo.InvariantCulture));
        }
    }

    /// <summary>Collection-based shape of <see cref="ImportDecisions"/>, which has set-typed members.</summary>
    private sealed class DecisionsDto
    {
        public bool IncludeArchived { get; set; }

        public Dictionary<string, TrackingMode> TypeTracking { get; set; } = [];

        public List<int> AcceptedSuggestions { get; set; } = [];

        public List<int> DeclinedSuggestions { get; set; } = [];

        public Dictionary<int, bool> SelectionOverrides { get; set; } = [];
    }
}
