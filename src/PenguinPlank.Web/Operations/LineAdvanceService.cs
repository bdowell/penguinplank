using PenguinPlank.Contracts.Production;
using PenguinPlank.Web.Api;

namespace PenguinPlank.Web.Operations;

/// <summary>Advances a line through the production API.</summary>
/// <param name="productionApi">The production API client.</param>
public sealed class LineAdvanceService(IProductionApiClient productionApi) : ILineAdvanceService
{
    private readonly IProductionApiClient _productionApi = productionApi ?? throw new ArgumentNullException(nameof(productionApi));

    /// <inheritdoc />
    public async Task<AdvanceOutcome> AdvanceAsync(AdvanceRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        BoardLine line = request.Line;
        if (line.NextStageId is null)
        {
            return new AdvanceOutcome(null, AdvanceFailure.Rejected, null);
        }

        var contract = new StageTransitionContract
        {
            TargetStageId = line.NextStageId,
            Note = Clean(request.Note),
            WaitOverrideReason = Clean(request.OverrideReason),
        };
        ApiResult<LineProgressResponse> result = await _productionApi.TransitionLineAsync(
            line.BatchId, line.LineId, contract, line.ETag, request.IdempotencyKey, cancellationToken);
        if (result.Error is null)
        {
            return new AdvanceOutcome(result.Value, AdvanceFailure.None, null);
        }

        AdvanceFailure failure = result.Error.IsStaleVersion
            ? AdvanceFailure.Stale
            : result.Error.IsConnectivityLoss ? AdvanceFailure.Connectivity : AdvanceFailure.Rejected;
        return new AdvanceOutcome(null, failure, result.Error);
    }

    private static string? Clean(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();
}
