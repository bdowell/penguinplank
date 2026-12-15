using System.Text.Json;
using System.Text.Json.Serialization;

namespace PenguinPlank.Application.Marketing.Publishing;

/// <summary>Rejects JSON serialization and deserialization of a <see cref="SecretToken"/>, so it can never be written into a response, log or file by a serializer.</summary>
internal sealed class SecretTokenJsonConverter : JsonConverter<SecretToken>
{
    /// <inheritdoc />
    public override SecretToken Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        throw new NotSupportedException("A SecretToken cannot be deserialized.");

    /// <inheritdoc />
    public override void Write(Utf8JsonWriter writer, SecretToken value, JsonSerializerOptions options) =>
        throw new NotSupportedException("A SecretToken cannot be serialized.");
}
