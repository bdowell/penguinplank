namespace PenguinPlank.Domain.Marketing.Publishing;

/// <summary>The outcome of planning a remediation: a plan or a rejection.</summary>
public sealed record ImageRemediationResult
{
    private ImageRemediationResult(TransformPlan? plan, ImageRemediationRejection? rejection)
    {
        Plan = plan;
        Rejection = rejection;
    }

    /// <summary>Gets the plan, or null when rejected.</summary>
    public TransformPlan? Plan { get; }

    /// <summary>Gets the rejection, or null when a plan was produced.</summary>
    public ImageRemediationRejection? Rejection { get; }

    /// <summary>Gets a value indicating whether a plan was produced.</summary>
    public bool IsPlanned => Plan is not null;

    /// <summary>Creates a result carrying a plan.</summary>
    /// <param name="plan">The plan.</param>
    /// <returns>The result.</returns>
    public static ImageRemediationResult FromPlan(TransformPlan plan) => new(plan, null);

    /// <summary>Creates a rejected result.</summary>
    /// <param name="rejection">The rejection.</param>
    /// <returns>The result.</returns>
    public static ImageRemediationResult FromRejection(ImageRemediationRejection rejection) => new(null, rejection);
}
