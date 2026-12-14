using System.Net;

using PenguinPlank.Domain.Marketing.Publishing;

namespace UnitTests.Marketing.Publishing;

/// <summary>Unit tests for <see cref="GatewayFailureScrubber"/>. Credentials here are fake, token-shaped strings.</summary>
public sealed class GatewayFailureScrubberTests
{
    private const string FakeToken = "EAAFAKE0123456789abcdefghijklmnop";
    private const string FakeUrl = "https://graph.facebook.com/v19.0/1234/photos?access_token=" + FakeToken;
    private static readonly string s_leakyMessage =
        $"POST {FakeUrl} failed. Authorization: Bearer {FakeToken}. Body: {{\"error\":\"{FakeToken}\"}}";

    [Fact]
    public void ToFailure_NullException_Throws()
    {
        Assert.Throws<ArgumentNullException>(() => GatewayFailureScrubber.ToFailure(null!));
    }

    [Fact]
    public void ToFailure_HttpRequestExceptionWithStatus_ReportsOnlyTheStatusCode()
    {
        var exception = new HttpRequestException(s_leakyMessage, null, HttpStatusCode.TooManyRequests);

        string result = GatewayFailureScrubber.ToFailure(exception);

        Assert.Equal("The platform returned HTTP status 429.", result);
    }

    [Fact]
    public void ToFailure_HttpRequestExceptionWithoutStatus_ReturnsNetworkFailure()
    {
        var exception = new HttpRequestException(s_leakyMessage);

        Assert.Equal(GatewayFailureScrubber.NetworkFailureMessage, GatewayFailureScrubber.ToFailure(exception));
    }

    [Fact]
    public void ToFailure_TaskCanceledExceptionWithTimeoutInner_ReturnsTimedOut()
    {
        var exception = new TaskCanceledException(s_leakyMessage, new TimeoutException(s_leakyMessage));

        Assert.Equal(GatewayFailureScrubber.TimedOutMessage, GatewayFailureScrubber.ToFailure(exception));
    }

    [Fact]
    public void ToFailure_TaskCanceledExceptionWithoutTimeoutInner_ReturnsCanceled()
    {
        var plain = new TaskCanceledException(s_leakyMessage);
        var otherInner = new TaskCanceledException(s_leakyMessage, new InvalidOperationException(s_leakyMessage));

        Assert.Equal(GatewayFailureScrubber.CanceledMessage, GatewayFailureScrubber.ToFailure(plain));
        Assert.Equal(GatewayFailureScrubber.CanceledMessage, GatewayFailureScrubber.ToFailure(otherInner));
    }

    [Fact]
    public async Task ToFailure_CallerCancelledHttpCall_ReturnsCanceledAsync()
    {
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();
        using var client = new HttpClient(new NeverRespondingHandler());
        Exception? caught = null;

        try
        {
            await client.GetAsync(new Uri("https://example.invalid/"), cancellation.Token);
        }
        catch (OperationCanceledException exception)
        {
            caught = exception;
        }

        Assert.NotNull(caught);
        Assert.Equal(GatewayFailureScrubber.CanceledMessage, GatewayFailureScrubber.ToFailure(caught));
    }

    [Fact]
    public async Task ToFailure_HttpClientTimeout_ReturnsTimedOutAsync()
    {
        using var client = new HttpClient(new NeverRespondingHandler()) { Timeout = TimeSpan.FromMilliseconds(50) };
        Exception? caught = null;

        try
        {
            await client.GetAsync(new Uri("https://example.invalid/"));
        }
        catch (OperationCanceledException exception)
        {
            caught = exception;
        }

        Assert.NotNull(caught);
        Assert.Equal(GatewayFailureScrubber.TimedOutMessage, GatewayFailureScrubber.ToFailure(caught));
    }

    private sealed class NeverRespondingHandler : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);
            return new HttpResponseMessage();
        }
    }

    [Fact]
    public void ToFailure_TimeoutException_ReturnsTimedOut()
    {
        Assert.Equal(
            GatewayFailureScrubber.TimedOutMessage,
            GatewayFailureScrubber.ToFailure(new TimeoutException(s_leakyMessage)));
    }

    [Fact]
    public void ToFailure_OperationCanceledException_ReturnsCanceled()
    {
        Assert.Equal(
            GatewayFailureScrubber.CanceledMessage,
            GatewayFailureScrubber.ToFailure(new OperationCanceledException(s_leakyMessage)));
    }

    [Fact]
    public void ToFailure_SingleInnerAggregateException_UsesTheInnerCategory()
    {
        var exception = new AggregateException(new TimeoutException(s_leakyMessage));

        Assert.Equal(GatewayFailureScrubber.TimedOutMessage, GatewayFailureScrubber.ToFailure(exception));
    }

    [Fact]
    public void ToFailure_UnknownExceptionWithLeakyMessageAndInner_NamesOnlyTheType()
    {
        var exception = new InvalidOperationException(s_leakyMessage, new FormatException(s_leakyMessage));
        exception.Data["url"] = FakeUrl;

        string result = GatewayFailureScrubber.ToFailure(exception);

        Assert.Equal("The platform request failed (InvalidOperationException).", result);
    }

    [Fact]
    public void ToFailure_AnyException_ContainsNoCredentialUrlHeaderOrBody()
    {
        Exception[] exceptions =
        [
            new HttpRequestException(s_leakyMessage, null, HttpStatusCode.Unauthorized),
            new HttpRequestException(s_leakyMessage),
            new TaskCanceledException(s_leakyMessage),
            new InvalidOperationException(s_leakyMessage),
            new AggregateException(s_leakyMessage, new InvalidOperationException(s_leakyMessage), new FormatException(s_leakyMessage)),
        ];

        foreach (Exception exception in exceptions)
        {
            string result = GatewayFailureScrubber.ToFailure(exception);

            Assert.DoesNotContain(FakeToken, result, StringComparison.Ordinal);
            Assert.DoesNotContain("://", result, StringComparison.Ordinal);
            Assert.DoesNotContain("Authorization", result, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("Bearer", result, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("{", result, StringComparison.Ordinal);
        }
    }
}
