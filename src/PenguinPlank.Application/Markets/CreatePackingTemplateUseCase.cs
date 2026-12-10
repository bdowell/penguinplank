using System.Globalization;
using System.Text.Json;
using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.Idempotency;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Markets;

namespace PenguinPlank.Application.Markets;

/// <summary>
/// Creates a packing template of products, Consumables and Equipment for an Owner or Staff user (requirement 6.8).
/// </summary>
/// <remarks>
/// <para>
/// <b>Order of checks.</b> The idempotency key, the request shape and the referenced records are checked first and
/// write nothing, so a corrected request can reuse its key. A repeat of a successful request returns the original
/// template identifier without a second insert.
/// </para>
/// <para>
/// <b>References.</b> A Product item must reference an existing, active ProductVariant. An Equipment item must
/// reference an existing, active reusable <see cref="EventEquipment"/> catalog entry. Equipment is tracked by
/// checklist, so nothing here reads or writes an <c>InventoryBalance</c>. A Consumable references nothing.
/// </para>
/// <para>
/// <b>Atomicity.</b> The template and its items are written by one store call, which saves them in one transaction.
/// </para>
/// </remarks>
public sealed class CreatePackingTemplateUseCase
{
    /// <summary>The idempotency operation name of a packing template creation.</summary>
    public const string CreateOperation = "CreatePackingTemplate";

    private readonly IPackingTemplateStore _store;
    private readonly IdempotencyPipeline _idempotencyPipeline;
    private readonly IIdentifierGenerator _identifierGenerator;
    private readonly TimeProvider _timeProvider;

    /// <summary>Creates the use case with its injected boundaries.</summary>
    /// <param name="store">The persistence boundary.</param>
    /// <param name="idempotencyPipeline">Runs the command under its idempotency key.</param>
    /// <param name="identifierGenerator">Assigns identifiers to the new template and its items.</param>
    /// <param name="timeProvider">The injected clock.</param>
    /// <exception cref="ArgumentNullException">Thrown when any dependency is <see langword="null"/>.</exception>
    public CreatePackingTemplateUseCase(
        IPackingTemplateStore store,
        IdempotencyPipeline idempotencyPipeline,
        IIdentifierGenerator identifierGenerator,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(idempotencyPipeline);
        ArgumentNullException.ThrowIfNull(identifierGenerator);
        ArgumentNullException.ThrowIfNull(timeProvider);

        _store = store;
        _idempotencyPipeline = idempotencyPipeline;
        _identifierGenerator = identifierGenerator;
        _timeProvider = timeProvider;
    }

    /// <summary>Creates a packing template.</summary>
    /// <param name="draft">The raw template inputs.</param>
    /// <param name="idempotencyKey">The caller-supplied idempotency key.</param>
    /// <param name="actor">The authenticated Owner or Staff actor.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// The template identifier, or a typed failure: <see cref="ErrorCode.Validation"/>,
    /// <see cref="ErrorCode.ArchivedRecord"/> or <see cref="ErrorCode.IdempotencyConflict"/>.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="draft"/> or <paramref name="actor"/> is null.</exception>
    public async Task<Result<Guid>> CreateAsync(
        PackingTemplateDraft draft,
        string? idempotencyKey,
        ActorContext actor,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(draft);
        ArgumentNullException.ThrowIfNull(actor);

        if (string.IsNullOrWhiteSpace(idempotencyKey) || idempotencyKey.Length > IdempotencyKey.MaxLength)
        {
            return Result.Failure<Guid>(
                ErrorCode.Validation,
                $"An idempotency key of 1 to {IdempotencyKey.MaxLength} characters is required.");
        }

        Result<PackingTemplateDetails> details = PackingTemplatePolicy.Resolve(draft);
        if (details.IsFailure)
        {
            return Result.Failure<Guid>(details.Error);
        }

        Result references = await CheckReferencesAsync(details.Value, cancellationToken).ConfigureAwait(false);
        if (references.IsFailure)
        {
            return Result.Failure<Guid>(references.Error);
        }

        IdempotencyPipelineResult<Guid> outcome = await _idempotencyPipeline
            .ExecuteAsync(
                new IdempotencyKey(idempotencyKey),
                Caller.FromActor(actor),
                new Operation(CreateOperation),
                PayloadHasher.Compute(BuildPayload(details.Value)),
                async token =>
                {
                    Guid templateId = await InsertAsync(details.Value, token).ConfigureAwait(false);
                    return new CommandExecution<Guid>(
                        templateId,
                        new ResultRef(templateId.ToString("D", CultureInfo.InvariantCulture)));
                },
                cancellationToken)
            .ConfigureAwait(false);

        if (outcome.Conflict is BusinessError conflict)
        {
            return Result.Failure<Guid>(conflict);
        }

        return outcome.WasExecuted ? Result.Success(outcome.Value) : Replay(outcome.StoredResult);
    }

    private async Task<Result> CheckReferencesAsync(PackingTemplateDetails details, CancellationToken cancellationToken)
    {
        Guid[] variantIds = ReferencesOf(details, PackingItemKind.Product);
        Guid[] equipmentIds = ReferencesOf(details, PackingItemKind.Equipment);
        if (variantIds.Length == 0 && equipmentIds.Length == 0)
        {
            return Result.Success();
        }

        PackingReferenceFacts facts = await _store
            .GetReferenceFactsAsync(variantIds, equipmentIds, cancellationToken)
            .ConfigureAwait(false);
        return PackingReferencePolicy.Check(details.Items, facts.VariantActiveById, facts.EquipmentActiveById);
    }

    private static Guid[] ReferencesOf(PackingTemplateDetails details, PackingItemKind kind) =>
        // Items without a reference were filtered out in the same expression.
        [.. details.Items.Where(item => item.Kind == kind && item.ReferenceId is not null).Select(item => item.ReferenceId!.Value)];

    // The items are ordered so the same template listed in another order hashes the same.
    private static string BuildPayload(PackingTemplateDetails details) =>
        JsonSerializer.Serialize(new
        {
            name = details.Name,
            description = details.Description,
            items = details.Items
                .Select(item => new
                {
                    kind = PackingItemKindNames.ToStored(item.Kind),
                    referenceId = item.ReferenceId,
                    displayName = item.DisplayName,
                    plannedQuantity = item.PlannedQuantity,
                    instructions = item.Instructions,
                })
                .OrderBy(item => item.kind, StringComparer.Ordinal)
                .ThenBy(item => item.referenceId)
                .ThenBy(item => item.displayName, StringComparer.Ordinal),
        });

    private async Task<Guid> InsertAsync(PackingTemplateDetails details, CancellationToken cancellationToken)
    {
        Guid templateId = _identifierGenerator.NewId();
        var record = new NewPackingTemplateRecord
        {
            TemplateId = templateId,
            Details = details,
            ItemIds = [.. details.Items.Select(_ => _identifierGenerator.NewId())],
            CreatedAtUtc = _timeProvider.GetUtcNow(),
        };

        await _store.CreateTemplateAsync(record, cancellationToken).ConfigureAwait(false);
        return templateId;
    }

    private static Result<Guid> Replay(ResultRef? stored) =>
        Guid.TryParse(stored?.Value, out Guid templateId)
            ? Result.Success(templateId)
            : Result.Failure<Guid>(
                ErrorCode.Validation,
                "The stored result of the original request cannot be replayed.");
}
