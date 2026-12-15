using PenguinPlank.Domain.Common;

namespace PenguinPlank.Application.Marketing.Publishing;

/// <summary>
/// The source of the Meta app credentials. An implementation reads host-protected configuration only; the values are
/// never options bound from committed settings. A missing value is a failure, never an empty secret.
/// </summary>
public interface ISecretSource
{
    /// <summary>Reads the Meta app id.</summary>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The app id, or <see cref="ErrorCode.NotFound"/> when it is not configured.</returns>
    Task<Result<string>> GetAppIdAsync(CancellationToken cancellationToken);

    /// <summary>Reads the Meta app secret.</summary>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The app secret, or <see cref="ErrorCode.NotFound"/> when it is not configured.</returns>
    Task<Result<SecretToken>> GetAppSecretAsync(CancellationToken cancellationToken);
}
