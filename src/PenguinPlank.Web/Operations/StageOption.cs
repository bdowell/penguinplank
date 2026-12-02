namespace PenguinPlank.Web.Operations;

/// <summary>A workflow stage the Owner can correct a line to.</summary>
/// <param name="StageId">The stage id.</param>
/// <param name="Name">The stage name.</param>
public sealed record StageOption(Guid StageId, string Name);
