namespace PenguinPlank.Domain.Production;

/// <summary>Line dispositions the stage-progress use cases read and write.</summary>
public static class LineDispositions
{
    /// <summary>
    /// The line has been divided into sublots. The sublots carry the quantity from then on, so the parent no
    /// longer moves through stages itself while its planned quantity stays unchanged (requirements 4.4, 4.6).
    /// </summary>
    public const string Split = "Split";

    /// <summary>
    /// The line has been dispositioned at batch completion. Its accepted, rework and scrap quantities are
    /// recorded on the line (requirements 5.1, 5.14).
    /// </summary>
    public const string Completed = "Completed";
}
