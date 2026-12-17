using PenguinPlank.Domain.Common;

namespace PenguinPlank.Application.Wholesale;

/// <summary>Boundary for reading Willaphant order notification emails from an IMAP mailbox.</summary>
public interface IWillaphantImapClient
{
    /// <summary>Connects to the IMAP server and authenticates.</summary>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>Success or failure with connection error details.</returns>
    Task<Result> ConnectAsync(CancellationToken cancellationToken);

    /// <summary>Gets the current mailbox UIDVALIDITY value for cache invalidation.</summary>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The UIDVALIDITY value, or failure if not connected.</returns>
    Task<Result<long>> GetUidValidityAsync(CancellationToken cancellationToken);

    /// <summary>Fetches UIDs of unread messages matching the Willaphant sender and subject pattern.</summary>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The list of UIDs, or failure if the fetch fails.</returns>
    Task<Result<IReadOnlyList<uint>>> FetchUnreadWillaphantUidsAsync(CancellationToken cancellationToken);

    /// <summary>Fetches the body of a message by UID.</summary>
    /// <param name="uid">The message UID.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The message body (HTML or plain text), or failure if the message is not found.</returns>
    Task<Result<string>> FetchMessageBodyAsync(uint uid, CancellationToken cancellationToken);

    /// <summary>Disconnects from the IMAP server.</summary>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    Task DisconnectAsync(CancellationToken cancellationToken);
}
