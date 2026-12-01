using CsCheck;
using PenguinPlank.Contracts.Catalog;
using PenguinPlank.Web.Api;
using PenguinPlank.Web.Catalog;

namespace PenguinPlank.UnitTests.Web;

/// <summary>
/// Property 27 (requirements 14.6, 15.7, 16.6): <em>Create-session key reuse.</em> For any sequence
/// of submit outcomes, <see cref="CatalogCreateSession{TRequest}"/> reuses the held idempotency key
/// if and only if the previous outcome was a connectivity or server failure and the resubmitted
/// request equals the held request. Any other submit uses a new key, nothing is queued, and the
/// entered values are preserved after every failure. Pure session test with a fake sender.
/// </summary>
public sealed class CatalogCreateSessionPropertyTests
{
    private const int Iterations = 1000;

    private const int MaximumSteps = 8;

    private static readonly string[] s_names = ["Plank", "Board", "Deck"];

    /// <summary>Every outcome the sender can report, including the success outcome (index 0).</summary>
    private static readonly ApiErrorKind?[] s_outcomes =
    [
        null,
        ApiErrorKind.Connectivity,
        ApiErrorKind.Server,
        ApiErrorKind.Validation,
        ApiErrorKind.Unauthenticated,
        ApiErrorKind.Forbidden,
        ApiErrorKind.NotFound,
        ApiErrorKind.Conflict,
        ApiErrorKind.StaleVersion,
        ApiErrorKind.PayloadTooLarge,
        ApiErrorKind.RateLimited,
        ApiErrorKind.Unexpected,
    ];

    /// <summary>A sequence of submits: each step picks a name (small pool, so repeats are common) and an outcome.</summary>
    private static readonly Gen<List<(int NameIndex, int OutcomeIndex)>> s_genSteps =
        Gen.Select(Gen.Int[0, s_names.Length - 1], Gen.Int[0, s_outcomes.Length - 1])
            .List[1, MaximumSteps]
            .Select(steps => steps.ConvertAll(step => (step.Item1, step.Item2)));

    [Fact]
    public async Task SubmitAsync_AnyOutcomeSequence_ReusesKeyOnlyAfterUncertainFailureWithSameRequestAsync()
    {
        await s_genSteps.SampleAsync(
            async steps =>
            {
                var session = new CatalogCreateSession<CreateProductContract>(new SequentialKeys());
                var sender = new ScriptedSender();

                CreateProductContract? heldRequest = null;
                string? heldKey = null;
                var issuedKeys = new HashSet<string>();
                bool created = false;
                int sendCount = 0;

                foreach ((int nameIndex, int outcomeIndex) in steps)
                {
                    var request = new CreateProductContract { Name = s_names[nameIndex] };
                    ApiErrorKind? outcome = s_outcomes[outcomeIndex];
                    sender.Outcome = outcome;

                    bool saved = await session.SubmitAsync(request, sender.SendAsync);

                    if (created)
                    {
                        Assert.False(saved);
                        Assert.Equal(sendCount, sender.Keys.Count);
                        continue;
                    }

                    sendCount++;
                    Assert.Equal(sendCount, sender.Keys.Count);
                    string usedKey = sender.Keys[^1];

                    bool shouldReuse = heldKey is not null && request.Equals(heldRequest);
                    if (shouldReuse)
                    {
                        Assert.Equal(heldKey, usedKey);
                    }
                    else
                    {
                        Assert.True(issuedKeys.Add(usedKey), "A new submit must use a key never used before.");
                    }

                    Assert.Same(request, session.LastRequest);

                    if (outcome is null)
                    {
                        created = true;
                        heldRequest = null;
                        heldKey = null;
                        Assert.True(saved);
                        Assert.Equal(CatalogCreateStatus.Created, session.Status);
                        Assert.Null(session.PendingIdempotencyKey);
                        continue;
                    }

                    bool uncertain = outcome is ApiErrorKind.Connectivity or ApiErrorKind.Server;
                    heldRequest = uncertain ? request : null;
                    heldKey = uncertain ? usedKey : null;

                    Assert.False(saved);
                    Assert.Equal(uncertain ? CatalogCreateStatus.Unsaved : CatalogCreateStatus.Rejected, session.Status);
                    Assert.Equal(heldKey, session.PendingIdempotencyKey);
                    Assert.True(session.CanSubmit);
                    Assert.Null(session.CreatedId);
                }
            },
            iter: Iterations);
    }

    private sealed class SequentialKeys : IIdempotencyKeyGenerator
    {
        private int _next;

        public string NewKey() => $"key-{++_next}";
    }

    private sealed class ScriptedSender
    {
        public ApiErrorKind? Outcome { get; set; }

        public List<string> Keys { get; } = [];

        public Task<ApiResult<CreatedResource>> SendAsync(CreateProductContract request, string key, CancellationToken cancellationToken)
        {
            Keys.Add(key);
            ApiResult<CreatedResource> result = Outcome is { } kind
                ? ApiResult.Failure<CreatedResource>(new ApiError(kind, null, null, "title", null, null))
                : ApiResult.Success(new CreatedResource { Id = Guid.NewGuid() });
            return Task.FromResult(result);
        }
    }
}
