using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using CsCheck;
using Microsoft.Extensions.Time.Testing;
using PenguinPlank.Application.Integrations;
using PenguinPlank.Application.Integrations.Webhooks;
using static UnitTests.Integrations.WebhookTestSupport;

namespace UnitTests.Integrations;

/// <summary>
/// Property 20 (requirements 3.7, 9.2, 9.3): <em>Forged provider callbacks are rejected.</em>
/// For any payload and any signature that is not the valid HMAC of the signed content
/// <c>timestamp.deliveryId.body</c> (random text, missing, valid for a different body, signed with a
/// different secret, truncated, with one character altered, or a body-only signature),
/// <see cref="ReceiveWebhookUseCase"/> rejects the callback and writes nothing to the payload store
/// or the inbox. A correctly signed, fresh callback for an enabled connection is recorded. A
/// captured callback replayed with a different delivery id or timestamp, a timestamp outside the
/// replay window, or a callback for a disabled or paused connection is never recorded.
/// </summary>
public class ForgedWebhookPropertyTests
{
    private const int Iterations = 1000;
    private const string Provider = "shopify";
    private const string DeliveryId = "d-1";
    private const int ForgeryKindCount = 7;

    private static readonly Gen<byte[]> s_genPayload = Gen.Byte.Array[0, 256];

    private static readonly Gen<(byte[] Payload, int Kind, string Text, int Position)> s_genForgery =
        Gen.Select(
            s_genPayload,
            Gen.Int[0, ForgeryKindCount - 1],
            Gen.String[Gen.Char.AlphaNumeric, 0, 100],
            Gen.Int[0, 1000]);

    private static readonly Gen<string> s_genDeliveryId = Gen.String[Gen.Char.AlphaNumeric, 1, 40];

    /// <summary>Feature: penguin-plank-phase-a, Property 20: Forged provider callbacks are rejected.</summary>
    /// <remarks><b>Validates: Requirements 3.7, 9.2, 9.3</b></remarks>
    [Fact]
    public async Task ReceiveAsync_AnyForgedSignature_RejectsAndRecordsNothingAsync()
    {
        await s_genForgery.SampleAsync(
            async forgery =>
            {
                string timestamp = TimestampText(Start);
                string? signature = Forge(forgery.Payload, timestamp, forgery.Kind, forgery.Text, forgery.Position);
                if (signature is not null
                    && HmacSha256Signature.IsValid(Secret, timestamp, DeliveryId, forgery.Payload, signature))
                {
                    return; // The forgery happened to equal a valid signature; not a forgery.
                }

                Harness harness = new();
                var callback = new WebhookCallback(Provider, forgery.Payload, Headers(timestamp, DeliveryId, signature));

                WebhookIntakeOutcome outcome = await harness.UseCase.ReceiveAsync(callback, CancellationToken.None);

                Assert.Equal(WebhookIntakeOutcome.Rejected, outcome);
                Assert.Empty(harness.Inbox.Recorded);
                Assert.Empty(harness.Payloads.Saved);
            },
            iter: Iterations);
    }

    /// <summary>Feature: penguin-plank-phase-a, Property 20: fresh valid signatures are recorded.</summary>
    /// <remarks><b>Validates: Requirements 3.7, 9.2, 9.3</b></remarks>
    [Fact]
    public async Task ReceiveAsync_AnyPayloadWithValidFreshSignature_IsRecordedAsync()
    {
        await Gen.Select(s_genPayload, s_genDeliveryId).SampleAsync(
            async sample =>
            {
                Harness harness = new();

                WebhookIntakeOutcome outcome = await harness.UseCase.ReceiveAsync(
                    Signed(Provider, sample.Item1, sample.Item2, Start),
                    CancellationToken.None);

                Assert.Equal(WebhookIntakeOutcome.Recorded, outcome);
                Assert.Single(harness.Inbox.Recorded);
                Assert.Single(harness.Payloads.Saved);
            },
            iter: Iterations);
    }

    /// <summary>Feature: penguin-plank-phase-a, Property 20: a captured callback cannot be replayed under another delivery id.</summary>
    /// <remarks><b>Validates: Requirements 3.7, 9.2, 9.3</b></remarks>
    [Fact]
    public async Task ReceiveAsync_CapturedCallbackWithAnyOtherDeliveryId_IsRejectedAsync()
    {
        await Gen.Select(s_genPayload, s_genDeliveryId, s_genDeliveryId).SampleAsync(
            async sample =>
            {
                (byte[] payload, string original, string other) = sample;
                if (original == other)
                {
                    return;
                }

                Harness harness = new();
                WebhookCallback captured = Signed(Provider, payload, original, Start);
                Assert.Equal(WebhookIntakeOutcome.Recorded, await harness.UseCase.ReceiveAsync(captured, CancellationToken.None));

                var headers = new Dictionary<string, string>(captured.Headers, StringComparer.OrdinalIgnoreCase)
                {
                    [DeliveryHeader] = other,
                };
                WebhookIntakeOutcome outcome = await harness.UseCase.ReceiveAsync(
                    captured with { Headers = headers },
                    CancellationToken.None);

                Assert.Equal(WebhookIntakeOutcome.Rejected, outcome);
                Assert.Single(harness.Inbox.Recorded);
                Assert.Single(harness.Payloads.Saved);
            },
            iter: Iterations);
    }

    /// <summary>Feature: penguin-plank-phase-a, Property 20: timestamps outside the replay window are rejected.</summary>
    /// <remarks><b>Validates: Requirements 3.7, 9.2, 9.3</b></remarks>
    [Fact]
    public async Task ReceiveAsync_ValidlySignedTimestampOutsideWindow_IsRejectedAsync()
    {
        // Stale: older than the 5 minute window. Future: more than 1 minute ahead.
        Gen<int> genOffsetSeconds = Gen.OneOf(Gen.Int[-1_000_000, -301], Gen.Int[61, 1_000_000]);

        await Gen.Select(s_genPayload, genOffsetSeconds).SampleAsync(
            async sample =>
            {
                Harness harness = new();

                WebhookIntakeOutcome outcome = await harness.UseCase.ReceiveAsync(
                    Signed(Provider, sample.Item1, DeliveryId, Start.AddSeconds(sample.Item2)),
                    CancellationToken.None);

                Assert.Equal(WebhookIntakeOutcome.Rejected, outcome);
                Assert.Empty(harness.Inbox.Recorded);
                Assert.Empty(harness.Payloads.Saved);
            },
            iter: Iterations);
    }

    /// <summary>Feature: penguin-plank-phase-a, Property 20: a callback for a disabled or paused connection is never recorded.</summary>
    /// <remarks><b>Validates: Requirements 3.7, 9.2, 9.3</b></remarks>
    [Fact]
    public async Task ReceiveAsync_ValidCallbackForUnavailableConnection_RecordsNothingAsync()
    {
        Gen<(bool Enabled, bool Paused)> genState = Gen.Bool.Select(Gen.Bool)
            .Where(state => !(state.Item1 && !state.Item2))
            .Select(state => (state.Item1, state.Item2));

        await Gen.Select(s_genPayload, genState).SampleAsync(
            async sample =>
            {
                Harness harness = new(sample.Item2.Enabled, sample.Item2.Paused);

                WebhookIntakeOutcome outcome = await harness.UseCase.ReceiveAsync(
                    Signed(Provider, sample.Item1, DeliveryId, Start),
                    CancellationToken.None);

                Assert.Equal(WebhookIntakeOutcome.ConnectionUnavailable, outcome);
                Assert.Empty(harness.Inbox.Recorded);
                Assert.Empty(harness.Payloads.Saved);
            },
            iter: Iterations);
    }

    private static string TimestampText(DateTimeOffset instant)
        => instant.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);

    /// <summary>Builds a signature that is intended to be invalid for the payload, or null for a missing one.</summary>
    private static string? Forge(byte[] payload, string timestamp, int kind, string text, int position)
    {
        string valid = Sign(Secret, timestamp, DeliveryId, payload);
        switch (kind)
        {
            case 0:
                return text;
            case 1:
                return null;
            case 2:
                byte[] other = [.. payload, (byte)position];
                return Sign(Secret, timestamp, DeliveryId, other);
            case 3:
                byte[] wrongSecret = Encoding.UTF8.GetBytes("wrong-secret" + text);
                return "sha256=" + Convert.ToBase64String(HMACSHA256.HashData(
                    wrongSecret,
                    Encoding.UTF8.GetBytes($"{timestamp}.{DeliveryId}.").Concat(payload).ToArray()));
            case 4:
                return valid[..(position % valid.Length)];
            case 5:
                return Convert.ToHexStringLower(HMACSHA256.HashData(Secret, payload));
            default:
                int index = position % valid.Length;
                char replacement = valid[index] == '0' ? '1' : '0';
                return string.Concat(valid.AsSpan(0, index), replacement.ToString(), valid.AsSpan(index + 1));
        }
    }

    private sealed class Harness
    {
        public Harness(bool connectionEnabled = true, bool connectionPaused = false)
        {
            FakeTimeProvider clock = CreateClock();
            Inbox = new RecordingInbox();
            Payloads = new RecordingPayloads();
            var connections = new FakeConnections();
            connections.Add("Shopify", "shop", connectionEnabled, connectionPaused);
            UseCase = CreateUseCase(CreateVerifier(Provider, clock), connections, Payloads, Inbox);
        }

        public RecordingInbox Inbox { get; }

        public RecordingPayloads Payloads { get; }

        public ReceiveWebhookUseCase UseCase { get; }
    }

    private sealed class RecordingInbox : IInboxStore
    {
        public List<InboundDelivery> Recorded { get; } = [];

        public Task<bool> TryRecordAsync(InboundDelivery delivery, CancellationToken cancellationToken)
        {
            if (Recorded.Any(item => item.DeliveryKey == delivery.DeliveryKey))
            {
                return Task.FromResult(false);
            }

            Recorded.Add(delivery);
            return Task.FromResult(true);
        }
    }

    private sealed class RecordingPayloads : IWebhookPayloadStore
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
