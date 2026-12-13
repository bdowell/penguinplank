using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Marketing;

namespace PenguinPlank.Application.Marketing;

/// <summary>
/// What a source reader returns: the allowlisted public facts and the few non-fact values a draft needs.
/// </summary>
/// <param name="Facts">The public facts. The reader never sets <see cref="SocialPublicFacts.Availability"/>; the service does.</param>
/// <param name="SourceLabel">The public label of the source (for example the event name or product name).</param>
/// <param name="DefaultTargetDate">The default target date: the event's local start date for an event, otherwise <see langword="null"/>.</param>
/// <param name="VariantId">The variant to evaluate for availability: the batch's variant, the chosen or only variant, or <see langword="null"/>.</param>
public sealed record SocialSourceInfo(
    SocialPublicFacts Facts,
    string SourceLabel,
    DateOnly? DefaultTargetDate,
    Guid? VariantId);

/// <summary>Reads the public facts of an event, product, variant or workshop batch.</summary>
public interface ISocialSourceReader
{
    /// <summary>Reads one source through explicit projections of allowlisted values only.</summary>
    /// <param name="sourceType">The kind of source.</param>
    /// <param name="sourceId">The source record's identifier.</param>
    /// <param name="variantId">
    /// The variant chosen by the caller. Only meaningful for a Product source: when supplied, the reader fails with
    /// <see cref="ErrorCode.Validation"/> if the variant is not an active variant of that product.
    /// </param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The source info, or <see cref="ErrorCode.NotFound"/> when the source does not exist.</returns>
    Task<Result<SocialSourceInfo>> ReadAsync(
        SocialSourceType sourceType,
        Guid sourceId,
        Guid? variantId,
        CancellationToken cancellationToken);
}
