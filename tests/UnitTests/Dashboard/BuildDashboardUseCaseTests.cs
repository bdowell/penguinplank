using Microsoft.Extensions.Time.Testing;
using PenguinPlank.Application.Dashboard;

namespace UnitTests.Dashboard;

/// <summary>Unit tests for <see cref="BuildDashboardUseCase"/> (requirement 13.11).</summary>
public sealed class BuildDashboardUseCaseTests
{
    [Fact]
    public async Task BuildAsync_PassesTheInjectedClockInstantAndTokenToTheReaderAsync()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2027, 3, 4, 12, 30, 0, TimeSpan.Zero));
        var reader = new RecordingReader();
        var useCase = new BuildDashboardUseCase(reader, clock);
        using var cancellation = new CancellationTokenSource();

        DashboardView result = await useCase.BuildAsync(cancellation.Token);

        Assert.Same(reader.Result, result);
        Assert.Equal(clock.GetUtcNow(), reader.ReceivedNow);
        Assert.Equal(cancellation.Token, reader.ReceivedToken);
    }

    [Fact]
    public async Task BuildAsync_ClockAdvances_UsesTheNewInstantAsync()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2027, 3, 4, 12, 30, 0, TimeSpan.Zero));
        var reader = new RecordingReader();
        var useCase = new BuildDashboardUseCase(reader, clock);
        clock.Advance(TimeSpan.FromDays(2));

        await useCase.BuildAsync(CancellationToken.None);

        Assert.Equal(new DateTimeOffset(2027, 3, 6, 12, 30, 0, TimeSpan.Zero), reader.ReceivedNow);
    }

    [Fact]
    public void Constructor_NullDependency_Throws()
    {
        Assert.Throws<ArgumentNullException>(() => new BuildDashboardUseCase(null!, TimeProvider.System));
        Assert.Throws<ArgumentNullException>(() => new BuildDashboardUseCase(new RecordingReader(), null!));
    }

    private sealed class RecordingReader : IDashboardReader
    {
        public DashboardView Result { get; } = new()
        {
            GeneratedAtUtc = DateTimeOffset.UnixEpoch,
            NextEvents = [],
            ProductionDeadlines = [],
            BlockedStages = [],
            Shortages = [],
            MissingEquipment = [],
            UnpackedConsumables = [],
        };

        public DateTimeOffset? ReceivedNow { get; private set; }

        public CancellationToken ReceivedToken { get; private set; }

        public Task<DashboardView> BuildAsync(DateTimeOffset nowUtc, CancellationToken cancellationToken)
        {
            ReceivedNow = nowUtc;
            ReceivedToken = cancellationToken;
            return Task.FromResult(Result);
        }
    }
}
