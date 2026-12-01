using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Time.Testing;
using PenguinPlank.Application.Integrations;
using PenguinPlank.Application.Integrations.Webhooks;
using static UnitTests.Integrations.WebhookTestSupport;

namespace UnitTests.Integrations;

/// <summary>
/// Unit tests for webhook intake: signature, replay window, size, connection state, dedupe, and
/// record-before-ack.
/// </summary>
public class ReceiveWebhookUseCaseTests
{
    private static byte[] Body(string text) => Encoding.UTF8.GetBytes(text);

    [Fact]
    public async Task ReceiveAsync_ValidSignature_RecordsPayloadAndInboxAsync()
    {
        Harness harness = new();
        WebhookCallback callback = Signed("shopify", Body("{\"a\":1}"), "d-1", Start);

        WebhookIntakeOutcome outcome = await harness.UseCase.ReceiveAsync(callback, CancellationToken.None);

        Assert.Equal(WebhookIntakeOutcome.Recorded, outcome);
        InboundDelivery delivery = Assert.Single(harness.Inbox.Recorded);
        Assert.Equal("d-1", delivery.DeliveryKey.Value);
        Assert.Equal(harness.ConnectionId, delivery.ConnectionId);
        Assert.Equal(WebhookVerification.VerifiedSignatureState, delivery.SignatureState);
        Assert.Single(harness.Payloads.Saved);
    }

    [Fact]
    public async Task ReceiveAsync_RepeatedDeliveryKey_ReportsDuplicateAsync()
    {
        Harness harness = new();
        WebhookCallback callback = Signed("shopify", Body("{}"), "d-1", Start);

        await harness.UseCase.ReceiveAsync(callback, CancellationToken.None);
        WebhookIntakeOutcome second = await harness.UseCase.ReceiveAsync(callback, CancellationToken.None);

        Assert.Equal(WebhookIntakeOutcome.Duplicate, second);
        Assert.Single(harness.Inbox.Recorded);
    }

    [Fact]
    public async Task ReceiveAsync_CapturedCallbackReplayedUnderNewDeliveryId_RejectsAndRecordsNothingMoreAsync()
    {
        Harness harness = new();
        WebhookCallback original = Signed("shopify", Body("{}"), "d-1", Start);
        await harness.UseCase.ReceiveAsync(original, CancellationToken.None);

        var headers = new Dictionary<string, string>(original.Headers, StringComparer.OrdinalIgnoreCase)
        {
            [DeliveryHeader] = "d-2",
        };
        WebhookIntakeOutcome outcome = await harness.UseCase.ReceiveAsync(
            original with { Headers = headers },
            CancellationToken.None);

        Assert.Equal(WebhookIntakeOutcome.Rejected, outcome);
        Assert.Single(harness.Inbox.Recorded);
        Assert.Single(harness.Payloads.Saved);
    }

    [Fact]
    public async Task ReceiveAsync_ForgedSignature_RejectsAndRecordsNothingAsync()
    {
        Harness harness = new();
        WebhookCallback signed = Signed("shopify", Body("{}"), "d-1", Start);
        var forged = signed with { Body = Body("{\"tampered\":true}") };

        WebhookIntakeOutcome outcome = await harness.UseCase.ReceiveAsync(forged, CancellationToken.None);

        Assert.Equal(WebhookIntakeOutcome.Rejected, outcome);
        Assert.Empty(harness.Inbox.Recorded);
        Assert.Empty(harness.Payloads.Saved);
    }

    [Fact]
    public async Task ReceiveAsync_MissingSignature_RejectsAsync()
    {
        Harness harness = new();
        string timestamp = Start.ToUnixTimeSeconds().ToString(System.Globalization.CultureInfo.InvariantCulture);
        var callback = new WebhookCallback("shopify", Body("{}"), Headers(timestamp, "d-1", signature: null));

        WebhookIntakeOutcome outcome = await harness.UseCase.ReceiveAsync(callback, CancellationToken.None);

        Assert.Equal(WebhookIntakeOutcome.Rejected, outcome);
        Assert.Empty(harness.Inbox.Recorded);
    }

    [Fact]
    public async Task ReceiveAsync_MissingTimestamp_RejectsAsync()
    {
        Harness harness = new();
        WebhookCallback signed = Signed("shopify", Body("{}"), "d-1", Start);
        var headers = new Dictionary<string, string>(signed.Headers, StringComparer.OrdinalIgnoreCase);
        headers.Remove(TimestampHeader);

        WebhookIntakeOutcome outcome = await harness.UseCase.ReceiveAsync(
            signed with { Headers = headers },
            CancellationToken.None);

        Assert.Equal(WebhookIntakeOutcome.Rejected, outcome);
        Assert.Empty(harness.Inbox.Recorded);
        Assert.Empty(harness.Payloads.Saved);
    }

    [Theory]
    [InlineData(-299, true)]
    [InlineData(-300, true)]
    [InlineData(-301, false)]
    [InlineData(-3600, false)]
    [InlineData(0, true)]
    [InlineData(60, true)]
    [InlineData(61, false)]
    [InlineData(86400, false)]
    public async Task ReceiveAsync_TimestampOffsetFromClock_AcceptsOnlyInsideWindowAsync(int offsetSeconds, bool accepted)
    {
        Harness harness = new();
        WebhookCallback callback = Signed("shopify", Body("{}"), "d-1", Start.AddSeconds(offsetSeconds));

        WebhookIntakeOutcome outcome = await harness.UseCase.ReceiveAsync(callback, CancellationToken.None);

        Assert.Equal(accepted ? WebhookIntakeOutcome.Recorded : WebhookIntakeOutcome.Rejected, outcome);
        Assert.Equal(accepted ? 1 : 0, harness.Inbox.Recorded.Count);
        Assert.Equal(accepted ? 1 : 0, harness.Payloads.Saved.Count);
    }

    [Fact]
    public async Task ReceiveAsync_SameCallbackAfterWindowElapses_RejectsAsync()
    {
        Harness harness = new();
        WebhookCallback callback = Signed("shopify", Body("{}"), "d-1", Start);
        Assert.Equal(WebhookIntakeOutcome.Recorded, await harness.UseCase.ReceiveAsync(callback, CancellationToken.None));

        harness.Clock.Advance(TimeSpan.FromMinutes(5) + TimeSpan.FromSeconds(1));
        WebhookIntakeOutcome outcome = await harness.UseCase.ReceiveAsync(callback, CancellationToken.None);

        Assert.Equal(WebhookIntakeOutcome.Rejected, outcome);
    }

    [Fact]
    public async Task ReceiveAsync_SignatureOverBodyOnly_RejectsAsync()
    {
        Harness harness = new();
        byte[] body = Body("{}");
        string timestamp = Start.ToUnixTimeSeconds().ToString(System.Globalization.CultureInfo.InvariantCulture);
        string bodyOnly = Convert.ToHexStringLower(HMACSHA256.HashData(Secret, body));
        var callback = new WebhookCallback("shopify", body, Headers(timestamp, "d-1", bodyOnly));

        WebhookIntakeOutcome outcome = await harness.UseCase.ReceiveAsync(callback, CancellationToken.None);

        Assert.Equal(WebhookIntakeOutcome.Rejected, outcome);
        Assert.Empty(harness.Inbox.Recorded);
    }

    [Fact]
    public async Task ReceiveAsync_DeliveryIdContainingSeparator_RejectsAsync()
    {
        Harness harness = new();

        WebhookIntakeOutcome outcome = await harness.UseCase.ReceiveAsync(
            Signed("shopify", Body("{}"), "d.1", Start),
            CancellationToken.None);

        Assert.Equal(WebhookIntakeOutcome.Rejected, outcome);
        Assert.Empty(harness.Inbox.Recorded);
    }

    [Fact]
    public async Task ReceiveAsync_DisabledVerifier_RejectsEverythingAsync()
    {
        Harness harness = new(new DisabledWebhookSignatureVerifier());

        WebhookIntakeOutcome outcome = await harness.UseCase.ReceiveAsync(
            Signed("shopify", Body("{}"), "d-1", Start),
            CancellationToken.None);

        Assert.Equal(WebhookIntakeOutcome.Rejected, outcome);
        Assert.Empty(harness.Inbox.Recorded);
    }

    [Fact]
    public async Task ReceiveAsync_BodyOverLimit_RejectsBeforeVerificationAsync()
    {
        Harness harness = new(maxPayloadBytes: 4);

        WebhookIntakeOutcome outcome = await harness.UseCase.ReceiveAsync(
            Signed("shopify", Body("12345"), "d-1", Start),
            CancellationToken.None);

        Assert.Equal(WebhookIntakeOutcome.PayloadTooLarge, outcome);
        Assert.Empty(harness.Inbox.Recorded);
    }

    [Theory]
    [InlineData("../etc")]
    [InlineData("a/b")]
    [InlineData("")]
    public async Task ReceiveAsync_MalformedProvider_ReportsUnknownProviderAsync(string provider)
    {
        Harness harness = new();

        WebhookIntakeOutcome outcome = await harness.UseCase.ReceiveAsync(
            Signed(provider, Body("{}"), "d-1", Start),
            CancellationToken.None);

        Assert.Equal(WebhookIntakeOutcome.UnknownProvider, outcome);
    }

    [Fact]
    public async Task ReceiveAsync_NoConnectionForProvider_ReportsUnknownConnectionAsync()
    {
        Harness harness = new(provider: "etsy");

        WebhookIntakeOutcome outcome = await harness.UseCase.ReceiveAsync(
            Signed("etsy", Body("{}"), "d-1", Start),
            CancellationToken.None);

        Assert.Equal(WebhookIntakeOutcome.UnknownConnection, outcome);
        Assert.Empty(harness.Inbox.Recorded);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public async Task ReceiveAsync_DisabledOrPausedConnection_RejectsWithoutRecordingAsync(bool enabled, bool paused)
    {
        Harness harness = new(connectionEnabled: enabled, connectionPaused: paused);

        WebhookIntakeOutcome outcome = await harness.UseCase.ReceiveAsync(
            Signed("shopify", Body("{}"), "d-1", Start),
            CancellationToken.None);

        Assert.Equal(WebhookIntakeOutcome.ConnectionUnavailable, outcome);
        Assert.Empty(harness.Inbox.Recorded);
        Assert.Empty(harness.Payloads.Saved);
    }

    [Fact]
    public async Task ReceiveAsync_TwoConnectionsForPlatformWithoutAccount_ReportsUnknownConnectionAsync()
    {
        Harness harness = new();
        harness.Connections.Add("Shopify", "second-shop");

        WebhookIntakeOutcome outcome = await harness.UseCase.ReceiveAsync(
            Signed("shopify", Body("{}"), "d-1", Start),
            CancellationToken.None);

        Assert.Equal(WebhookIntakeOutcome.UnknownConnection, outcome);
        Assert.Empty(harness.Inbox.Recorded);
    }

    [Fact]
    public async Task ReceiveAsync_InboxWriteFails_PropagatesSoNothingIsAcknowledgedAsync()
    {
        Harness harness = new();
        harness.Inbox.Fail = true;

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            harness.UseCase.ReceiveAsync(Signed("shopify", Body("{}"), "d-1", Start), CancellationToken.None));
    }

    [Fact]
    public async Task Resolve_AccountSupplied_SelectsMatchingAccountOnlyAsync()
    {
        var connections = new FakeConnections();
        Guid first = connections.Add("Shopify", "shop-a");
        Guid second = connections.Add("Shopify", "shop-b");
        IReadOnlyList<IntegrationConnectionSummary> list = await connections.ListAsync(CancellationToken.None);

        Assert.Equal(second, WebhookConnectionResolver.Resolve(list, "shopify", "SHOP-B")?.Id);
        Assert.Equal(first, WebhookConnectionResolver.Resolve(list, "shopify", "shop-a")?.Id);
        Assert.Null(WebhookConnectionResolver.Resolve(list, "shopify", "shop-c"));
        Assert.Null(WebhookConnectionResolver.Resolve(list, "shopify", null));
    }

    [Theory]
    [InlineData("100", true)]
    [InlineData("90", true)]
    [InlineData("89", false)]
    [InlineData("101", false)]
    [InlineData("-90", false)]
    [InlineData("+100", false)]
    [InlineData(" 100", false)]
    [InlineData("abc", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    [InlineData("99999999999999999999", false)]
    [InlineData("9223372036854775807", false)]
    public void IsWithin_TimestampText_AcceptsOnlyPlainDecimalInsideWindow(string? timestamp, bool expected)
    {
        var options = new WebhookReplayOptions { MaximumAge = TimeSpan.FromSeconds(10), MaximumFutureSkew = TimeSpan.Zero };

        Assert.Equal(
            expected,
            WebhookReplayWindow.IsWithin(timestamp, DateTimeOffset.FromUnixTimeSeconds(100), options));
    }

    [Theory]
    [InlineData(0, 0, false)]
    [InlineData(1, 0, true)]
    [InlineData(86400, 3600, true)]
    [InlineData(86401, 0, false)]
    [InlineData(60, -1, false)]
    [InlineData(60, 3601, false)]
    public void IsValid_ReplayOptions_RequiresBoundedWindow(int ageSeconds, int skewSeconds, bool expected)
    {
        var options = new WebhookReplayOptions
        {
            MaximumAge = TimeSpan.FromSeconds(ageSeconds),
            MaximumFutureSkew = TimeSpan.FromSeconds(skewSeconds),
        };

        Assert.Equal(expected, options.IsValid());
    }

    [Fact]
    public void Constructor_InvalidReplayOptions_Throws()
    {
        var invalid = new WebhookReplayOptions { MaximumAge = TimeSpan.Zero };

        Assert.Throws<ArgumentException>(() => new HmacWebhookSignatureVerifier(
            "shopify", Secret, SignatureHeader, DeliveryHeader, TimestampHeader, TimeProvider.System, invalid));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void HmacSha256Signature_HexOrBase64WithOptionalPrefix_Validates(bool hex)
    {
        byte[] body = Body("payload");
        byte[] mac = HMACSHA256.HashData(Secret, body);
        string signature = hex ? Convert.ToHexStringLower(mac) : "sha256=" + Convert.ToBase64String(mac);

        Assert.True(HmacSha256Signature.IsValid(Secret, body, signature));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not-a-signature")]
    [InlineData("sha256=00")]
    public void HmacSha256Signature_MissingOrMalformed_IsInvalid(string? signature)
    {
        Assert.False(HmacSha256Signature.IsValid(Secret, Body("payload"), signature));
    }

    [Fact]
    public void HmacSha256Signature_WrongSecret_IsInvalid()
    {
        byte[] body = Body("payload");
        string signature = Convert.ToHexStringLower(HMACSHA256.HashData(Body("other"), body));

        Assert.False(HmacSha256Signature.IsValid(Secret, body, signature));
    }

    [Fact]
    public void HmacSha256Signature_SignedContent_CoversTimestampAndDeliveryId()
    {
        byte[] body = Body("payload");
        string signature = Sign(Secret, "100", "d-1", body);

        Assert.True(HmacSha256Signature.IsValid(Secret, "100", "d-1", body, signature));
        Assert.False(HmacSha256Signature.IsValid(Secret, "101", "d-1", body, signature));
        Assert.False(HmacSha256Signature.IsValid(Secret, "100", "d-2", body, signature));
    }

    private sealed class Harness
    {
        public Harness(
            IWebhookSignatureVerifier? verifier = null,
            int maxPayloadBytes = 1024,
            string provider = "shopify",
            bool connectionEnabled = true,
            bool connectionPaused = false)
        {
            Clock = CreateClock();
            Inbox = new FakeInbox();
            Payloads = new FakePayloads();
            Connections = new FakeConnections();
            if (provider == "shopify")
            {
                ConnectionId = Connections.Add("Shopify", "shop", connectionEnabled, connectionPaused);
            }

            UseCase = CreateUseCase(
                verifier ?? CreateVerifier(provider, Clock),
                Connections,
                Payloads,
                Inbox,
                maxPayloadBytes);
        }

        public FakeTimeProvider Clock { get; }

        public Guid ConnectionId { get; }

        public FakeConnections Connections { get; }

        public FakeInbox Inbox { get; }

        public FakePayloads Payloads { get; }

        public ReceiveWebhookUseCase UseCase { get; }
    }

    private sealed class FakeInbox : IInboxStore
    {
        public List<InboundDelivery> Recorded { get; } = [];

        public bool Fail { get; set; }

        public Task<bool> TryRecordAsync(InboundDelivery delivery, CancellationToken cancellationToken)
        {
            if (Fail)
            {
                throw new InvalidOperationException("write failed");
            }

            if (Recorded.Any(item => item.DeliveryKey == delivery.DeliveryKey))
            {
                return Task.FromResult(false);
            }

            Recorded.Add(delivery);
            return Task.FromResult(true);
        }
    }

    private sealed class FakePayloads : IWebhookPayloadStore
    {
        public List<PayloadRef> Saved { get; } = [];

        public Task SaveIfAbsentAsync(PayloadRef reference, ReadOnlyMemory<byte> body, CancellationToken cancellationToken)
        {
            if (!Saved.Contains(reference))
            {
                Saved.Add(reference);
            }

            return Task.CompletedTask;
        }
    }
}
