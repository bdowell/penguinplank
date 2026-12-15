using PenguinPlank.Application.Marketing.Publishing;
using PenguinPlank.Domain.Marketing.Publishing;

namespace UnitTests.Marketing.Publishing;

public sealed class OutcomeWriteTests
{
    private static readonly DateTimeOffset s_now = new(2027, 6, 1, 12, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(AttemptOutcome.TimeoutAfterSend, PublishEvent.PublicationRefusedRetry)]
    [InlineData(AttemptOutcome.TimeoutAfterSend, PublishEvent.PublicationRetriesExhausted)]
    [InlineData(AttemptOutcome.ConnectionLostAfterSend, PublishEvent.PreparationRetry)]
    [InlineData(AttemptOutcome.ConnectionLostAfterSend, PublishEvent.PermanentFailure)]
    [InlineData(AttemptOutcome.OutcomeUnknown, PublishEvent.Hold)]
    [InlineData(AttemptOutcome.OutcomeUnknown, PublishEvent.ReconcileNoMatch)]
    [InlineData(AttemptOutcome.OutcomeUnknown, PublishEvent.RemoteIdConfirmed)]
    [InlineData(AttemptOutcome.TransientFailure, PublishEvent.Uncertain)]
    [InlineData(AttemptOutcome.Succeeded, PublishEvent.PublicationRefusedRetry)]
    [InlineData(AttemptOutcome.ReconciledNoMatch, PublishEvent.ReconcileNoMatch)]
    public void Constructor_OutcomeAndEventThatDoNotBelongTogether_Throws(AttemptOutcome outcome, PublishEvent publishEvent)
    {
        Assert.Throws<ArgumentException>("statusEvent", () => new OutcomeWrite(outcome, publishEvent, s_now));
    }

    [Theory]
    [InlineData(AttemptOutcome.TimeoutAfterSend, PublishEvent.Uncertain)]
    [InlineData(AttemptOutcome.ConnectionLostAfterSend, PublishEvent.Uncertain)]
    [InlineData(AttemptOutcome.OutcomeUnknown, PublishEvent.Uncertain)]
    [InlineData(AttemptOutcome.TransientFailure, PublishEvent.PreparationRetry)]
    [InlineData(AttemptOutcome.RateLimited, PublishEvent.PublicationRefusedRetry)]
    [InlineData(AttemptOutcome.PlatformRejected, PublishEvent.PermanentFailure)]
    [InlineData(AttemptOutcome.Succeeded, PublishEvent.ContainerReady)]
    public void Constructor_OutcomeAndEventThatBelongTogether_Succeeds(AttemptOutcome outcome, PublishEvent publishEvent)
    {
        var write = new OutcomeWrite(outcome, publishEvent, s_now);

        Assert.Equal(outcome, write.Outcome);
        Assert.Equal(publishEvent, write.StatusEvent);
    }

    [Fact]
    public void Constructor_RetryEventCarryingARemotePostId_Throws()
    {
        var ids = new RemoteIdWrite(null, "post-1", null);

        Assert.Throws<ArgumentException>("statusEvent", () => new OutcomeWrite(AttemptOutcome.TransientFailure, PublishEvent.PublicationRefusedRetry, s_now, remoteIds: ids));
    }

    [Fact]
    public void Constructor_PendingOutcome_Throws()
    {
        Assert.Throws<ArgumentException>("outcome", () => new OutcomeWrite(AttemptOutcome.Pending, PublishEvent.Uncertain, s_now));
    }
}
