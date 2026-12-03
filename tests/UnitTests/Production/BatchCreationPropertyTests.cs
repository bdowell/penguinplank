using CsCheck;
using PenguinPlank.Application.Abstractions;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Production;
namespace UnitTests.Production;

/// <summary>
/// Property 16 (requirements 3.3, 3.6): a batch is accepted only when it has a workflow, a target date that is not
/// earlier than the planned start, a priority, and at least one line, and every line has a non-archived variant and a
/// positive whole planned quantity. The policy is checked against an independent statement of the rule, and the use
/// case is checked for the archived-variant and target-date rules with nothing written on rejection.
/// </summary>
public class BatchCreationPropertyTests
{
    private const int Iterations = 1000;
    private const string Key = "key-1";
    private static readonly ActorContext s_owner = new(Guid.NewGuid(), Role.Owner);
    private static readonly DateOnly s_plannedStart = new(2026, 5, 1);

    private static readonly Gen<Guid?> s_genWorkflow = Gen.Int[0, 2].Select(
        choice => choice switch
        {
            0 => (Guid?)null,
            1 => Guid.Empty,
            _ => Guid.NewGuid(),
        });

    private static readonly Gen<BatchLineDraft> s_genLine = Gen.Select(
        s_genWorkflow,
        OrNull(Gen.Int[-3, BatchCreationPolicy.MaximumLineQuantity + 3]),
        (variant, quantity) => new BatchLineDraft(variant, quantity));

    private static Gen<int?> OrNull(Gen<int> gen) =>
        Gen.Select(Gen.Int[0, 9], gen, (pick, value) => pick == 0 ? (int?)null : value);

    [Fact]
    public void Validate_AnyDraft_AcceptsExactlyWhenEveryFieldAndLineIsValid()
    {
        Gen.Select(
            s_genWorkflow,
            OrNull(Gen.Int[-3, 20]),
            OrNull(Gen.Int[-3, BatchCreationPolicy.MaximumPriority + 3]),
            s_genLine.List[0, 4])
            .Sample(
                draft =>
                {
                    (Guid? workflowId, int? targetOffsetDays, int? priority, List<BatchLineDraft> lines) = draft;
                    DateOnly? targetDate = targetOffsetDays is int offset ? s_plannedStart.AddDays(offset) : null;

                    Result result = BatchCreationPolicy.Validate(workflowId, targetDate, s_plannedStart, priority, lines);

                    bool expected = workflowId is Guid workflow && workflow != Guid.Empty
                        && targetOffsetDays is >= 0
                        && priority is >= 0 and <= BatchCreationPolicy.MaximumPriority
                        && lines.Count > 0
                        && lines.All(line => line.VariantId is Guid variant && variant != Guid.Empty
                            && line.Quantity is >= 1 and <= BatchCreationPolicy.MaximumLineQuantity);
                    return result.IsSuccess == expected
                        && (expected || result.Error.Code == ErrorCode.Validation);
                },
                iter: Iterations);
    }

    [Fact]
    public void Validate_MoreLinesThanMaximum_RejectsWithValidation()
    {
        Gen.Int[BatchCreationPolicy.MaximumLineCount + 1, BatchCreationPolicy.MaximumLineCount + 20].Sample(
            lineCount =>
            {
                BatchLineDraft[] lines = [.. Enumerable.Range(0, lineCount).Select(_ => new BatchLineDraft(Guid.NewGuid(), 1))];

                Result result = BatchCreationPolicy.Validate(Guid.NewGuid(), s_plannedStart, s_plannedStart, 1, lines);

                return result.IsFailure && result.Error.Code == ErrorCode.Validation;
            },
            iter: 100);
    }

    [Fact]
    public async Task CreateAsync_AnyMixOfArchivedAndActiveVariants_AcceptsOnlyWhenEveryVariantIsActiveAsync()
    {
        await Gen.Select(Gen.Bool, Gen.Int[1, 20]).List[1, 5].SampleAsync(
            async lineSpecs =>
            {
                var harness = new CreateBatchUseCaseTests.Harness();
                BatchLineDraft[] lines =
                [
                    .. lineSpecs.Select(spec => new BatchLineDraft(harness.AddVariant(isActive: spec.Item1), spec.Item2)),
                ];

                Result<Guid> result = await harness.UseCase.CreateAsync(
                    harness.ValidRequest() with { Lines = lines },
                    Key,
                    s_owner,
                    CancellationToken.None);

                bool allActive = lineSpecs.All(spec => spec.Item1);
                Assert.Equal(allActive, result.IsSuccess);
                if (allActive)
                {
                    Assert.Equal(lines.Length, Assert.Single(harness.Store.Created).Lines.Count);
                }
                else
                {
                    Assert.Equal(ErrorCode.ArchivedRecord, result.Error.Code);
                    Assert.Empty(harness.Store.Created);
                }
            },
            iter: Iterations);
    }

    [Fact]
    public async Task CreateAsync_AnyTargetAndPlannedStart_RejectsExactlyWhenTargetIsEarlierAsync()
    {
        await Gen.Select(Gen.Int[-30, 30], Gen.Int[-30, 30]).SampleAsync(
            async offsets =>
            {
                var harness = new CreateBatchUseCaseTests.Harness();
                DateOnly plannedStart = new DateOnly(2030, 6, 15).AddDays(offsets.Item1);
                DateOnly target = new DateOnly(2030, 6, 15).AddDays(offsets.Item2);

                Result<Guid> result = await harness.UseCase.CreateAsync(
                    harness.ValidRequest() with { PlannedStartDate = plannedStart, TargetDate = target },
                    Key,
                    s_owner,
                    CancellationToken.None);

                bool targetIsEarlier = target < plannedStart;
                Assert.Equal(!targetIsEarlier, result.IsSuccess);
                if (targetIsEarlier)
                {
                    Assert.Equal(ErrorCode.Validation, result.Error.Code);
                    Assert.Empty(harness.Store.Created);
                }
            },
            iter: Iterations);
    }
}
