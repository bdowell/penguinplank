namespace PenguinPlank.Web.Api;

/// <summary>A binary response body with the file name and media type the server gave it.</summary>
/// <param name="Bytes">The body.</param>
/// <param name="FileName">The name from <c>Content-Disposition</c>, or <see langword="null"/> when the server named none.</param>
/// <param name="ContentType">The media type, or <see langword="null"/> when the server sent none.</param>
public sealed record DownloadedFile(byte[] Bytes, string? FileName, string? ContentType);
