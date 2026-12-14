namespace PenguinPlank.Domain.Marketing.Publishing;

/// <summary>Why an approval no longer holds. Stored as the member name; the numeric values are pinned.</summary>
public enum InvalidationTrigger
{
    /// <summary>The caption was edited.</summary>
    CaptionEdited = 0,

    /// <summary>The photo set or a photo checksum changed.</summary>
    PhotosChanged = 1,

    /// <summary>The planned time changed.</summary>
    PlannedDateChanged = 2,

    /// <summary>The channel changed.</summary>
    ChannelChanged = 3,

    /// <summary>The availability state changed.</summary>
    AvailabilityChanged = 4,

    /// <summary>The event name, dates, hours, timezone, venue or address changed.</summary>
    EventDetailsChanged = 5,

    /// <summary>The product name or storefront URL changed.</summary>
    ProductDetailsChanged = 6,

    /// <summary>The workshop stage changed.</summary>
    StageChanged = 7,

    /// <summary>The source no longer exists.</summary>
    SourceMissing = 8,
}
