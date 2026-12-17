using PenguinPlank.Application.Wholesale;
using PenguinPlank.Domain.Common;

namespace PenguinPlank.Infrastructure.Wholesale;

/// <summary>
/// Fake IMAP client for testing that returns a fixed redacted sample email.
/// Used for vertical slice verification before implementing real MailKit client.
/// </summary>
public sealed class FakeWillaphantImapClient : IWillaphantImapClient
{
    private const long FakeUidValidity = 1234567890L;
    private const uint FakeSampleUid = 100;
    private static readonly string s_redactedSamplePath = Path.Combine("tests", "TestData", "willaphant-order-sample.html");
    
    private bool _connected;
    private readonly HashSet<uint> _deliveredUids = new();

    /// <inheritdoc />
    public Task<Result> ConnectAsync(CancellationToken cancellationToken)
    {
        _connected = true;
        return Task.FromResult(Result.Success());
    }

    /// <inheritdoc />
    public Task<Result<long>> GetUidValidityAsync(CancellationToken cancellationToken)
    {
        if (!_connected)
        {
            return Task.FromResult(Result.Failure<long>(ErrorCode.Validation, "Not connected to IMAP server."));
        }

        return Task.FromResult(Result.Success(FakeUidValidity));
    }

    /// <inheritdoc />
    public Task<Result<IReadOnlyList<uint>>> FetchUnreadWillaphantUidsAsync(CancellationToken cancellationToken)
    {
        if (!_connected)
        {
            return Task.FromResult(Result.Failure<IReadOnlyList<uint>>(ErrorCode.Validation, "Not connected to IMAP server."));
        }

        // Only return the fake UID if it hasn't been delivered yet (simulates unread messages)
        List<uint> uids = _deliveredUids.Contains(FakeSampleUid) 
            ? new List<uint>() 
            : new List<uint> { FakeSampleUid };

        return Task.FromResult(Result.Success<IReadOnlyList<uint>>(uids));
    }

    /// <inheritdoc />
    public async Task<Result<string>> FetchMessageBodyAsync(uint uid, CancellationToken cancellationToken)
    {
        if (!_connected)
        {
            return Result.Failure<string>(ErrorCode.Validation, "Not connected to IMAP server.");
        }

        if (uid != FakeSampleUid)
        {
            return Result.Failure<string>(ErrorCode.NotFound, $"Message UID {uid} not found.");
        }

        // Mark as delivered so subsequent polls don't return it again
        _deliveredUids.Add(uid);

        // Read the redacted sample from the test data directory
        string projectRoot = FindProjectRoot();
        string samplePath = Path.Combine(projectRoot, s_redactedSamplePath);

        if (!File.Exists(samplePath))
        {
            return Result.Failure<string>(
                ErrorCode.NotFound,
                $"Redacted sample not found at: {samplePath}");
        }

        try
        {
            string body = await File.ReadAllTextAsync(samplePath, cancellationToken).ConfigureAwait(false);
            return Result.Success(body);
        }
        catch (Exception ex)
        {
            return Result.Failure<string>(
                ErrorCode.Validation,
                $"Failed to read redacted sample: {ex.Message}");
        }
    }

    /// <inheritdoc />
    public Task DisconnectAsync(CancellationToken cancellationToken)
    {
        _connected = false;
        return Task.CompletedTask;
    }

    private static string FindProjectRoot()
    {
        string? directory = AppContext.BaseDirectory;
        
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory, "PenguinPlank.sln")))
            {
                return directory;
            }
            
            directory = Directory.GetParent(directory)?.FullName;
        }

        // Fallback: assume we're in the bin directory and go up
        return Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
    }
}
