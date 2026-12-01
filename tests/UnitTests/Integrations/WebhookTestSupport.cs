using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Time.Testing;
using PenguinPlank.Application.Integrations;
using PenguinPlank.Application.Integrations.Webhooks;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Integrations;

namespace UnitTests.Integrations;

/// <summary>Shared builders and fakes for the webhook intake tests.</summary>
internal static class WebhookTestSupport
{
    public const string SignatureHeader = "X-Signature";
    public const string DeliveryHeader = "X-Delivery";
    public const string TimestampHeader = "X-Timestamp";

    public static readonly byte[] Secret = Encoding.UTF8.GetBytes("test-secret");

    public static readonly DateTimeOffset Start = new(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);

    public static WebhookReplayOptions ReplayOptions { get; } = new()
    {
        MaximumAge = TimeSpan.FromMinutes(5),
        MaximumFutureSkew = TimeSpan.FromMinutes(1),
    };

    public static HmacWebhookSignatureVerifier CreateVerifier(string provider, TimeProvider clock)
        => new(provider, Secret, SignatureHeader, DeliveryHeader, TimestampHeader, clock, ReplayOptions);

    /// <summary>Builds a callback signed over <c>timestamp.deliveryId.body</c>.</summary>
    public static WebhookCallback Signed(
        string provider,
        byte[] body,
        string deliveryId,
        DateTimeOffset issuedAt,
        byte[]? secret = null)
    {
        string timestamp = issuedAt.ToUnixTimeSeconds().ToString(System.Globalization.CultureInfo.InvariantCulture);
        return new WebhookCallback(
            provider,
            body,
            Headers(timestamp, deliveryId, Sign(secret ?? Secret, timestamp, deliveryId, body)));
    }

    public static string Sign(byte[] secret, string timestamp, string deliveryId, byte[] body)
    {
        byte[] prefix = Encoding.UTF8.GetBytes($"{timestamp}.{deliveryId}.");
        return Convert.ToHexStringLower(HMACSHA256.HashData(secret, prefix.Concat(body).ToArray()));
    }

    public static Dictionary<string, string> Headers(string? timestamp, string? deliveryId, string? signature)
    {
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (timestamp is not null)
        {
            headers[TimestampHeader] = timestamp;
        }

        if (deliveryId is not null)
        {
            headers[DeliveryHeader] = deliveryId;
        }

        if (signature is not null)
        {
            headers[SignatureHeader] = signature;
        }

        return headers;
    }

    public static ReceiveWebhookUseCase CreateUseCase(
        IWebhookSignatureVerifier verifier,
        FakeConnections connections,
        IWebhookPayloadStore payloads,
        IInboxStore inbox,
        int maxPayloadBytes = 1024)
        => new(verifier, connections, connections, payloads, inbox, new WebhookIntakeOptions(maxPayloadBytes));

    public static FakeTimeProvider CreateClock() => new(Start);

    /// <summary>One connection store that also answers the pause-state query.</summary>
    public sealed class FakeConnections : IIntegrationConnectionStore, IConnectionPauseStore
    {
        private readonly List<IntegrationConnectionSummary> _connections = [];
        private readonly Dictionary<Guid, OutgoingWorkState> _states = [];

        public Guid Add(string platform, string account, bool enabled = true, bool paused = false)
        {
            Guid id = Guid.NewGuid();
            _connections.Add(new IntegrationConnectionSummary(
                id, platform, account, "", "v1", "", default, default, enabled, false, default, null));
            _states[id] = new OutgoingWorkState(enabled, paused);
            return id;
        }

        public Task<IReadOnlyList<IntegrationConnectionSummary>> ListAsync(CancellationToken cancellationToken)
            => Task.FromResult<IReadOnlyList<IntegrationConnectionSummary>>(_connections.ToArray());

        public Task<OutgoingWorkState?> GetOutgoingWorkStateAsync(Guid connectionId, CancellationToken cancellationToken)
            => Task.FromResult(_states.TryGetValue(connectionId, out OutgoingWorkState? state) ? state : null);

        public Task<IntegrationConnectionSummary> RecordAsync(Guid connectionId, ConnectionRegistration registration, CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public Task<IntegrationConnectionSummary?> GetAsync(Guid connectionId, CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public Task<Result> UpdateHealthAsync(Guid connectionId, ConnectionHealth health, CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public Task<bool> PauseAsync(Guid connectionId, CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public Task<bool> ResumeAsync(Guid connectionId, CancellationToken cancellationToken)
            => throw new NotSupportedException();
    }
}
