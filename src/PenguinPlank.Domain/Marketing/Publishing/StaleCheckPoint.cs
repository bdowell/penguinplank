namespace PenguinPlank.Domain.Marketing.Publishing;

/// <summary>Where in the publishing flow a staleness check runs.</summary>
public enum StaleCheckPoint
{
    /// <summary>Before an Instagram media container is created. Only the expiry rules apply.</summary>
    ContainerCreation = 0,

    /// <summary>Immediately before a publishing call. Expiry and not-yet-valid rules apply.</summary>
    PublishCall = 1,
}
