using System.Globalization;
using PenguinPlank.Contracts.Sales;
using PenguinPlank.Web.Api;
using PenguinPlank.Web.Catalog;

namespace PenguinPlank.Web.Markets;

/// <summary>What the close action offers the current user for an Event's reconciliation.</summary>
/// <param name="CanSubmit">Whether the close button is enabled.</param>
/// <param name="Messages">Plain-language reasons the Event cannot close yet, or guidance.</param>
public sealed record CloseGuidance(bool CanSubmit, IReadOnlyList<string> Messages);

/// <summary>
/// Pure display and command-signature rules for the Event ending count, variance resolution, and close views
/// (requirements 12.2 to 12.9 and 16.4). The server stays authoritative; these rules only explain and pre-check.
/// </summary>
public static class ReconciliationView
{
    /// <summary>Formats a variance with an explicit sign.</summary>
    /// <param name="variance">The variance, or <see langword="null"/> when not counted.</param>
    /// <returns>The text, for example <c>+2</c>, <c>-3</c>, <c>0</c>, or <c>Not counted</c>.</returns>
    public static string FormatVariance(int? variance) => variance switch
    {
        null => "Not counted",
        > 0 => "+" + variance.Value.ToString(CultureInfo.InvariantCulture),
        _ => variance.Value.ToString(CultureInfo.InvariantCulture),
    };

    /// <summary>Describes a line's count and resolution state in words.</summary>
    /// <param name="line">The reconciliation line.</param>
    /// <returns>The state text.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="line"/> is <see langword="null"/>.</exception>
    public static string DescribeState(EventReconciliationLineResponse line)
    {
        ArgumentNullException.ThrowIfNull(line);
        if (line.CountedQuantity is null)
        {
            return "Not counted yet";
        }

        return line.Variance switch
        {
            null or 0 => "Count matches",
            { } variance when line.IsResolved => $"Variance {FormatVariance(variance)} resolved by an Owner",
            { } variance when variance < 0 => $"Missing {-variance}. An Owner must resolve this with a reason",
            { } variance => $"Surplus {variance}. An Owner must resolve this with a reason",
        };
    }

    /// <summary>Determines whether a line shows a nonzero variance that an Owner still has to resolve.</summary>
    /// <param name="line">The reconciliation line.</param>
    /// <returns><see langword="true"/> when the variance is nonzero and unresolved.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="line"/> is <see langword="null"/>.</exception>
    public static bool NeedsResolution(EventReconciliationLineResponse line)
    {
        ArgumentNullException.ThrowIfNull(line);
        return line.Variance is not null and not 0 && !line.IsResolved;
    }

    /// <summary>Determines whether the Event still accepts counts and commands.</summary>
    /// <param name="status">The Event status label.</param>
    /// <returns><see langword="false"/> for a closed or canceled Event.</returns>
    public static bool IsEditable(string? status) => !EventStatusActions.IsFinal(status);

    /// <summary>Parses the text of a count field.</summary>
    /// <param name="text">The entered text.</param>
    /// <returns>The whole-unit count, or <see langword="null"/> when blank, fractional, or negative.</returns>
    public static int? ParseCount(string? text) =>
        int.TryParse(text?.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int count) ? count : null;

    /// <summary>Works out whether the close action is available and what blocks it.</summary>
    /// <param name="reconciliation">The reconciliation.</param>
    /// <param name="isOwner">Whether the session is an Owner.</param>
    /// <returns>The guidance.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="reconciliation"/> is <see langword="null"/>.</exception>
    public static CloseGuidance GetCloseGuidance(EventReconciliationResponse reconciliation, bool isOwner)
    {
        ArgumentNullException.ThrowIfNull(reconciliation);
        var messages = new List<string>();
        string[] uncounted = [.. reconciliation.Lines.Where(l => l.RequiresCount).Select(LabelOf)];
        string[] unresolved = [.. reconciliation.Lines.Where(NeedsResolution).Select(LabelOf)];
        bool hasVariance = reconciliation.Lines.Any(l => l.Variance is not null and not 0);

        if (uncounted.Length > 0)
        {
            messages.Add("Enter an ending count for: " + string.Join(", ", uncounted) + ".");
        }

        if (unresolved.Length > 0)
        {
            messages.Add("Variance unresolved for: " + string.Join(", ", unresolved) + ". "
                + (isOwner ? "Resolve each with a reason before closing." : "An Owner must resolve each with a reason before the event can close."));
        }

        bool staffBlocked = hasVariance && !isOwner;
        if (staffBlocked && unresolved.Length == 0)
        {
            messages.Add("Only an Owner can close an event that has a variance.");
        }

        bool canSubmit = reconciliation.CanClose && !staffBlocked && IsEditable(reconciliation.Status);
        return new CloseGuidance(canSubmit, messages);
    }

    /// <summary>Describes a command failure, naming the reconciliation rules the server enforces.</summary>
    /// <param name="error">The failure.</param>
    /// <returns>A caller-safe message.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="error"/> is <see langword="null"/>.</exception>
    public static string DescribeError(ApiError error)
    {
        ArgumentNullException.ThrowIfNull(error);
        return error.ErrorCode switch
        {
            "VarianceUnresolved" => "The event was not closed. A variance is unresolved or a variant has not been counted. Enter every ending count, and have an Owner resolve each variance with a reason.",
            "EventClosed" => "This event is already closed, so nothing can be changed.",
            _ => CatalogMessages.Describe(error),
        };
    }

    /// <summary>Builds the rows of stock that can be returned from the remaining Event Location stock.</summary>
    /// <param name="reconciliation">The reconciliation.</param>
    /// <returns>The return rows for variants with stock left.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="reconciliation"/> is <see langword="null"/>.</exception>
    public static IReadOnlyList<ReturnRow> ReturnRows(EventReconciliationResponse reconciliation)
    {
        ArgumentNullException.ThrowIfNull(reconciliation);
        return
        [
            .. reconciliation.RemainingStock
                .Where(stock => stock.Quantity > 0)
                .Select(stock => new ReturnRow(stock.VariantId, LabelOf(stock.Label, stock.VariantId), stock.Quantity, stock.PieceIds)),
        ];
    }

    /// <summary>Names a line's variant for display.</summary>
    /// <param name="line">The line.</param>
    /// <returns>The label or a short id.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="line"/> is <see langword="null"/>.</exception>
    public static string LabelOf(EventReconciliationLineResponse line)
    {
        ArgumentNullException.ThrowIfNull(line);
        return LabelOf(line.Label, line.VariantId);
    }

    /// <summary>Names a remaining-stock entry for display.</summary>
    /// <param name="stock">The entry.</param>
    /// <returns>The label or a short id.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="stock"/> is <see langword="null"/>.</exception>
    public static string LabelOf(EventRemainingStockResponse stock)
    {
        ArgumentNullException.ThrowIfNull(stock);
        return LabelOf(stock.Label, stock.VariantId);
    }

    /// <summary>Builds the signature that identifies an ending-count command, so a retry reuses its key.</summary>
    /// <param name="eventId">The Event id.</param>
    /// <param name="variantId">The variant counted.</param>
    /// <param name="countedQuantity">The counted quantity.</param>
    /// <returns>The signature.</returns>
    public static string CountSignature(Guid eventId, Guid variantId, int countedQuantity) =>
        string.Create(CultureInfo.InvariantCulture, $"count:{eventId:N}:{variantId:N}:{countedQuantity}");

    /// <summary>Builds the signature that identifies a variance resolution, so a retry reuses its key.</summary>
    /// <param name="eventId">The Event id.</param>
    /// <param name="request">The resolution request.</param>
    /// <returns>The signature.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="request"/> is <see langword="null"/>.</exception>
    public static string ResolveSignature(Guid eventId, ResolveVarianceContract request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return string.Create(
            CultureInfo.InvariantCulture,
            $"resolve:{eventId:N}:{request.VariantId:N}:{request.PieceId:N}:{request.Reason}");
    }

    /// <summary>Builds the signature that identifies the close command.</summary>
    /// <param name="eventId">The Event id.</param>
    /// <returns>The signature.</returns>
    public static string CloseSignature(Guid eventId) =>
        string.Create(CultureInfo.InvariantCulture, $"close:{eventId:N}");

    private static string LabelOf(string? label, Guid variantId) =>
        string.IsNullOrWhiteSpace(label) ? "Variant " + variantId.ToString("N")[..8] : label;
}
