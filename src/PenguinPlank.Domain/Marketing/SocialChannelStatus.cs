namespace PenguinPlank.Domain.Marketing;

/// <summary>The status of a post on one channel, recorded by hand. Stored as the member name.</summary>
public enum SocialChannelStatus
{
    /// <summary>Not yet scheduled or posted.</summary>
    Draft = 0,

    /// <summary>Scheduled in Meta Business Suite.</summary>
    Scheduled = 1,

    /// <summary>Live on the channel.</summary>
    Published = 2,
}
