using PenguinPlank.Application.Marketing.Publishing;
using PenguinPlank.Domain.Common;

namespace UnitTests.Marketing.Publishing.Fakes;

/// <summary>A fake <see cref="ISecretSource"/> returning fabricated values, or nothing when not configured.</summary>
public sealed class FakeSecretSource : ISecretSource
{
    private readonly string? _appId;
    private readonly string? _appSecret;

    /// <summary>Creates the source.</summary>
    /// <param name="appId">A fabricated app id, or <see langword="null"/> for not configured.</param>
    /// <param name="appSecret">A fabricated app secret, or <see langword="null"/> for not configured.</param>
    public FakeSecretSource(string? appId, string? appSecret)
    {
        _appId = appId;
        _appSecret = appSecret;
    }

    /// <inheritdoc />
    public Task<Result<string>> GetAppIdAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(
            string.IsNullOrWhiteSpace(_appId)
                ? Result.Failure<string>(ErrorCode.NotFound, "The Meta app id is not configured.")
                : Result.Success(_appId));
    }

    /// <inheritdoc />
    public Task<Result<SecretToken>> GetAppSecretAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(
            string.IsNullOrWhiteSpace(_appSecret)
                ? Result.Failure<SecretToken>(ErrorCode.NotFound, "The Meta app secret is not configured.")
                : Result.Success(new SecretToken(_appSecret)));
    }
}
