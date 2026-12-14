using CsCheck;
using PenguinPlank.Domain.Marketing.Publishing;

namespace UnitTests.Marketing.Publishing;

/// <summary>
/// **Feature: social-publishing-g2, Property 41: A stale fencing token cannot record an outcome** (policy part:
/// the accept decision only; the store interleaving is covered by integration tests)
/// Validates: Requirements 17.17, 17.18, 17.21.
/// </summary>
/// <remarks>The property runs 1000 samples over small token and attempt-id domains that include uninitialised values.</remarks>
public class FencingPropertyTests
{
    private const int Iterations = 1000;

    private static readonly Guid[] s_attemptIds =
    [
        Guid.Empty,
        Guid.Parse("11111111-1111-1111-1111-111111111111"),
        Guid.Parse("22222222-2222-2222-2222-222222222222"),
    ];

    [Fact]
    public void Accept_AnyInputs_TrueExactlyWhenBothMatchAndInitialised()
    {
        Gen.Select(
            Gen.Long[-2, 3],
            Gen.Int[0, 2],
            Gen.Long[-2, 3],
            Gen.Int[0, 2],
            (currentToken, currentIndex, presentedToken, presentedIndex) =>
                (currentToken, currentIndex, presentedToken, presentedIndex))
            .Sample(
                c =>
                {
                    Guid currentId = s_attemptIds[c.currentIndex];
                    Guid presentedId = s_attemptIds[c.presentedIndex];
                    bool accepted = FencingPolicy.Accept(c.currentToken, currentId, c.presentedToken, presentedId);
                    bool expected = c.currentToken == c.presentedToken
                        && currentId == presentedId
                        && c.currentToken > 0
                        && currentId != Guid.Empty;
                    Assert.Equal(expected, accepted);
                },
                iter: Iterations);
    }
}
