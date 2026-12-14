namespace PenguinPlank.Domain.Marketing.Publishing;

/// <summary>A violated image limit with an Owner-readable message.</summary>
/// <param name="Limit">The violated limit.</param>
/// <param name="Message">A message that names the limit and the offending value.</param>
public sealed record ImageViolation(ImageLimit Limit, string Message);
