namespace PenguinPlank.Domain.Catalog.Import;

/// <summary>What the import would do with one file record.</summary>
public enum ImportRowOutcome
{
    /// <summary>A new variant, and possibly a new product, would be created.</summary>
    Create = 0,

    /// <summary>A matched record would be updated in its channel-owned fields.</summary>
    Update = 1,

    /// <summary>The record matches an existing variant and nothing differs.</summary>
    Unchanged = 2,

    /// <summary>The record is not imported and is not an error.</summary>
    Skipped = 3,

    /// <summary>The record cannot be imported.</summary>
    Error = 4,
}
