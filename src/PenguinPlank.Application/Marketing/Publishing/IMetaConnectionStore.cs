using PenguinPlank.Domain.Marketing.Publishing;

namespace PenguinPlank.Application.Marketing.Publishing;

/// <summary>
/// The persistence boundary for the Meta connection. Reads return a ciphertext-free <see cref="MetaConnectionView"/>.
/// Ciphertext is read only through <see cref="GetTokenCiphertextAsync"/>, so a status screen can never receive it.
/// </summary>
public interface IMetaConnectionStore
{
    /// <summary>Reads the current connection.</summary>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The view, or <see langword="null"/> when no connection exists.</returns>
    Task<MetaConnectionView?> GetCurrentAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Stores a connection as the current one and, in the same operation, makes the previous one not current and clears
    /// its token ciphertext. At most one connection is current.
    /// </summary>
    /// <param name="connection">The connection.</param>
    /// <param name="nowUtc">The current instant.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The stored view.</returns>
    Task<MetaConnectionView> SaveCurrentAsync(NewMetaConnection connection, DateTimeOffset nowUtc, CancellationToken cancellationToken);

    /// <summary>Sets the connection state of one platform.</summary>
    /// <param name="connectionId">The connection id.</param>
    /// <param name="platform">The platform.</param>
    /// <param name="state">The new state.</param>
    /// <param name="nowUtc">The current instant.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The write result; <see cref="StoreWriteStatus.NotFound"/> for an unknown or not-current connection.</returns>
    Task<StoreWriteResult> SetStateAsync(Guid connectionId, PublishingPlatform platform, ConnectionState state, DateTimeOffset nowUtc, CancellationToken cancellationToken);

    /// <summary>Records that Meta reported the token invalid, so the expiry policy treats it as such.</summary>
    /// <param name="connectionId">The connection id.</param>
    /// <param name="nowUtc">The current instant.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The write result.</returns>
    Task<StoreWriteResult> RecordTokenInvalidatedAsync(Guid connectionId, DateTimeOffset nowUtc, CancellationToken cancellationToken);

    /// <summary>Stores the Owner confirmations.</summary>
    /// <param name="connectionId">The connection id.</param>
    /// <param name="confirmations">The confirmations.</param>
    /// <param name="nowUtc">The current instant.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The write result.</returns>
    Task<StoreWriteResult> RecordConfirmationsAsync(Guid connectionId, OwnerConfirmations confirmations, DateTimeOffset nowUtc, CancellationToken cancellationToken);

    /// <summary>Reads a stored token ciphertext for a server-side caller that will pass it to <see cref="ITokenVault"/>.</summary>
    /// <param name="connectionId">The connection id.</param>
    /// <param name="kind">Which token.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The ciphertext, or <see langword="null"/> when none is stored.</returns>
    Task<ProtectedToken?> GetTokenCiphertextAsync(Guid connectionId, MetaTokenKind kind, CancellationToken cancellationToken);

    /// <summary>Deletes both token ciphertexts of a connection (disconnect).</summary>
    /// <param name="connectionId">The connection id.</param>
    /// <param name="nowUtc">The current instant.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The write result.</returns>
    Task<StoreWriteResult> ClearTokensAsync(Guid connectionId, DateTimeOffset nowUtc, CancellationToken cancellationToken);
}
