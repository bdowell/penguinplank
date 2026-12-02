using PenguinPlank.Contracts.Markets;

namespace PenguinPlank.Web.Markets;

/// <summary>One variant's stock held at an Event location that can be returned.</summary>
/// <param name="VariantId">The variant.</param>
/// <param name="Label">The display label.</param>
/// <param name="Quantity">The quantity still at the Event location.</param>
/// <param name="PieceIds">The serialized pieces that can be returned; empty for a quantity-tracked variant.</param>
public sealed record ReturnRow(Guid VariantId, string Label, int Quantity, IReadOnlyList<Guid> PieceIds)
{
    /// <summary>Gets a value indicating whether the user picks individual pieces for this variant.</summary>
    public bool IsSerialized => PieceIds.Count > 0;
}

/// <summary>Builds a return-stock request from what the user entered. A return always moves stock.</summary>
public static class ReturnLineBuilder
{
    /// <summary>Creates the lines for the entered quantities and selected pieces.</summary>
    /// <param name="rows">The rows shown to the user.</param>
    /// <param name="quantities">The quantity entered for each quantity-tracked variant.</param>
    /// <param name="selectedPieces">The pieces the user selected.</param>
    /// <returns>The request, or <see langword="null"/> when nothing was entered.</returns>
    /// <exception cref="ArgumentNullException">Thrown when an argument is <see langword="null"/>.</exception>
    public static ReturnStockContract? Build(
        IReadOnlyList<ReturnRow> rows,
        IReadOnlyDictionary<Guid, int> quantities,
        IReadOnlySet<Guid> selectedPieces)
    {
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentNullException.ThrowIfNull(quantities);
        ArgumentNullException.ThrowIfNull(selectedPieces);

        var lines = new List<ReturnStockLineContract>();
        foreach (ReturnRow row in rows)
        {
            if (row.IsSerialized)
            {
                lines.AddRange(row.PieceIds
                    .Where(selectedPieces.Contains)
                    .Select(pieceId => new ReturnStockLineContract { VariantId = row.VariantId, PieceId = pieceId, Quantity = 1 }));
            }
            else if (quantities.TryGetValue(row.VariantId, out int quantity) && quantity > 0)
            {
                lines.Add(new ReturnStockLineContract { VariantId = row.VariantId, Quantity = Math.Min(quantity, row.Quantity) });
            }
        }

        return lines.Count == 0 ? null : new ReturnStockContract { Lines = lines };
    }

    /// <summary>Builds the signature that identifies a return command for idempotency-key reuse.</summary>
    /// <param name="request">The request.</param>
    /// <returns>A stable text form of the lines.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="request"/> is <see langword="null"/>.</exception>
    public static string Signature(ReturnStockContract request)
    {
        ArgumentNullException.ThrowIfNull(request);
        IEnumerable<string> parts = (request.Lines ?? [])
            .Select(line => $"{line.VariantId:N}/{line.PieceId:N}/{line.Quantity}")
            .Order(StringComparer.Ordinal);
        return "return:" + string.Join(';', parts);
    }
}
