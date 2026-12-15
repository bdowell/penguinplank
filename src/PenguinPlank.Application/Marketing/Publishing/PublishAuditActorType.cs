namespace PenguinPlank.Application.Marketing.Publishing;

/// <summary>Who caused an audited publishing event.</summary>
public enum PublishAuditActorType
{
    /// <summary>The Owner.</summary>
    Owner = 0,

    /// <summary>A background or system process.</summary>
    System = 1,
}
