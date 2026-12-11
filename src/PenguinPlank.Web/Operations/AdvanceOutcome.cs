using PenguinPlank.Contracts.Production;
using PenguinPlank.Web.Api;

namespace PenguinPlank.Web.Operations;

/// <summary>The result of an advance.</summary>
/// <param name="Progress">The line's new progress on success; otherwise <see langword="null"/>.</param>
/// <param name="Failure">The failure category, or <see cref="AdvanceFailure.None"/> on success.</param>
/// <param name="Error">The API error, or <see langword="null"/> when none came from the server.</param>
public sealed record AdvanceOutcome(LineProgressResponse? Progress, AdvanceFailure Failure, ApiError? Error)
{
    /// <summary>Gets a value indicating whether the advance succeeded.</summary>
    public bool IsSuccess => Failure == AdvanceFailure.None;
}
