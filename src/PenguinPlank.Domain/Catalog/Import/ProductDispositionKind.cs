namespace PenguinPlank.Domain.Catalog.Import;

/// <summary>How a plan row relates to its product.</summary>
public enum ProductDispositionKind
{
    /// <summary>The row has no product action (skipped, error, or unchanged rows).</summary>
    NotApplicable = 0,

    /// <summary>A new product would be created for the row's Handle.</summary>
    CreateNew = 1,

    /// <summary>The row's variant would be created under an existing product.</summary>
    UseExisting = 2,
}
