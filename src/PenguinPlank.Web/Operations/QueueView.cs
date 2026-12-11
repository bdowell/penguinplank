namespace PenguinPlank.Web.Operations;

/// <summary>How the Workshop production queue is presented.</summary>
public enum QueueView
{
    /// <summary>The default table of queue lines.</summary>
    Table,

    /// <summary>Stage columns holding cards.</summary>
    Board,
}
