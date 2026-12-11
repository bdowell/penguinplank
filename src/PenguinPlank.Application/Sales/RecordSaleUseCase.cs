using System.Globalization;
using System.Text.Json;
using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.Common;
using PenguinPlank.Application.Idempotency;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Markets;
using PenguinPlank.Domain.Sales;

namespace PenguinPlank.Application.Sales;

/// <summary>
/// Records a sale under an idempotency key: it validates the request, decides which Location the stock comes from,
/// and writes the Sale, its lines, and the Sale movement in one transaction (requirements 9.1, 9.3 to 9.5, 9.8 to
/// 9.13, 12.10).
/// </summary>
/// <remarks>
/// <para>
/// <b>Order of checks.</b> The idempotency key, the header, the payment method, and every line are validated first. A
/// request that fails them never reaches the idempotency pipeline or the store, so it writes nothing and consumes no
/// key. A valid request runs through <see cref="IdempotencyPipeline"/>.
/// </para>
/// <para>
/// <b>Transaction.</b> The Event lookup, the source Location decision, and <see cref="ISaleStore.RecordAsync"/> run
/// inside one <see cref="ITransactionRunner"/> transaction. Any failure, such as one line with too little stock, rolls
/// the whole sale back, so balances, ledger entries, and sale rows stay as they were (requirement 9.5). The failure is
/// recorded against the key, so a retry with the same key and payload replays it. A retry after a failure needs a new
/// key.
/// </para>
/// <para>
/// <b>Money and cost.</b> Amounts are rounded to cents by <see cref="SaleTotalsCalculator"/>. The use case never
/// supplies a cost, so the stored cost snapshots stay empty (requirement 9.13).
/// </para>
/// <para>
/// <b>Audit.</b> The use case adds no audit code. The EF audit interceptor writes an <c>AuditEntry</c> for each
/// inserted row in the same transaction, attributed to the current <see cref="ActorContext"/>, and the Sale movement
/// stores the actor identifier (requirement 9.12).
/// </para>
/// </remarks>
public sealed class RecordSaleUseCase
{
    /// <summary>The idempotency operation name of a record-sale command.</summary>
    public const string RecordSaleOperation = "RecordSale";

    private const string RejectedPrefix = "rejected:";

    private readonly ISaleStore _saleStore;
    private readonly ITransactionRunner _transactionRunner;
    private readonly IdempotencyPipeline _idempotencyPipeline;

    /// <summary>Creates the use case with its injected boundaries.</summary>
    /// <param name="saleStore">Reads Event facts and writes the sale.</param>
    /// <param name="transactionRunner">Owns the transaction around the sale.</param>
    /// <param name="idempotencyPipeline">Runs the command under its idempotency key.</param>
    /// <exception cref="ArgumentNullException">Thrown when any dependency is <see langword="null"/>.</exception>
    public RecordSaleUseCase(
        ISaleStore saleStore,
        ITransactionRunner transactionRunner,
        IdempotencyPipeline idempotencyPipeline)
    {
        ArgumentNullException.ThrowIfNull(saleStore);
        ArgumentNullException.ThrowIfNull(transactionRunner);
        ArgumentNullException.ThrowIfNull(idempotencyPipeline);

        _saleStore = saleStore;
        _transactionRunner = transactionRunner;
        _idempotencyPipeline = idempotencyPipeline;
    }

    /// <summary>Records a sale.</summary>
    /// <param name="request">The sale inputs.</param>
    /// <param name="idempotencyKey">The caller-supplied idempotency key.</param>
    /// <param name="actor">The authenticated actor.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// The sale identifier, or a typed failure: <see cref="ErrorCode.Validation"/>, <see cref="ErrorCode.NotFound"/>,
    /// <see cref="ErrorCode.EventClosed"/>, <see cref="ErrorCode.ArchivedRecord"/>,
    /// <see cref="ErrorCode.InsufficientStock"/>, <see cref="ErrorCode.SerializedPieceUnavailable"/>, or
    /// <see cref="ErrorCode.IdempotencyConflict"/>.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="request"/> or <paramref name="actor"/> is null.</exception>
    public async Task<Result<Guid>> RecordAsync(
        RecordSaleRequest request,
        string? idempotencyKey,
        ActorContext actor,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(actor);

        if (string.IsNullOrWhiteSpace(idempotencyKey) || idempotencyKey.Length > IdempotencyKey.MaxLength)
        {
            return Result.Failure<Guid>(
                ErrorCode.Validation,
                $"An idempotency key of 1 to {IdempotencyKey.MaxLength} characters is required.");
        }

        Result<ValidatedSale> validated = Validate(request);
        if (validated.IsFailure)
        {
            return Result.Failure<Guid>(validated.Error);
        }

        ValidatedSale sale = validated.Value;
        IdempotencyPipelineResult<Result<Guid>> outcome = await _idempotencyPipeline
            .ExecuteAsync(
                new IdempotencyKey(idempotencyKey),
                Caller.FromActor(actor),
                new Operation(RecordSaleOperation),
                PayloadHasher.Compute(BuildPayload(request, sale)),
                async token =>
                {
                    Result<Guid> result = await _transactionRunner
                        .RunAsync(workToken => SellAsync(request, sale, actor, workToken), token)
                        .ConfigureAwait(false);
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

    private static Result<ValidatedSale> Validate(RecordSaleRequest request)
    {
        Result header = SaleHeaderPolicy.Validate(request.SaleDate, request.Channel, request.ExternalReference);
        if (header.IsFailure)
        {
            return Result.Failure<ValidatedSale>(header.Error);
        }

        // Checked here as well as in the source policy so a request that can never succeed consumes no key.
        if (request.EventId == Guid.Empty
            || (request.EventId is null && (request.LocationId is null || request.LocationId == Guid.Empty)))
        {
            return Result.Failure<ValidatedSale>(ErrorCode.Validation, "A valid event or location is required.");
        }

        PaymentMethod? paymentMethod = null;
        if (!string.IsNullOrWhiteSpace(request.PaymentMethod))
        {
            // The attempted value is never echoed or stored: it could be a card number (requirement 9.2).
            if (!PaymentMethodNames.TryParse(request.PaymentMethod, out PaymentMethod parsed))
            {
                return Result.Failure<ValidatedSale>(ErrorCode.Validation, "The payment method must be Cash or Card.");
            }

            paymentMethod = parsed;
        }

        if (request.Lines is null)
        {
            return Result.Failure<ValidatedSale>(ErrorCode.Validation, "A sale needs at least one line.");
        }

        var money = new List<SaleLineMoney>(request.Lines.Count);
        foreach (SaleLineRequest? line in request.Lines)
        {
            Result shape = ValidateLineShape(line);
            if (shape.IsFailure)
            {
                return Result.Failure<ValidatedSale>(shape.Error);
            }

            // ValidateLineShape succeeded: the line and its price, discount and tax are present.
            money.Add(new SaleLineMoney(line!.Quantity, line.UnitPrice!.Value, line.LineDiscount!.Value, line.Tax!.Value));
        }

        Result<SaleTotals> totals = SaleTotalsCalculator.Calculate(money);
        return totals.IsFailure
            ? Result.Failure<ValidatedSale>(totals.Error)
            // SaleHeaderPolicy.Validate succeeded above, so the channel is present.
            : Result.Success(new ValidatedSale(request.Channel!.Trim(), paymentMethod, totals.Value));
    }

    private static Result ValidateLineShape(SaleLineRequest? line)
    {
        if (line is null)
        {
            return Result.Failure(ErrorCode.Validation, "A sale line is required.");
        }

        if (line.VariantId == Guid.Empty)
        {
            return Result.Failure(ErrorCode.Validation, "Every sale line needs a variant.");
        }

        if (line.PieceId == Guid.Empty)
        {
            return Result.Failure(ErrorCode.Validation, "The piece identifier is not valid.");
        }

        return line.UnitPrice is null || line.LineDiscount is null || line.Tax is null
            ? Result.Failure(ErrorCode.Validation, "Every sale line needs a unit price, a discount, and a tax amount.")
            : Result.Success();
    }

    private static string BuildPayload(RecordSaleRequest request, ValidatedSale sale) =>
        JsonSerializer.Serialize(new
        {
            saleDate = request.SaleDate,
            channel = sale.Channel,
            eventId = request.EventId,
            locationId = request.LocationId,
            externalReference = request.ExternalReference?.Trim(),
            contactId = request.ContactId,
            paymentMethod = sale.PaymentMethod?.ToString(),
            lines = request.Lines.Select(line => new
            {
                line.VariantId,
                line.PieceId,
                line.Quantity,
                line.UnitPrice,
                line.LineDiscount,
                line.Tax,
            }),
        });

    private async Task<Result<Guid>> SellAsync(
        RecordSaleRequest request,
        ValidatedSale sale,
        ActorContext actor,
        CancellationToken cancellationToken)
    {
        SaleEventFacts? namedEvent = null;
        EventStatus? statedLocationEventStatus = null;
        if (request.EventId is Guid eventId && eventId != Guid.Empty)
        {
            namedEvent = await _saleStore.GetEventAsync(eventId, cancellationToken).ConfigureAwait(false);
        }
        else if (request.EventId is null && request.LocationId is Guid locationId && locationId != Guid.Empty)
        {
            statedLocationEventStatus = await _saleStore
                .GetEventStatusAtLocationAsync(locationId, cancellationToken)
                .ConfigureAwait(false);
        }

        Result<Guid> source = SaleSourcePolicy.ResolveSourceLocation(
            request.EventId,
            namedEvent,
            request.LocationId,
            statedLocationEventStatus);
        if (source.IsFailure)
        {
            return source;
        }

        var record = new NewSaleRecord
        {
            SaleDate = request.SaleDate,
            Channel = sale.Channel,
            EventId = request.EventId,
            SourceLocationId = source.Value,
            ExternalReference = string.IsNullOrWhiteSpace(request.ExternalReference) ? null : request.ExternalReference.Trim(),
            ContactId = request.ContactId,
            PaymentMethod = sale.PaymentMethod,
            Totals = sale.Totals,
            Lines =
            [
                .. request.Lines.Select((line, index) => new NewSaleLine(
                    line.VariantId,
                    line.PieceId,
                    line.Quantity,
                    sale.Totals.Lines[index].UnitPrice,
                    sale.Totals.Lines[index].LineDiscount)),
            ],
        };

        return await _saleStore.RecordAsync(record, actor, cancellationToken).ConfigureAwait(false);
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

        return Guid.TryParse(text, out Guid saleId)
            ? Result.Success(saleId)
            : Result.Failure<Guid>(
                ErrorCode.Validation,
                "The stored result of the original request cannot be replayed.");
    }

    private sealed record ValidatedSale(string Channel, PaymentMethod? PaymentMethod, SaleTotals Totals);
}
