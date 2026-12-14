using CsCheck;
using PenguinPlank.Domain.Marketing.Publishing;

namespace UnitTests.Marketing.Publishing;

/// <summary>
/// **Feature: social-publishing-g2, Property: A prepared image that something still protects is never purgeable**
/// Validates: the purge lifecycle invariant (an Approved approval is never purgeable before it has a job).
/// </summary>
/// <remarks>Each property runs 1000 samples over random reference sets.</remarks>
public class PreparedImagePurgePropertyTests
{
    private const int Iterations = 1000;

    private static readonly DateTimeOffset s_now = new(2030, 6, 1, 12, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan s_retention = TimeSpan.FromDays(30);
    private static readonly PreparedImageFacts s_image = new(Guid.Parse("11111111-1111-1111-1111-111111111111"), null);

    private static readonly Gen<ImageReference> s_genBlocking = Gen.Select(
        Gen.Int[0, 5],
        Gen.Bool,
        Gen.Int[1, 100_000],
        Gen.OneOfConst(
            PublishStatus.Scheduled,
            PublishStatus.Preparing,
            PublishStatus.Publishing,
            PublishStatus.Failed,
            PublishStatus.PublishingOutcomeUnknown,
            PublishStatus.Held),
        (kind, hasJob, seconds, status) => kind switch
        {
            0 => ImageReference.ForApproval(ApprovalState.Pending, hasJob),
            1 => ImageReference.ForApproval(ApprovalState.Approved, false),
            2 => ImageReference.ForJob(status),
            3 => ImageReference.ForActiveRetry(),
            4 => ImageReference.ForDeliveryLink(s_now.AddSeconds(seconds)),
            _ => ImageReference.ForOtherDependency(),
        });

    private static readonly Gen<ImageReference> s_genSafe = Gen.Select(
        Gen.Int[0, 4],
        Gen.Bool,
        Gen.Int[0, 100_000],
        Gen.OneOfConst(PublishStatus.Published, PublishStatus.Cancelled),
        (kind, hasJob, seconds, status) => kind switch
        {
            0 => ImageReference.ForJob(status, s_now - s_retention - TimeSpan.FromSeconds(seconds)),
            1 => ImageReference.ForApproval(ApprovalState.Approved, true),
            2 => ImageReference.ForApproval(ApprovalState.Invalidated, hasJob),
            3 => ImageReference.ForApproval(ApprovalState.Withdrawn, hasJob),
            _ => ImageReference.ForDeliveryLink(s_now - TimeSpan.FromSeconds(seconds)),
        });

    [Fact]
    public void Evaluate_AnyBlockingReferenceAmongOthers_IsNeverPurgeable()
    {
        Gen.Select(s_genBlocking, s_genSafe.List[0, 6], s_genSafe.List[0, 6], (blocking, before, after) => (blocking, before, after))
            .Sample(
                c =>
                {
                    ImageReference[] references = [.. c.before, c.blocking, .. c.after];

                    PreparedImagePurgeResult result = PreparedImagePurgePolicy.Evaluate(s_image, references, s_now, s_retention);

                    Assert.False(result.IsPurgeable);
                    Assert.NotEmpty(result.Reasons);
                },
                iter: Iterations);
    }

    [Fact]
    public void Evaluate_OnlyExpiredTerminalAndNonBlockingApprovalReferences_IsPurgeable()
    {
        s_genSafe.List[0, 10].Sample(
            references =>
            {
                PreparedImagePurgeResult result = PreparedImagePurgePolicy.Evaluate(s_image, references, s_now, s_retention);

                Assert.True(result.IsPurgeable);
            },
            iter: Iterations);
    }
}
