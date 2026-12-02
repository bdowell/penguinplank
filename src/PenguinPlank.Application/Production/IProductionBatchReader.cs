using PenguinPlank.Application.Common;

namespace PenguinPlank.Application.Production;

/// <summary>
/// Reads production batches and their StageHistory as Application read models. No persistence type crosses this
/// boundary, and no model carries a cost field (requirements 3.9, 4.12, 15.2).
/// </summary>
public interface IProductionBatchReader
{
    /// <summary>Lists batches that match the filters, in a stable order.</summary>
    /// <param name="query">The filter, sort, and paging intent.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The requested page and the total matching count.</returns>
    Task<Page<ProductionBatchView>> ListAsync(ProductionBatchQuery query, CancellationToken cancellationToken);

    /// <summary>Gets one batch with its lines and sublots.</summary>
    /// <param name="batchId">The batch identifier.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The batch, or <see langword="null"/> when none matches.</returns>
    Task<ProductionBatchDetailView?> GetAsync(Guid batchId, CancellationToken cancellationToken);

    /// <summary>Reads the StageHistory of one line or sublot, oldest entry first.</summary>
    /// <param name="batchId">The batch the line must belong to.</param>
    /// <param name="lineId">The line or sublot identifier.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The entries, or <see langword="null"/> when the batch has no such line.</returns>
    Task<IReadOnlyList<StageHistoryEntryView>?> GetStageHistoryAsync(
        Guid batchId,
        Guid lineId,
        CancellationToken cancellationToken);
}
