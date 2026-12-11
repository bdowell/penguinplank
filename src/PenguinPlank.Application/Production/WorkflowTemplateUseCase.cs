using System.Globalization;
using System.Text.Json;
using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.Idempotency;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Production;

namespace PenguinPlank.Application.Production;

/// <summary>
/// Creates and edits workflow templates for an Owner: stages may be omitted, reordered, and given an
/// optional expected wait, and an edit must carry the current Row_Version (requirements 3.1, 3.2).
/// </summary>
/// <remarks>
/// <para>
/// <b>Order of checks.</b> Authorization (Owner only) comes first, then the idempotency key (create) and the
/// content rules in <see cref="WorkflowTemplatePolicy"/>. A rejected request writes nothing.
/// </para>
/// <para>
/// <b>Create.</b> Runs under <see cref="IdempotencyPipeline"/>. A repeat of the same key and payload returns
/// the original template identifier without a second insert. A reused key with a different payload returns
/// <see cref="ErrorCode.IdempotencyConflict"/>.
/// </para>
/// <para>
/// <b>Edit.</b> Protected by the <c>If-Match</c> row version rather than an idempotency key. A stale token
/// returns <see cref="ErrorCode.StaleVersion"/> and changes nothing, so a retry after success is refused
/// instead of applied twice. Stage identity is preserved through <see cref="WorkflowStageEditPlanner"/>, so
/// editing a template never alters the snapshot of a batch that already started from it (requirement 3.5).
/// The audit interceptor records the change in the same transaction, attributed to the current actor.
/// </para>
/// </remarks>
public sealed class WorkflowTemplateUseCase
{
    /// <summary>The idempotency operation name of a template creation.</summary>
    public const string CreateOperation = "CreateProductionWorkflow";

    private const string RejectedPrefix = "rejected:";

    private readonly IWorkflowStore _workflowStore;
    private readonly IdempotencyPipeline _idempotencyPipeline;
    private readonly IIdentifierGenerator _identifierGenerator;
    private readonly TimeProvider _timeProvider;

    /// <summary>Creates the use case with its injected boundaries.</summary>
    /// <param name="workflowStore">The persistence boundary.</param>
    /// <param name="idempotencyPipeline">Runs the create command under its idempotency key.</param>
    /// <param name="identifierGenerator">Assigns identifiers to new templates and stages.</param>
    /// <param name="timeProvider">The injected clock.</param>
    /// <exception cref="ArgumentNullException">Thrown when any dependency is <see langword="null"/>.</exception>
    public WorkflowTemplateUseCase(
        IWorkflowStore workflowStore,
        IdempotencyPipeline idempotencyPipeline,
        IIdentifierGenerator identifierGenerator,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(workflowStore);
        ArgumentNullException.ThrowIfNull(idempotencyPipeline);
        ArgumentNullException.ThrowIfNull(identifierGenerator);
        ArgumentNullException.ThrowIfNull(timeProvider);

        _workflowStore = workflowStore;
        _idempotencyPipeline = idempotencyPipeline;
        _identifierGenerator = identifierGenerator;
        _timeProvider = timeProvider;
    }

    /// <summary>Creates a workflow template.</summary>
    /// <param name="request">The template inputs.</param>
    /// <param name="idempotencyKey">The caller-supplied idempotency key.</param>
    /// <param name="actor">The authenticated actor.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The template identifier, or a typed failure.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="request"/> or <paramref name="actor"/> is null.</exception>
    public async Task<Result<Guid>> CreateAsync(
        CreateWorkflowRequest request,
        string? idempotencyKey,
        ActorContext actor,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(actor);

        if (actor.Role != Role.Owner)
        {
            return Result.Failure<Guid>(ErrorCode.Forbidden, "Only an Owner can create a workflow.");
        }

        if (string.IsNullOrWhiteSpace(idempotencyKey) || idempotencyKey.Length > IdempotencyKey.MaxLength)
        {
            return Result.Failure<Guid>(
                ErrorCode.Validation,
                $"An idempotency key of 1 to {IdempotencyKey.MaxLength} characters is required.");
        }

        Result validation = WorkflowTemplatePolicy.Validate(request.Name, request.Description, request.Stages);
        if (validation.IsFailure)
        {
            return Result.Failure<Guid>(validation.Error);
        }

        IdempotencyPipelineResult<Result<Guid>> outcome = await _idempotencyPipeline
            .ExecuteAsync(
                new IdempotencyKey(idempotencyKey),
                Caller.FromActor(actor),
                new Operation(CreateOperation),
                // WorkflowTemplatePolicy.Validate succeeded above: the name, the stages and each stage name are present.
                PayloadHasher.Compute(BuildPayload(request.Name!, request.Description, request.Stages!)),
                async token =>
                {
                    Result<Guid> result = await InsertAsync(request, token).ConfigureAwait(false);
                    ResultRef reference = result.IsSuccess
                        ? new ResultRef(result.Value.ToString("D", CultureInfo.InvariantCulture))
                        : new ResultRef(RejectedPrefix + result.Error.Code);
                    return new CommandExecution<Result<Guid>>(result, reference);
                },
                cancellationToken)
            .ConfigureAwait(false);

        if (outcome.Conflict is BusinessError conflict)
        {
            return Result.Failure<Guid>(conflict);
        }

        return outcome.WasExecuted ? outcome.Value : Replay(outcome.StoredResult);
    }

    /// <summary>Edits a workflow template under the caller's row-version token.</summary>
    /// <param name="request">The edit inputs and the version they must match.</param>
    /// <param name="actor">The authenticated actor.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// Success, or a typed failure: <see cref="ErrorCode.Forbidden"/>, <see cref="ErrorCode.Validation"/>,
    /// <see cref="ErrorCode.NotFound"/>, or <see cref="ErrorCode.StaleVersion"/> for a stale or unreadable token.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="request"/> or <paramref name="actor"/> is null.</exception>
    public async Task<Result> UpdateAsync(
        UpdateWorkflowRequest request,
        ActorContext actor,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(actor);

        if (actor.Role != Role.Owner)
        {
            return Result.Failure(ErrorCode.Forbidden, "Only an Owner can edit a workflow.");
        }

        Result validation = WorkflowTemplatePolicy.Validate(request.Name, request.Description, request.Stages);
        if (validation.IsFailure)
        {
            return validation;
        }

        if (!ETag.TryParse(request.ExpectedVersion, out byte[] expectedRowVersion))
        {
            return StaleVersionFailure();
        }

        IReadOnlyCollection<Guid>? activeStageIds = await _workflowStore
            .GetActiveStageIdsAsync(request.WorkflowId, cancellationToken)
            .ConfigureAwait(false);
        if (activeStageIds is null)
        {
            return Result.Failure(ErrorCode.NotFound, "The workflow does not exist.");
        }

        // WorkflowTemplatePolicy.Validate succeeded above: the stages and each stage are present.
        Result<WorkflowStageEditPlan> planResult = WorkflowStageEditPlanner.Plan(activeStageIds, request.Stages!.Select(stage => stage!).ToList());
        if (planResult.IsFailure)
        {
            return Result.Failure(planResult.Error);
        }

        WorkflowStageEditPlan plan = planResult.Value;
        var record = new WorkflowEditRecord
        {
            WorkflowId = request.WorkflowId,
            // The request was validated by WorkflowTemplatePolicy before this point: the name, stages and stage names are present.
            Name = request.Name!.Trim(),
            Description = NormalizeDescription(request.Description),
            ActiveFlag = request.ActiveFlag,
            UpdatedAtUtc = _timeProvider.GetUtcNow(),
            Stages = [.. plan.Stages.Select(stage => new WorkflowStageWrite(
                stage.ExistingStageId ?? _identifierGenerator.NewId(),
                stage.ExistingStageId is null,
                stage.Name,
                stage.SequenceOrder,
                stage.ExpectedWaitHours,
                stage.IsOptional))],
            RetiredStageIds = plan.RetiredStageIds,
        };

        return await _workflowStore
            .SaveEditAsync(record, expectedRowVersion, cancellationToken)
            .ConfigureAwait(false);
    }

    private static string? NormalizeDescription(string? description) =>
        string.IsNullOrWhiteSpace(description) ? null : description.Trim();

    private static string BuildPayload(string name, string? description, IReadOnlyList<WorkflowStageDraft?> stages) =>
        JsonSerializer.Serialize(new
        {
            name = name.Trim(),
            description = NormalizeDescription(description),
            stages = stages.Select(stage => new
            {
                // Only validated stages reach the payload: each stage and its name are present.
                name = stage!.Name!.Trim(),
                expectedWaitHours = stage.ExpectedWaitHours ?? 0,
                isOptional = stage.IsOptional,
            }),
        });

    private async Task<Result<Guid>> InsertAsync(CreateWorkflowRequest request, CancellationToken cancellationToken)
    {
        DateTimeOffset createdAtUtc = _timeProvider.GetUtcNow();
        Guid workflowId = _identifierGenerator.NewId();

        var record = new NewWorkflowRecord
        {
            WorkflowId = workflowId,
            // The request was validated by WorkflowTemplatePolicy before this point: the name, stages and stage names are present.
            Name = request.Name!.Trim(),
            Description = NormalizeDescription(request.Description),
            CreatedAtUtc = createdAtUtc,
            Stages = [.. request.Stages!.Select((stage, index) => new WorkflowStageWrite(
                _identifierGenerator.NewId(),
                IsNew: true,
                stage!.Name!.Trim(),
                index,
                stage.ExpectedWaitHours ?? 0,
                stage.IsOptional))],
        };

        await _workflowStore.InsertAsync(record, cancellationToken).ConfigureAwait(false);
        return Result.Success(workflowId);
    }

    private static Result<Guid> Replay(ResultRef? stored)
    {
        string text = stored?.Value ?? string.Empty;

        if (text.StartsWith(RejectedPrefix, StringComparison.Ordinal))
        {
            ErrorCode code = Enum.TryParse(text[RejectedPrefix.Length..], out ErrorCode parsed) && parsed != ErrorCode.None
                ? parsed
                : ErrorCode.Validation;
            return Result.Failure<Guid>(code, "The original request with this idempotency key was rejected.");
        }

        return Guid.TryParse(text, out Guid workflowId)
            ? Result.Success(workflowId)
            : Result.Failure<Guid>(
                ErrorCode.Validation,
                "The stored result of the original request cannot be replayed.");
    }

    private static Result StaleVersionFailure() =>
        Result.Failure(
            ErrorCode.StaleVersion,
            "The record was changed by someone else since you loaded it. "
                + "Refresh to see the latest version and reapply your changes.");
}
