using System.Globalization;
using System.Text.Json;
using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.Common;
using PenguinPlank.Application.Idempotency;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Markets;

namespace PenguinPlank.Application.Markets;

/// <summary>The inputs of a packing plan creation.</summary>
/// <param name="EventId">The Event that receives the plan.</param>
/// <param name="TemplateId">The template whose items are copied.</param>
public sealed record CreatePackingPlanRequest(Guid EventId, Guid TemplateId);

/// <summary>
/// Creates an Event's packing plan by copying the items of a packing template into packing lines (requirements 6.9
/// and 6.10).
/// </summary>
/// <remarks>
/// <para>
/// <b>Copy, not link.</b> The copy is made by <see cref="PackingPlanCopier"/>. A line stores its own kind,
/// reference, name, quantity and instructions and no template identifier, so a later template edit cannot change a
/// plan that was already created. Every line starts unpacked and unchecked. Equipment and Consumable lines hold no
/// allocation and never touch an <c>InventoryBalance</c>.
/// </para>
/// <para>
/// <b>Order of checks.</b> The idempotency key and the template come first and write nothing. The Event's own
/// state (it must exist, be neither closed nor canceled, and have no plan yet) is judged by the store under the
/// Event row's update lock, inside one transaction, so two requests for the same Event cannot both create a plan.
/// Such a refusal is recorded against the key, so a retry replays it.
/// </para>
/// </remarks>
public sealed class CreatePackingPlanUseCase
{
    /// <summary>The idempotency operation name of a packing plan creation.</summary>
    public const string CreateOperation = "CreatePackingPlan";

    private const string RejectedPrefix = "rejected:";

    private readonly IPackingTemplateReader _templateReader;
    private readonly IEventPackingPlanStore _planStore;
    private readonly ITransactionRunner _transactionRunner;
    private readonly IdempotencyPipeline _idempotencyPipeline;
    private readonly IIdentifierGenerator _identifierGenerator;
    private readonly TimeProvider _timeProvider;

    /// <summary>Creates the use case with its injected boundaries.</summary>
    /// <param name="templateReader">Reads the template to copy.</param>
    /// <param name="planStore">The persistence boundary.</param>
    /// <param name="transactionRunner">Owns the transaction around the plan write.</param>
    /// <param name="idempotencyPipeline">Runs the command under its idempotency key.</param>
    /// <param name="identifierGenerator">Assigns identifiers to the new lines.</param>
    /// <param name="timeProvider">The injected clock.</param>
    /// <exception cref="ArgumentNullException">Thrown when any dependency is <see langword="null"/>.</exception>
    public CreatePackingPlanUseCase(
        IPackingTemplateReader templateReader,
        IEventPackingPlanStore planStore,
        ITransactionRunner transactionRunner,
        IdempotencyPipeline idempotencyPipeline,
        IIdentifierGenerator identifierGenerator,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(templateReader);
        ArgumentNullException.ThrowIfNull(planStore);
        ArgumentNullException.ThrowIfNull(transactionRunner);
        ArgumentNullException.ThrowIfNull(idempotencyPipeline);
        ArgumentNullException.ThrowIfNull(identifierGenerator);
        ArgumentNullException.ThrowIfNull(timeProvider);

        _templateReader = templateReader;
        _planStore = planStore;
        _transactionRunner = transactionRunner;
        _idempotencyPipeline = idempotencyPipeline;
        _identifierGenerator = identifierGenerator;
        _timeProvider = timeProvider;
    }

    /// <summary>Creates the packing plan of an Event from a template.</summary>
    /// <param name="request">The Event and the template to copy.</param>
    /// <param name="idempotencyKey">The caller-supplied idempotency key.</param>
    /// <param name="actor">The authenticated Owner or Staff actor.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// The number of lines created, or a typed failure: <see cref="ErrorCode.Validation"/>,
    /// <see cref="ErrorCode.NotFound"/>, <see cref="ErrorCode.ArchivedRecord"/> for an inactive template,
    /// <see cref="ErrorCode.EventClosed"/>, <see cref="ErrorCode.IllegalStateTransition"/> for a canceled Event or an
    /// Event that already has a plan, or <see cref="ErrorCode.IdempotencyConflict"/>.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="request"/> or <paramref name="actor"/> is null.</exception>
    public async Task<Result<int>> CreateAsync(
        CreatePackingPlanRequest request,
        string? idempotencyKey,
        ActorContext actor,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(actor);

        if (string.IsNullOrWhiteSpace(idempotencyKey) || idempotencyKey.Length > IdempotencyKey.MaxLength)
        {
            return Result.Failure<int>(
                ErrorCode.Validation,
                $"An idempotency key of 1 to {IdempotencyKey.MaxLength} characters is required.");
        }

        if (request.TemplateId == Guid.Empty)
        {
            return Result.Failure<int>(ErrorCode.Validation, "A packing template is required.");
        }

        PackingTemplateView? template = await _templateReader
            .GetAsync(request.TemplateId, cancellationToken)
            .ConfigureAwait(false);
        if (template is null)
        {
            return Result.Failure<int>(ErrorCode.NotFound, "The packing template does not exist.");
        }

        if (!template.IsActive)
        {
            return Result.Failure<int>(ErrorCode.ArchivedRecord, "The packing template is inactive.");
        }

        if (template.Items.Count == 0)
        {
            return Result.Failure<int>(ErrorCode.Validation, "The packing template has no items to copy.");
        }

        IReadOnlyList<PackingPlanLine> lines = PackingPlanCopier.Copy(ToDetails(template.Items));

        IdempotencyPipelineResult<Result<int>> outcome = await _idempotencyPipeline
            .ExecuteAsync(
                new IdempotencyKey(idempotencyKey),
                Caller.FromActor(actor),
                new Operation(CreateOperation),
                PayloadHasher.Compute(BuildPayload(request)),
                async token =>
                {
                    Result<int> result = await _transactionRunner
                        .RunAsync(workToken => InsertAsync(request.EventId, lines, workToken), token)
                        .ConfigureAwait(false);
                    ResultRef reference = result.IsSuccess
                        ? new ResultRef(result.Value.ToString("D", CultureInfo.InvariantCulture))
                        : new ResultRef(RejectedPrefix + result.Error.Code);
                    return new CommandExecution<Result<int>>(result, reference);
                },
                cancellationToken)
            .ConfigureAwait(false);

        if (outcome.Conflict is BusinessError conflict)
        {
            return Result.Failure<int>(conflict);
        }

        return outcome.WasExecuted ? outcome.Value : Replay(outcome.StoredResult);
    }

    private static IReadOnlyList<PackingItemDetails> ToDetails(IReadOnlyList<PackingItemView> items) =>
        [
            .. items.Select(item => new PackingItemDetails(
                item.Kind,
                item.ReferenceId,
                item.Kind == PackingItemKind.Consumable ? item.Label : null,
                item.PlannedQuantity,
                item.Instructions)),
        ];

    private static string BuildPayload(CreatePackingPlanRequest request) =>
        JsonSerializer.Serialize(new { eventId = request.EventId, templateId = request.TemplateId });

    private async Task<Result<int>> InsertAsync(
        Guid eventId,
        IReadOnlyList<PackingPlanLine> lines,
        CancellationToken cancellationToken)
    {
        var record = new NewPackingPlanRecord
        {
            EventId = eventId,
            Lines = [.. lines.Select(line => new NewPackingPlanLineRecord(_identifierGenerator.NewId(), line))],
            CreatedAtUtc = _timeProvider.GetUtcNow(),
        };

        Result saved = await _planStore.CreatePlanAsync(record, cancellationToken).ConfigureAwait(false);
        return saved.IsFailure ? Result.Failure<int>(saved.Error) : Result.Success(record.Lines.Count);
    }

    private static Result<int> Replay(ResultRef? stored)
    {
        string text = stored?.Value ?? string.Empty;
        if (text.StartsWith(RejectedPrefix, StringComparison.Ordinal))
        {
            ErrorCode code = Enum.TryParse(text[RejectedPrefix.Length..], out ErrorCode parsed) && parsed != ErrorCode.None
                ? parsed
                : ErrorCode.Validation;
            return Result.Failure<int>(code, "The original request was refused.");
        }

        return int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int count)
            ? Result.Success(count)
            : Result.Failure<int>(
                ErrorCode.Validation,
                "The stored result of the original request cannot be replayed.");
    }
}
