namespace PenguinPlank.Application.Integrations.Worker;

/// <summary>The counts from one processing cycle.</summary>
/// <param name="Leased">Items leased.</param>
/// <param name="Succeeded">Items completed.</param>
/// <param name="Rescheduled">Items failed and scheduled for a later attempt.</param>
/// <param name="Released">Items returned unchanged because no connector is enabled.</param>
/// <param name="Lost">Items whose lease was lost before the worker could record an outcome; the new holder owns the result.</param>
/// <param name="Abandoned">Items that ran out of attempts, or were stuck on their final attempt, and were reported to the exception queue.</param>
public sealed record WorkBatchResult(
    int Leased,
    int Succeeded,
    int Rescheduled,
    int Released,
    int Lost = 0,
    int Abandoned = 0);
