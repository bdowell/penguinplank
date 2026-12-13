using PenguinPlank.Application.Media;
using PenguinPlank.Domain.Marketing;

namespace PenguinPlank.Application.Marketing;

/// <summary>The inputs that choose what a draft is made from. Used to preview and to create.</summary>
/// <param name="SourceType">The kind of source.</param>
/// <param name="SourceId">The source record's id.</param>
/// <param name="VariantId">The chosen variant. Required for a Product source with the Product Restock template; ignored otherwise.</param>
/// <param name="Template">The caption template.</param>
public sealed record CreateSocialDraftRequest(
    SocialSourceType SourceType,
    Guid SourceId,
    Guid? VariantId,
    SocialTemplate Template);

/// <summary>The editable values of a draft: both captions and the target date, nothing else.</summary>
/// <param name="FacebookCaption">The Facebook caption.</param>
/// <param name="InstagramCaption">The Instagram caption.</param>
/// <param name="TargetDate">The target date, or <see langword="null"/>.</param>
public sealed record UpdateSocialDraftRequest(
    string FacebookCaption,
    string InstagramCaption,
    DateOnly? TargetDate);

/// <summary>A caller-safe notice about a draft. Never rewrites a caption.</summary>
/// <param name="Code">
/// A stable code: a <see cref="SocialWarningCode"/> name, or <see cref="SocialDraftService.SpotlightWarningCode"/>
/// when a restock draft uses spotlight wording.
/// </param>
/// <param name="Message">The message to show.</param>
public sealed record SocialDraftWarning(string Code, string Message);

/// <summary>What a create would produce. Nothing is stored.</summary>
/// <param name="FacebookCaption">The Facebook caption.</param>
/// <param name="InstagramCaption">The Instagram caption.</param>
/// <param name="Availability">The availability of the chosen variant, or <see langword="null"/> when the template does not use it.</param>
/// <param name="Warnings">Notices, including why spotlight wording was used.</param>
public sealed record SocialDraftPreview(
    string FacebookCaption,
    string InstagramCaption,
    AvailabilityState? Availability,
    IReadOnlyList<SocialDraftWarning> Warnings);

/// <summary>A draft with its photos and current warnings.</summary>
/// <param name="Draft">The draft row, including its row version for the ETag.</param>
/// <param name="Photos">The photos in order.</param>
/// <param name="Warnings">Differences between the saved snapshot and the current facts.</param>
/// <param name="SourceExists"><see langword="false"/> when the source no longer exists.</param>
public sealed record SocialDraftDetails(
    SocialDraft Draft,
    IReadOnlyList<SocialDraftPhoto> Photos,
    IReadOnlyList<SocialDraftWarning> Warnings,
    bool SourceExists);

/// <summary>An opened draft photo with its ordered download name. The caller disposes it.</summary>
public sealed class SocialPhotoFile : IDisposable
{
    /// <summary>Initializes the file.</summary>
    /// <param name="content">The opened bytes.</param>
    /// <param name="fileName">The ordered download name, for example <c>01-cherry-cutting-board.jpg</c>.</param>
    /// <param name="position">The 1-based position in the draft.</param>
    public SocialPhotoFile(MediaContent content, string fileName, int position)
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
        Content = content;
        FileName = fileName;
        Position = position;
    }

    /// <summary>The opened bytes, content type and size.</summary>
    public MediaContent Content { get; }

    /// <summary>The ordered download name. Never the client's file name.</summary>
    public string FileName { get; }

    /// <summary>The 1-based position in the draft.</summary>
    public int Position { get; }

    /// <inheritdoc />
    public void Dispose() => Content.Dispose();
}
