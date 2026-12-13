namespace PenguinPlank.Web.Api;

/// <summary>A photo or zip ready to save: its bytes, the file name to use and the media type.</summary>
/// <param name="FileName">The server-provided name, or the id with an extension when the server sent none.</param>
/// <param name="Bytes">The bytes.</param>
/// <param name="ContentType">The media type.</param>
public sealed record SocialPhotoDownload(string FileName, byte[] Bytes, string ContentType);

/// <summary>One image to upload to a draft.</summary>
/// <param name="FileName">The file name the browser reports.</param>
/// <param name="ContentType">The image media type.</param>
/// <param name="Content">The file bytes.</param>
public sealed record SocialPhotoUpload(string FileName, string ContentType, byte[] Content);
