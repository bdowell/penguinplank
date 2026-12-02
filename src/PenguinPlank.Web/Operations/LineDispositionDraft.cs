using System.Globalization;
using PenguinPlank.Contracts.Production;

namespace PenguinPlank.Web.Operations;

/// <summary>The quality disposition a user is entering for one batch line at completion.</summary>
/// <remarks>Quantities are held as typed text so a half-typed value is never lost; blank counts as zero.</remarks>
public sealed class LineDispositionDraft
{
    /// <summary>Initializes the draft.</summary>
    /// <param name="line">The line being completed.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="line"/> is <see langword="null"/>.</exception>
    public LineDispositionDraft(BoardLine line)
    {
        ArgumentNullException.ThrowIfNull(line);
        LineId = line.LineId;
        Label = line.VariantLabel;
        Quantity = line.Quantity;
    }

    /// <summary>Gets the line id.</summary>
    public Guid LineId { get; }

    /// <summary>Gets the variant label.</summary>
    public string Label { get; }

    /// <summary>Gets the number of units that need a disposition.</summary>
    public int Quantity { get; }

    /// <summary>Gets or sets the accepted count text.</summary>
    public string? Accepted { get; set; }

    /// <summary>Gets or sets the rework count text.</summary>
    public string? Rework { get; set; }

    /// <summary>Gets or sets the scrap count text.</summary>
    public string? Scrap { get; set; }

    /// <summary>Gets or sets the stage rework units return to.</summary>
    public Guid? ReworkStageId { get; set; }

    /// <summary>Gets or sets the scrap reason.</summary>
    public string? ScrapReason { get; set; }

    /// <summary>Checks the draft and builds the contract.</summary>
    /// <param name="contract">The contract when there are no problems.</param>
    /// <returns>The problems to show; empty when valid.</returns>
    public IReadOnlyList<string> Validate(out LineDispositionContract? contract)
    {
        contract = null;
        var problems = new List<string>();
        int? accepted = ReadCount(Accepted, "accepted", problems);
        int? rework = ReadCount(Rework, "rework", problems);
        int? scrap = ReadCount(Scrap, "scrap", problems);
        if (problems.Count > 0 || accepted is null || rework is null || scrap is null)
        {
            return problems;
        }

        long total = (long)accepted + rework.Value + scrap.Value;
        if (total != Quantity)
        {
            problems.Add(string.Create(CultureInfo.InvariantCulture, $"{Label}: accepted, rework, and scrap add up to {total}, but the line has {Quantity} units."));
        }

        if (rework > 0 && ReworkStageId is null)
        {
            problems.Add($"{Label}: choose the stage the rework units return to.");
        }

        if (scrap > 0 && string.IsNullOrWhiteSpace(ScrapReason))
        {
            problems.Add($"{Label}: enter a reason for the scrapped units.");
        }

        if (problems.Count > 0)
        {
            return problems;
        }

        contract = new LineDispositionContract
        {
            LineId = LineId,
            Accepted = accepted,
            Rework = rework,
            Scrap = scrap,
            ReworkStageId = rework > 0 ? ReworkStageId : null,
            ScrapReason = scrap > 0 ? ScrapReason?.Trim() : null,
        };
        return problems;
    }

    private int? ReadCount(string? text, string name, List<string> problems)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return 0;
        }

        if (int.TryParse(text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int value))
        {
            return value;
        }

        problems.Add($"{Label}: the {name} count must be a whole number, zero or more.");
        return null;
    }
}
