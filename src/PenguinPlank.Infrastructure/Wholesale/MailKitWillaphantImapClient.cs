using MailKit;
using MailKit.Net.Imap;
using MailKit.Search;
using Microsoft.Extensions.Logging;
using PenguinPlank.Application.Wholesale;

namespace PenguinPlank.Infrastructure.Wholesale;

/// <summary>
/// Production MailKit-based IMAP client for reading Willaphant order notification emails.
/// Implements read-only IMAP access with UIDVALIDITY change detection (Requirements 1.1-1.5, 7.1-7.5).
/// </summary>
public sealed class MailKitWillaphantImapClient : IWillaphantImapClient
{
    private readonly WillaphantImapOptions _options;
    private readonly ILogger<MailKitWillaphantImapClient> _logger;
    private ImapClient? _client;
    private bool _disposed;

    public MailKitWillaphantImapClient(
        WillaphantImapOptions options,
        ILogger<MailKitWillaphantImapClient> logger)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public async Task ConnectAsync(CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (_client != null)
        {
            _logger.LogWarning("Client already connected. Disconnecting and reconnecting.");
            await DisconnectAsync(cancellationToken).ConfigureAwait(false);
        }

        try
        {
            _logger.LogInformation(
                "Connecting to IMAP server {Server}:{Port} with username {Username}",
                _options.ImapServer,
                _options.Port,
                _options.Username);

            _client = new ImapClient();

            // Connect with SSL/TLS
            await _client.ConnectAsync(
                _options.ImapServer,
                _options.Port,
                useSsl: true,
                cancellationToken).ConfigureAwait(false);

            // Authenticate - never log credentials (Requirement 12.6)
            await _client.AuthenticateAsync(
                _options.Username,
                _options.Password,
                cancellationToken).ConfigureAwait(false);

            _logger.LogInformation("Successfully authenticated to IMAP server");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to connect to IMAP server {Server}:{Port}", _options.ImapServer, _options.Port);
            _client?.Dispose();
            _client = null;
            throw new InvalidOperationException(
                $"IMAP connection failed: {ex.Message}. Check server address, port, and credentials.",
                ex);
        }
    }

    public async Task<uint> GetUidValidityAsync(CancellationToken cancellationToken)
    {
        ThrowIfNotConnected();

        IMailFolder folder = await OpenFolderAsync(cancellationToken).ConfigureAwait(false);
        
        // UIDVALIDITY changes when the folder is recreated or messages are renumbered (Requirement 1.1, 7.4)
        return folder.UidValidity;
    }

    public async Task<IReadOnlyList<uint>> FetchUnreadWillaphantUidsAsync(CancellationToken cancellationToken)
    {
        ThrowIfNotConnected();

        IMailFolder folder = await OpenFolderAsync(cancellationToken).ConfigureAwait(false);

        // Build search query for unread messages from Willaphant
        var query = SearchQuery.NotSeen;

        // Apply sender filter if configured (Requirement 1.3)
        if (!string.IsNullOrWhiteSpace(_options.SenderFilter))
        {
            query = query.And(SearchQuery.FromContains(_options.SenderFilter));
        }

        // Apply subject filter if configured (Requirement 1.3)
        if (!string.IsNullOrWhiteSpace(_options.SubjectPattern))
        {
            query = query.And(SearchQuery.SubjectContains(_options.SubjectPattern));
        }

        // Search returns UIDs for current UIDVALIDITY (Requirement 1.1)
        IList<UniqueId> uids = await folder.SearchAsync(query, cancellationToken).ConfigureAwait(false);

        _logger.LogInformation(
            "Found {Count} unread Willaphant messages (UIDVALIDITY: {UidValidity})",
            uids.Count,
            folder.UidValidity);

        return uids.Select(uid => uid.Id).ToList();
    }

    public async Task<string> FetchMessageBodyAsync(uint messageUid, CancellationToken cancellationToken)
    {
        ThrowIfNotConnected();

        IMailFolder folder = await OpenFolderAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            var uid = new UniqueId(messageUid);
            
            // Fetch body (HTML or text) - read-only access (Requirement 1.2)
            var message = await folder.GetMessageAsync(uid, cancellationToken).ConfigureAwait(false);

            // Prefer HTML body, fallback to text body
            string body = message.HtmlBody ?? message.TextBody ?? string.Empty;

            _logger.LogDebug("Fetched message body for UID {MessageUid} (length: {Length})", messageUid, body.Length);

            return body;
        }
        catch (MessageNotFoundException ex)
        {
            _logger.LogWarning("Message UID {MessageUid} not found (may have been deleted)", messageUid);
            throw new InvalidOperationException($"Message UID {messageUid} not found in mailbox.", ex);
        }
    }

    public async Task DisconnectAsync(CancellationToken cancellationToken)
    {
        if (_client == null)
        {
            return;
        }

        try
        {
            if (_client.IsConnected)
            {
                await _client.DisconnectAsync(quit: true, cancellationToken).ConfigureAwait(false);
                _logger.LogInformation("Disconnected from IMAP server");
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Error during IMAP disconnect (non-fatal)");
        }
        finally
        {
            _client.Dispose();
            _client = null;
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _client?.Dispose();
        _disposed = true;
    }

    private async Task<IMailFolder> OpenFolderAsync(CancellationToken cancellationToken)
    {
        ThrowIfNotConnected();

        // Open folder in read-only mode (Requirement 1.2)
        IMailFolder folder = _client!.GetFolder(_options.Folder);
        
        if (!folder.IsOpen || folder.Access != FolderAccess.ReadOnly)
        {
            await folder.OpenAsync(FolderAccess.ReadOnly, cancellationToken).ConfigureAwait(false);
            
            _logger.LogDebug(
                "Opened folder '{Folder}' in read-only mode (UIDVALIDITY: {UidValidity})",
                _options.Folder,
                folder.UidValidity);
        }

        return folder;
    }

    private void ThrowIfNotConnected()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        
        if (_client == null || !_client.IsConnected || !_client.IsAuthenticated)
        {
            throw new InvalidOperationException("IMAP client is not connected. Call ConnectAsync first.");
        }
    }
}

