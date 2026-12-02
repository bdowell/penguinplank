namespace PenguinPlank.Domain.Production;

/// <summary>The quality outcome for completed production quantity.</summary>
public enum QualityDisposition
{
    Accepted = 0,
    Rework = 1,
    Scrap = 2,
}

