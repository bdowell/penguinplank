using PenguinPlank.Domain.Marketing.Publishing;

namespace UnitTests.Marketing.Publishing;

/// <summary>Unit tests for <see cref="PermissionSetEvaluator"/> and <see cref="PageTaskPolicy"/>.</summary>
public sealed class PermissionAndPageTaskPolicyTests
{
    private static readonly string[] s_mvp =
        ["pages_manage_posts", "instagram_basic", "instagram_content_publish", "pages_read_engagement"];

    [Fact]
    public void Evaluate_ExactMvpSet_ExactMatch()
    {
        PermissionSetEvaluation result = PermissionSetEvaluator.Evaluate(s_mvp);

        Assert.True(result.IsExactMatch);
        Assert.True(result.HasAllRequired);
        Assert.Empty(result.Missing);
        Assert.Empty(result.Extra);
    }

    [Fact]
    public void Evaluate_MissingPermission_ReportedAsMissingOnly()
    {
        PermissionSetEvaluation result = PermissionSetEvaluator.Evaluate(["pages_manage_posts", "instagram_basic", "pages_read_engagement"]);

        Assert.Equal(["instagram_content_publish"], result.Missing);
        Assert.Empty(result.Extra);
        Assert.False(result.IsExactMatch);
        Assert.False(result.HasAllRequired);
    }

    [Fact]
    public void Evaluate_ExtraPermission_ReportedAsExtraOnly()
    {
        PermissionSetEvaluation result = PermissionSetEvaluator.Evaluate([.. s_mvp, "ads_management"]);

        Assert.Empty(result.Missing);
        Assert.Equal(["ads_management"], result.Extra);
        Assert.False(result.IsExactMatch);
        Assert.True(result.HasAllRequired);
    }

    [Fact]
    public void Evaluate_MissingAndExtra_ReportedSeparatelyAndSorted()
    {
        PermissionSetEvaluation result = PermissionSetEvaluator.Evaluate(["pages_show_list", "instagram_basic", "business_management"]);

        Assert.Equal(["instagram_content_publish", "pages_manage_posts", "pages_read_engagement"], result.Missing);
        Assert.Equal(["business_management", "pages_show_list"], result.Extra);
    }

    [Fact]
    public void Evaluate_CaseAndWhitespaceDifferences_Normalized()
    {
        PermissionSetEvaluation result = PermissionSetEvaluator.Evaluate(
            ["  PAGES_MANAGE_POSTS ", "Instagram_Basic", "instagram_content_publish\t", "pages_read_engagement"]);

        Assert.True(result.IsExactMatch);
    }

    [Fact]
    public void Evaluate_DuplicatesAndBlankEntries_Collapsed()
    {
        PermissionSetEvaluation result = PermissionSetEvaluator.Evaluate(
            [.. s_mvp, "instagram_basic", "INSTAGRAM_BASIC", "", "   ", null, "extra_scope", "Extra_Scope"]);

        Assert.Empty(result.Missing);
        Assert.Equal(["extra_scope"], result.Extra);
    }

    [Fact]
    public void Evaluate_EmptyGrantedSet_AllMvpMissing()
    {
        PermissionSetEvaluation result = PermissionSetEvaluator.Evaluate([]);

        Assert.Equal(4, result.Missing.Count);
        Assert.Empty(result.Extra);
    }

    [Fact]
    public void Evaluate_BothSetsEmpty_ExactMatch()
    {
        Assert.True(PermissionSetEvaluator.Evaluate([], []).IsExactMatch);
    }

    [Fact]
    public void Evaluate_EmptyExpectedWithGranted_AllExtra()
    {
        PermissionSetEvaluation result = PermissionSetEvaluator.Evaluate([], ["a", "b"]);

        Assert.Equal(["a", "b"], result.Extra);
        Assert.Empty(result.Missing);
    }

    [Fact]
    public void Evaluate_NullGranted_Rejected()
    {
        Assert.Throws<ArgumentNullException>(() => PermissionSetEvaluator.Evaluate(null!));
    }

    [Fact]
    public void MvpPermissions_Always_MatchesG1Set()
    {
        Assert.Equal(
            ["instagram_basic", "instagram_content_publish", "pages_manage_posts", "pages_read_engagement"],
            PermissionSetEvaluator.MvpPermissions);
    }

    [Fact]
    public void Evaluate_PageTasks_AllThree_Allowed()
    {
        PageTaskDecision decision = PageTaskPolicy.Evaluate(["CREATE_CONTENT", "MANAGE", "MODERATE"]);

        Assert.True(decision.IsAllowed);
        Assert.Empty(decision.MissingTasks);
    }

    [Theory]
    [InlineData("CREATE_CONTENT", "MANAGE", "MODERATE")]
    [InlineData("MANAGE", "CREATE_CONTENT", "MODERATE")]
    [InlineData("MODERATE", "CREATE_CONTENT", "MANAGE")]
    public void Evaluate_PageTasks_OneRequiredTaskAbsent_NamesIt(string missing, string first, string second)
    {
        PageTaskDecision decision = PageTaskPolicy.Evaluate([first, second, "ADVERTISE", "ANALYZE"]);

        Assert.False(decision.IsAllowed);
        Assert.Equal([missing], decision.MissingTasks);
    }

    [Fact]
    public void Evaluate_PageTasks_NoRequiredTasksPresent_NamesAllInOrder()
    {
        PageTaskDecision decision = PageTaskPolicy.Evaluate(["ADVERTISE"]);

        Assert.Equal(["CREATE_CONTENT", "MANAGE", "MODERATE"], decision.MissingTasks);
    }

    [Fact]
    public void Evaluate_PageTasks_EmptyList_NotAllowed()
    {
        Assert.False(PageTaskPolicy.Evaluate([]).IsAllowed);
    }

    [Fact]
    public void Evaluate_PageTasks_UnreadableNull_FailsClosedNamingAllTasks()
    {
        PageTaskDecision decision = PageTaskPolicy.Evaluate(null);

        Assert.False(decision.IsAllowed);
        Assert.Equal(3, decision.MissingTasks.Count);
    }

    [Fact]
    public void Evaluate_PageTasks_CaseWhitespaceDuplicatesAndBlanks_Normalized()
    {
        PageTaskDecision decision = PageTaskPolicy.Evaluate([" create_content ", "Manage", "MANAGE", "moderate\t", null, " "]);

        Assert.True(decision.IsAllowed);
    }
}
