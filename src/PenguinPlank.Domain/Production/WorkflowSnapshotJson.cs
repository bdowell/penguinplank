using System.Text.Json;

namespace PenguinPlank.Domain.Production;

/// <summary>
/// Converts a <see cref="WorkflowSnapshot"/> to and from the text stored in
/// <see cref="ProductionBatch.WorkflowSnapshot"/>. The format is fixed so a stored snapshot stays readable.
/// </summary>
public static class WorkflowSnapshotJson
{
    /// <summary>The column length of <see cref="ProductionBatch.WorkflowSnapshot"/>.</summary>
    public const int MaximumLength = 4000;

    private static readonly JsonSerializerOptions s_options = new(JsonSerializerDefaults.Web);

    /// <summary>Serializes a snapshot.</summary>
    /// <param name="snapshot">The snapshot.</param>
    /// <returns>The JSON text.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="snapshot"/> is <see langword="null"/>.</exception>
    public static string Serialize(WorkflowSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        return JsonSerializer.Serialize(snapshot, s_options);
    }

    /// <summary>Reads a stored snapshot.</summary>
    /// <param name="json">The stored JSON text.</param>
    /// <returns>The snapshot.</returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="json"/> is empty or not a snapshot.</exception>
    public static WorkflowSnapshot Deserialize(string json)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(json);

        try
        {
            return JsonSerializer.Deserialize<WorkflowSnapshot>(json, s_options)
                ?? throw new ArgumentException("The stored workflow snapshot is empty.", nameof(json));
        }
        catch (JsonException exception)
        {
            throw new ArgumentException("The stored workflow snapshot cannot be read.", nameof(json), exception);
        }
    }
}
