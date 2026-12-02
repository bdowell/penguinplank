using PenguinPlank.Web.Api;
using PenguinPlank.Web.Catalog;

namespace PenguinPlank.Web.Markets;

/// <summary>The state of the most recent Event command.</summary>
public enum MarketCommandStatus
{
    /// <summary>No command has run, or the last outcome was cleared.</summary>
    Idle,

    /// <summary>A command is waiting for the API.</summary>
    Running,

    /// <summary>The API confirmed the last command.</summary>
    Succeeded,

    /// <summary>The API refused the last command; nothing changed.</summary>
    Rejected,

    /// <summary>The record changed after it was loaded (412); the user must reload.</summary>
    StaleVersion,

    /// <summary>The API could not be reached or failed; the outcome is unknown and nothing is queued.</summary>
    Unsaved,
}

/// <summary>
/// Runs one Event command at a time and keeps its idempotency key for an explicit retry
/// (requirements 16.5, 16.8). A command is never queued.
/// </summary>
/// <remarks>
/// A command is identified by a caller-built signature that names the operation and its inputs. After a
/// connectivity or server failure the key is held, and a resubmit with the same signature reuses it. Any
/// other command, or any answer from the server that proves the command was not applied, drops the key.
/// </remarks>
public sealed class MarketCommandSession
{
    private readonly CommandKeyTracker _keys;

    /// <summary>Initializes a new instance of the <see cref="MarketCommandSession"/> class.</summary>
    /// <param name="keyGenerator">Supplies idempotency keys.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="keyGenerator"/> is <see langword="null"/>.</exception>
    public MarketCommandSession(IIdempotencyKeyGenerator keyGenerator)
    {
        ArgumentNullException.ThrowIfNull(keyGenerator);
        _keys = new CommandKeyTracker(keyGenerator);
    }

    /// <summary>Gets the status of the latest command.</summary>
    public MarketCommandStatus Status { get; private set; }

    /// <summary>Gets the failure of the latest command, or <see langword="null"/>.</summary>
    public ApiError? Error { get; private set; }

    /// <summary>Gets a value indicating whether a command is running.</summary>
    public bool IsBusy => Status == MarketCommandStatus.Running;

    /// <summary>Gets the key a retry of the same command would reuse, or <see langword="null"/> when none is held.</summary>
    public string? PendingIdempotencyKey => _keys.PendingKey;

    /// <summary>Gets the text describing a failed command, or <see langword="null"/>.</summary>
    public string? ErrorMessage => Error is null ? null : CatalogMessages.Describe(Error);

    /// <summary>Clears the last outcome, for example after the user reloads the record.</summary>
    public void Clear()
    {
        if (Status != MarketCommandStatus.Running)
        {
            Status = MarketCommandStatus.Idle;
            Error = null;
        }
    }

    /// <summary>Runs a command that returns a body.</summary>
    /// <typeparam name="T">The response type.</typeparam>
    /// <param name="signature">Names the operation and its inputs; equal signatures are the same command.</param>
    /// <param name="send">Sends the command with the idempotency key.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The API result, or <see langword="null"/> when another command is still running.</returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="signature"/> is blank.</exception>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="send"/> is <see langword="null"/>.</exception>
    public async Task<ApiResult<T>?> RunAsync<T>(
        string signature,
        Func<string, CancellationToken, Task<ApiResult<T>>> send,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(send);
        ApiResult<T>? captured = null;
        bool ran = await RunCoreAsync(
            signature,
            async (key, token) =>
            {
                captured = await send(key, token).ConfigureAwait(false);
                return captured.Error;
            },
            cancellationToken).ConfigureAwait(false);
        return ran ? captured : null;
    }

    /// <summary>Runs a command that returns no body.</summary>
    /// <param name="signature">Names the operation and its inputs; equal signatures are the same command.</param>
    /// <param name="send">Sends the command with the idempotency key.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns><see langword="true"/> when the API confirmed the command.</returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="signature"/> is blank.</exception>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="send"/> is <see langword="null"/>.</exception>
    public async Task<bool> RunAsync(
        string signature,
        Func<string, CancellationToken, Task<ApiResult>> send,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(send);
        bool ran = await RunCoreAsync(
            signature,
            async (key, token) => (await send(key, token).ConfigureAwait(false)).Error,
            cancellationToken).ConfigureAwait(false);
        return ran && Status == MarketCommandStatus.Succeeded;
    }

    private async Task<bool> RunCoreAsync(
        string signature,
        Func<string, CancellationToken, Task<ApiError?>> send,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(signature);
        if (IsBusy)
        {
            return false;
        }

        string key = _keys.KeyFor(signature);

        Status = MarketCommandStatus.Running;
        Error = null;

        ApiError? error;
        try
        {
            error = await send(key, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // The outcome is unknown, so keep the key for an explicit retry.
            Status = MarketCommandStatus.Unsaved;
            throw;
        }

        if (error is null)
        {
            _keys.Record(null);
            Status = MarketCommandStatus.Succeeded;
            return true;
        }

        Error = error;
        Status = error.Kind switch
        {
            ApiErrorKind.StaleVersion => MarketCommandStatus.StaleVersion,
            ApiErrorKind.Connectivity or ApiErrorKind.Server => MarketCommandStatus.Unsaved,
            _ => MarketCommandStatus.Rejected,
        };

        // After an unknown outcome the command may have been applied, so the tracker keeps its key.
        _keys.Record(error);
        return true;
    }
}
