using System.Globalization;
using System.Text.Json;
using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.Idempotency;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Markets;

namespace PenguinPlank.Application.Markets;

/// <summary>
/// Creates an Event and its one Event Location for an Owner (requirements 6.1 to 6.5, 15.4).
/// </summary>
/// <remarks>
/// <para>
/// <b>Order of checks.</b> Authorization (Owner only), the idempotency key and the request shape come first and
/// write nothing. A request that fails validation is rejected before the idempotency pipeline, so a corrected
/// request can reuse its key. A repeat of a successful request returns the original Event identifier without a
/// second insert.
/// </para>
/// <para>
/// <b>Atomicity.</b> The Event and its Location are written by one store call, which saves both rows in one
/// transaction. The Location code derives from the Event identifier (see <see cref="EventLocationCodePolicy"/>).
/// The Event starts at <see cref="EventStatusNames.InitialStatus"/> with a Draft public description.
/// </para>
/// </remarks>
public sealed class CreateEventUseCase
{
    /// <summary>The idempotency operation name of an Event creation.</summary>
    public const string CreateOperation = "CreateEvent";

    private readonly IEventStore _eventStore;
    private readonly IdempotencyPipeline _idempotencyPipeline;
    private readonly IIdentifierGenerator _identifierGenerator;
    private readonly TimeProvider _timeProvider;

    /// <summary>Creates the use case with its injected boundaries.</summary>
    /// <param name="eventStore">The persistence boundary.</param>
    /// <param name="idempotencyPipeline">Runs the command under its idempotency key.</param>
    /// <param name="identifierGenerator">Assigns identifiers to the new Event and Location.</param>
    /// <param name="timeProvider">The injected clock.</param>
    /// <exception cref="ArgumentNullException">Thrown when any dependency is <see langword="null"/>.</exception>
    public CreateEventUseCase(
        IEventStore eventStore,
        IdempotencyPipeline idempotencyPipeline,
        IIdentifierGenerator identifierGenerator,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(eventStore);
        ArgumentNullException.ThrowIfNull(idempotencyPipeline);
        ArgumentNullException.ThrowIfNull(identifierGenerator);
        ArgumentNullException.ThrowIfNull(timeProvider);

        _eventStore = eventStore;
        _idempotencyPipeline = idempotencyPipeline;
        _identifierGenerator = identifierGenerator;
        _timeProvider = timeProvider;
    }

    /// <summary>Creates an Event.</summary>
    /// <param name="draft">The raw Event inputs.</param>
    /// <param name="idempotencyKey">The caller-supplied idempotency key.</param>
    /// <param name="actor">The authenticated actor.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The Event identifier, or a typed failure.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="draft"/> or <paramref name="actor"/> is null.</exception>
    public async Task<Result<Guid>> CreateAsync(
        EventDetailsDraft draft,
        string? idempotencyKey,
        ActorContext actor,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(draft);
        ArgumentNullException.ThrowIfNull(actor);

        if (actor.Role != Role.Owner)
        {
            return Result.Failure<Guid>(ErrorCode.Forbidden, "Only an Owner can create an event.");
        }

        if (string.IsNullOrWhiteSpace(idempotencyKey) || idempotencyKey.Length > IdempotencyKey.MaxLength)
        {
            return Result.Failure<Guid>(
                ErrorCode.Validation,
                $"An idempotency key of 1 to {IdempotencyKey.MaxLength} characters is required.");
        }

        Result<EventDetails> details = EventDetailsPolicy.Resolve(draft);
        if (details.IsFailure)
        {
            return Result.Failure<Guid>(details.Error);
        }

        IdempotencyPipelineResult<Guid> outcome = await _idempotencyPipeline
            .ExecuteAsync(
                new IdempotencyKey(idempotencyKey),
                Caller.FromActor(actor),
                new Operation(CreateOperation),
                PayloadHasher.Compute(BuildPayload(details.Value)),
                async token =>
                {
                    Guid eventId = await InsertAsync(details.Value, token).ConfigureAwait(false);
                    return new CommandExecution<Guid>(eventId, new ResultRef(eventId.ToString("D", CultureInfo.InvariantCulture)));
                },
                cancellationToken)
            .ConfigureAwait(false);

        if (outcome.Conflict is BusinessError conflict)
        {
            return Result.Failure<Guid>(conflict);
        }

        return outcome.WasExecuted ? Result.Success(outcome.Value) : Replay(outcome.StoredResult);
    }

    private static string BuildPayload(EventDetails details) =>
        JsonSerializer.Serialize(new
        {
            name = details.Name,
            venue = details.Venue,
            address = details.Address,
            timezone = details.Timezone,
            start = details.Start.ToString("O", CultureInfo.InvariantCulture),
            end = details.End.ToString("O", CultureInfo.InvariantCulture),
            setup = details.Setup?.ToString("O", CultureInfo.InvariantCulture),
            loadOut = details.LoadOut?.ToString("O", CultureInfo.InvariantCulture),
            applicationStatus = details.ApplicationStatus,
            applicationFee = details.ApplicationFee,
            boothFee = details.BoothFee,
            notes = details.Notes,
            internalDescription = details.InternalDescription,
            publicDescription = details.PublicDescription,
        });

    private async Task<Guid> InsertAsync(EventDetails details, CancellationToken cancellationToken)
    {
        Guid eventId = _identifierGenerator.NewId();
        var record = new NewEventRecord
        {
            EventId = eventId,
            LocationId = _identifierGenerator.NewId(),
            LocationCode = EventLocationCodePolicy.ForEvent(eventId),
            Details = details,
            Status = EventStatusNames.InitialStatus,
            CreatedAtUtc = _timeProvider.GetUtcNow(),
        };

        await _eventStore.CreateEventAsync(record, cancellationToken).ConfigureAwait(false);
        return eventId;
    }

    private static Result<Guid> Replay(ResultRef? stored) =>
        Guid.TryParse(stored?.Value, out Guid eventId)
            ? Result.Success(eventId)
            : Result.Failure<Guid>(
                ErrorCode.Validation,
                "The stored result of the original request cannot be replayed.");
}
