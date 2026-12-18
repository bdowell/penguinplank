using MailKit;
using MailKit.Net.Imap;
using MailKit.Search;
using Microsoft.Extensions.Logging;
using PenguinPlank.Application.Wholesale;
using PenguinPlank.Domain.Common;

namespace PenguinPlank.Infrastructure.Wholesale;

/// <summary>
/// Production MailKit-based IMAP client for reading Willaphant order notification emails.
/// Implements read-only IMAP access with UIDVALIDITY change detection (Requirements 1.1-1.5, 7.1-7.5).
/// </summary>
public sealed partial class MailKitWillaphantImapClient : IWillaphantImapClient, IDisposable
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

    public async Task<Result> ConnectAsync(CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (_client != null)
        {
            LogClientAlreadyConnected();
            await DisconnectAsync(cancellationToken).ConfigureAwait(false);
        }

        try
        {
            LogConnecting(_options.ImapServer!, _options.ImapPort, _options.ImapUsername!);

            _client = new ImapClient();

            // Connect with SSL/TLS
            await _client.ConnectAsync(
                _options.ImapServer!,
                _options.ImapPort,
                useSsl: true,
                cancellationToken).ConfigureAwait(false);

            // Authenticate - never log credentials (Requirement 12.6)
            await _client.AuthenticateAsync(
                _options.ImapUsername!,
                _options.ImapPassword!,
                cancellationToken).ConfigureAwait(false);

            LogAuthenticationSucceeded();
            return Result.Success();
        }
        catch (Exception ex)
        {
            LogConnectionFailed(ex, _options.ImapServer!, _options.ImapPort);
            _client?.Dispose();
            _client = null;
            return Result.Failure(
                ErrorCode.NotFound,
                $"IMAP connection failed: {ex.Message}. Check server address, port, and credentials.");
        }
    }

    public async Task<Result<long>> GetUidValidityAsync(CancellationToken cancellationToken)
    {
        var checkResult = CheckConnection();
        if (checkResult.IsFailure)
        {
            return Result.Failure<long>(checkResult.Error.Code, checkResult.Error.Message);
        }

        try
        {
            IMailFolder folder = await OpenFolderAsync(cancellationToken).ConfigureAwait(false);
            
            // UIDVALIDITY changes when the folder is recreated or messages are renumbered (Requirement 1.1, 7.4)
            return Result.Success((long)folder.UidValidity);
        }
        catch (Exception ex)
        {
            LogGetUidValidityFailed(ex);
            return Result.Failure<long>(ErrorCode.NotFound, $"Failed to get UIDVALIDITY: {ex.Message}");
        }
    }

    public async Task<Result<IReadOnlyList<uint>>> FetchUnreadWillaphantUidsAsync(CancellationToken cancellationToken)
    {
        var checkResult = CheckConnection();
        if (checkResult.IsFailure)
        {
            return Result.Failure<IReadOnlyList<uint>>(checkResult.Error.Code, checkResult.Error.Message);
        }

        try
        {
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

            LogFoundUnreadMessages(uids.Count, folder.UidValidity);

            IReadOnlyList<uint> result = uids.Select(uid => uid.Id).ToList();
            return Result.Success(result);
        }
        catch (Exception ex)
        {
            LogFetchUidsFailed(ex);
            return Result.Failure<IReadOnlyList<uint>>(ErrorCode.NotFound, $"Failed to fetch UIDs: {ex.Message}");
        }
    }

    public async Task<Result<string>> FetchMessageBodyAsync(uint uid, CancellationToken cancellationToken)
    {
        var checkResult = CheckConnection();
        if (checkResult.IsFailure)
        {
            return Result.Failure<string>(checkResult.Error.Code, checkResult.Error.Message);
        }

        try
        {
            IMailFolder folder = await OpenFolderAsync(cancellationToken).ConfigureAwait(false);
            var uniqueId = new UniqueId(uid);
            
            // Fetch body (HTML or text) - read-only access (Requirement 1.2)
            var message = await folder.GetMessageAsync(uniqueId, cancellationToken).ConfigureAwait(false);

            // Prefer HTML body, fallback to text body
            string body = message.HtmlBody ?? message.TextBody ?? string.Empty;

            LogFetchedMessageBody(uid, body.Length);

            return Result.Success(body);
        }
        catch (MessageNotFoundException)
        {
            LogMessageNotFound(uid);
            return Result.Failure<string>(ErrorCode.NotFound, $"Message UID {uid} not found in mailbox.");
        }
        catch (Exception ex)
        {
            LogFetchMessageFailed(ex, uid);
            return Result.Failure<string>(ErrorCode.NotFound, $"Failed to fetch message: {ex.Message}");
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
                LogDisconnected();
            }
        }
        catch (Exception ex)
        {
            LogDisconnectError(ex);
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

    private Result CheckConnection()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        
        if (_client == null || !_client.IsConnected || !_client.IsAuthenticated)
        {
            return Result.Failure(ErrorCode.NotFound, "IMAP client is not connected. Call ConnectAsync first.");
        }

        return Result.Success();
    }

    private async Task<IMailFolder> OpenFolderAsync(CancellationToken cancellationToken)
    {
        // Open folder in read-only mode (Requirement 1.2)
        IMailFolder folder = _client!.GetFolder(_options.ImapFolder, CancellationToken.None);
        
        if (!folder.IsOpen || folder.Access != FolderAccess.ReadOnly)
        {
            await folder.OpenAsync(FolderAccess.ReadOnly, cancellationToken).ConfigureAwait(false);
            
            LogOpenedFolder(_options.ImapFolder, folder.UidValidity);
        }

        return folder;
    }

    // LoggerMessage delegates
    [LoggerMessage(Level = LogLevel.Warning, Message = "Client already connected. Disconnecting and reconnecting.")]
    private partial void LogClientAlreadyConnected();

    [LoggerMessage(Level = LogLevel.Information, Message = "Connecting to IMAP server {Server}:{Port} with username {Username}")]
    private partial void LogConnecting(string server, int port, string username);

    [LoggerMessage(Level = LogLevel.Information, Message = "Successfully authenticated to IMAP server")]
    private partial void LogAuthenticationSucceeded();

    [LoggerMessage(Level = LogLevel.Error, Message = "Failed to connect to IMAP server {Server}:{Port}")]
    private partial void LogConnectionFailed(Exception exception, string server, int port);

    [LoggerMessage(Level = LogLevel.Error, Message = "Failed to get UIDVALIDITY")]
    private partial void LogGetUidValidityFailed(Exception exception);

    [LoggerMessage(Level = LogLevel.Information, Message = "Found {Count} unread Willaphant messages (UIDVALIDITY: {UidValidity})")]
    private partial void LogFoundUnreadMessages(int count, uint uidValidity);

    [LoggerMessage(Level = LogLevel.Error, Message = "Failed to fetch unread Willaphant UIDs")]
    private partial void LogFetchUidsFailed(Exception exception);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Fetched message body for UID {MessageUid} (length: {Length})")]
    private partial void LogFetchedMessageBody(uint messageUid, int length);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Message UID {MessageUid} not found (may have been deleted)")]
    private partial void LogMessageNotFound(uint messageUid);

    [LoggerMessage(Level = LogLevel.Error, Message = "Failed to fetch message UID {MessageUid}")]
    private partial void LogFetchMessageFailed(Exception exception, uint messageUid);

    [LoggerMessage(Level = LogLevel.Information, Message = "Disconnected from IMAP server")]
    private partial void LogDisconnected();

    [LoggerMessage(Level = LogLevel.Warning, Message = "Error during IMAP disconnect (non-fatal)")]
    private partial void LogDisconnectError(Exception exception);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Opened folder '{Folder}' in read-only mode (UIDVALIDITY: {UidValidity})")]
    private partial void LogOpenedFolder(string folder, uint uidValidity);
}
