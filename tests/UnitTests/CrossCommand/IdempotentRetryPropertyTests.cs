using CsCheck;
using PenguinPlank.Domain.Common;
namespace UnitTests.CrossCommand;
/// <summary>
/// Property 8 (requirements 2.8, 5.10, 7.9, 8.4, 9.8, 10.7, 10.12, 12.11): retrying a Phase B command with the same
/// key and payload returns the first result and adds no effect. Property 9 (requirements 2.9, 9.9): reusing a key with a
/// changed payload is an <see cref="ErrorCode.IdempotencyConflict"/>, not a replay, and also adds no effect. Both run
/// over every command in <see cref="PhaseBCommandProbes"/>, each wired to its own use case and hand-written boundaries.
/// The relational uniqueness behind the pipeline is covered by the integration tests.
/// </summary>
public class IdempotentRetryPropertyTests
{
    private const int Iterations = 1000;
    private static readonly string[] s_commandNames =
    [
        "StockReceive",
        "StockTransfer",
        "StockAdjustment",
        "StockRemoval",
        "CompleteBatch",
        "CreateAllocation",
        "PackItem",
        "RecordSale",
        "RecordReturn",
        "ReverseSale",
        "RecordCount",
        "ResolveVariance",
        "CloseEvent",
    ];

    private static readonly Gen<int> s_genCommand = Gen.Int[0, PhaseBCommandProbes.Factories.Count - 1];
    private static readonly Gen<string> s_genKey = Gen.String[Gen.Char.AlphaNumeric, 0, 40].Select(suffix => "k" + suffix);

    [Fact]
    public void Factories_Always_CoverEveryPhaseBIdempotentCommand()
    {
        Assert.Equal(s_commandNames, PhaseBCommandProbes.Factories.Select(factory => factory().Name));
    }

    [Fact]
    public async Task RunAsync_AnyCommandRetriedWithTheSameKeyAndPayload_ReturnsTheFirstResultWithoutAnotherWriteAsync()
    {
        await Gen.Select(s_genCommand, s_genKey, Gen.Int[1, 5]).SampleAsync(
            async sample =>
            {
                (int commandIndex, string key, int retries) = sample;
                CommandProbe probe = PhaseBCommandProbes.Factories[commandIndex]();
                CommandOutcome first = await probe.RunAsync(key, 0);
                Assert.True(first.IsSuccess, $"{probe.Name}: the first call failed with {first.ErrorCode}.");
                int writesAfterFirst = probe.Writes();
                Assert.Equal(1, writesAfterFirst);
                for (int attempt = 0; attempt < retries; attempt++)
                {
                    CommandOutcome retry = await probe.RunAsync(key, 0);
                    Assert.Equal(first, retry);
                    Assert.Equal(writesAfterFirst, probe.Writes());
                }
            },
            iter: Iterations);
    }

    [Fact]
    public async Task RunAsync_AnyCommandRetriedWithAChangedPayload_ReturnsIdempotencyConflictWithoutAnotherWriteAsync()
    {
        await Gen.Select(s_genCommand, s_genKey, Gen.Int[1, 50]).SampleAsync(
            async sample =>
            {
                (int commandIndex, string key, int changedVariant) = sample;
                CommandProbe probe = PhaseBCommandProbes.Factories[commandIndex]();
                CommandOutcome first = await probe.RunAsync(key, 0);
                Assert.True(first.IsSuccess, $"{probe.Name}: the first call failed with {first.ErrorCode}.");
                int writesAfterFirst = probe.Writes();
                CommandOutcome changed = await probe.RunAsync(key, changedVariant);
                Assert.False(changed.IsSuccess, $"{probe.Name}: a changed payload was accepted.");
                Assert.Equal(ErrorCode.IdempotencyConflict, changed.ErrorCode);
                Assert.Equal(writesAfterFirst, probe.Writes());

                // The original payload still replays after the conflict.
                CommandOutcome retry = await probe.RunAsync(key, 0);
                Assert.Equal(first, retry);
                Assert.Equal(writesAfterFirst, probe.Writes());
            },
            iter: Iterations);
    }
}
