using System.Net;
using CsCheck;
using PenguinPlank.Domain.Marketing.Publishing;

namespace UnitTests.Marketing.Publishing;

/// <summary>
/// **Feature: social-publishing-g2, Property 7: Gateway failures carry no request detail**
/// Validates: Requirements 4.7, 7.7.
/// </summary>
/// <remarks>
/// Property test for <see cref="GatewayFailureScrubber"/>. Every secret is a generated, fake,
/// token-shaped string (never a real credential) planted in the exception message, the inner
/// exception chain, the <see cref="Exception.Data"/> dictionary and a URL/header/body-shaped
/// message. Each property runs at <see cref="Iterations"/> samples, above the 100-iteration floor.
/// </remarks>
public class GatewayFailureScrubbingPropertyTests
{
    private const int Iterations = 1000;

    private static readonly Gen<string> s_genSecret =
        Gen.Select(
            Gen.OneOfConst("EAAFAKE", "fake_sk_", "FAKE-Bearer-", "fakeapp|"),
            Gen.String[Gen.Char.AlphaNumeric, 12, 40],
            (prefix, body) => prefix + body);

    private static readonly Gen<PlantedCase> s_genCase =
        Gen.Select(
            s_genSecret,
            s_genSecret,
            s_genSecret,
            s_genSecret,
            Gen.Int[0, 8],
            Gen.Int[0, 2],
            Gen.OneOfConst(
                HttpStatusCode.BadRequest,
                HttpStatusCode.Unauthorized,
                HttpStatusCode.Forbidden,
                HttpStatusCode.NotFound,
                HttpStatusCode.TooManyRequests,
                HttpStatusCode.InternalServerError,
                HttpStatusCode.BadGateway),
            (urlSecret, headerSecret, bodySecret, dataSecret, kind, wrap, status) =>
            {
                string message =
                    $"POST https://graph.example.invalid/v1/me/photos?access_token={urlSecret} failed. " +
                    $"Authorization: Bearer {headerSecret}. Response body: {{\"error\":\"{bodySecret}\"}}";
                Exception inner = new InvalidOperationException(message);
                inner.Data["Authorization"] = headerSecret;

                Exception primary = kind switch
                {
                    0 => new NotSupportedException(message, inner),
                    1 => new InvalidOperationException(message, inner),
                    2 => new HttpRequestException(message, inner, status),
                    3 => new HttpRequestException(message, inner),
                    4 => new TimeoutException(message, inner),
                    5 => new TaskCanceledException(message, inner),
                    6 => new OperationCanceledException(message, inner),
                    7 => new TaskCanceledException(message, new TimeoutException(message, inner)),
                    _ => new ArgumentException(message, inner),
                };
                primary.Data["RequestUrl"] = urlSecret;
                primary.Data["Body"] = bodySecret;
                primary.Data["Token"] = dataSecret;

                Exception thrown = wrap switch
                {
                    0 => primary,
                    1 => new AggregateException(message, primary),
                    _ => new AggregateException(message, new AggregateException(message, primary)),
                };

                return new PlantedCase(thrown, [urlSecret, headerSecret, bodySecret, dataSecret, message]);
            });

    [Fact]
    public void ToFailure_PlantedSecrets_NeverAppearInFailureMessage()
    {
        s_genCase.Sample(
            c =>
            {
                string failure = GatewayFailureScrubber.ToFailure(c.Exception);

                foreach (string planted in c.Planted)
                {
                    Assert.DoesNotContain(planted, failure, StringComparison.OrdinalIgnoreCase);
                }
            },
            iter: Iterations);
    }

    [Fact]
    public void ToFailure_PlantedSecrets_FailureHasNoUrlPathQueryHeaderOrBody()
    {
        s_genCase.Sample(
            c =>
            {
                string failure = GatewayFailureScrubber.ToFailure(c.Exception);

                Assert.DoesNotContain("://", failure, StringComparison.Ordinal);
                Assert.DoesNotContain("/", failure, StringComparison.Ordinal);
                Assert.DoesNotContain("?", failure, StringComparison.Ordinal);
                Assert.DoesNotContain("=", failure, StringComparison.Ordinal);
                Assert.DoesNotContain("{", failure, StringComparison.Ordinal);
                Assert.DoesNotContain("Authorization", failure, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("Bearer", failure, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("access_token", failure, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("graph.example.invalid", failure, StringComparison.OrdinalIgnoreCase);
            },
            iter: Iterations);
    }

    private sealed record PlantedCase(Exception Exception, IReadOnlyList<string> Planted);
}
