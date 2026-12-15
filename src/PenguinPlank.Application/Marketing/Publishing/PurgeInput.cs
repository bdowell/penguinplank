using PenguinPlank.Domain.Marketing.Publishing;

namespace PenguinPlank.Application.Marketing.Publishing;

/// <summary>The facts <see cref="PreparedImagePurgePolicy"/> evaluates, read in one consistent snapshot.</summary>
/// <param name="Image">The image facts.</param>
/// <param name="References">Every approval, job, delivery link and active retry that references the image.</param>
public sealed record PurgeInput(PreparedImageFacts Image, IReadOnlyList<ImageReference> References);
