using PenguinPlank.Web.Api;

namespace PenguinPlank.Web.Catalog.Import;

/// <summary>A validated upload the panel hands to the page: the file content and the options to send.</summary>
/// <param name="Content">The raw CSV bytes, no larger than <see cref="ImportUploadLimits.MaxFileBytes"/>.</param>
/// <param name="Options">The connection and import options.</param>
public sealed record ImportUploadSubmission(ReadOnlyMemory<byte> Content, ImportPreviewUploadOptions Options);
