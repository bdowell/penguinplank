using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.Common;
using PenguinPlank.Application.Idempotency;
using PenguinPlank.Application.Markets;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Markets;

namespace UnitTests.Markets;

/// <summary>
/// Unit tests for <see cref="CreatePackingTemplateUseCase"/> and <see cref="CreatePackingPlanUseCase"/> with
/// hand-written boundaries and an in-memory <see cref="IIdempotencyStore"/> (requirements 6.8, 6.9, 6.10).
/// </summary>
public sealed class PackingUseCaseTests
{
    private const string Key = "key-1";

    private static readonly ActorContext s_staff = new(Guid.NewGuid(), Role.Staff);
    private static readonly DateTimeOffset s_now = new(2026, 5, 1, 9, 0, 0, TimeSpan.Zero);
    private static readonly Guid s_variantId = Guid.NewGuid();
    private static readonly Guid s_equipmentId = Guid.NewGuid();

    private static PackingTemplateDraft ValidDraft() => new(
        "Spring kit",
        null,
        [
            new PackingTemplateItemDraft("Product", s_variantId, null, 4, "wrap"),
            new PackingTemplateItemDraft("Consumable", null, "Gift bags", 50, null),
            new PackingTemplateItemDraft("Equipment", s_equipmentId, null, 1, null),
        ]);

    [Fact]
    public async Task CreateTemplateAsync_ValidDraft_StoresAllItemsWithIdentifiersAsync()
    {
        var harness = new Harness();

        Result<Guid> result = await harness.CreateTemplate.CreateAsync(ValidDraft(), Key, s_staff, CancellationToken.None);

        Assert.True(result.IsSuccess);
        NewPackingTemplateRecord record = Assert.Single(harness.TemplateStore.Created);
        Assert.Equal(result.Value, record.TemplateId);
        Assert.Equal(3, record.Details.Items.Count);
        Assert.Equal(3, record.ItemIds.Distinct().Count());
        Assert.Equal(s_now, record.CreatedAtUtc);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public async Task CreateTemplateAsync_MissingKey_ReturnsValidationAndWritesNothingAsync(string? key)
    {
        var harness = new Harness();

        Result<Guid> result = await harness.CreateTemplate.CreateAsync(ValidDraft(), key, s_staff, CancellationToken.None);

        Assert.Equal(ErrorCode.Validation, result.Error.Code);
        Assert.Empty(harness.TemplateStore.Created);
    }

    [Fact]
    public async Task CreateTemplateAsync_InvalidItem_ReturnsValidationAndWritesNothingAsync()
    {
        var harness = new Harness();
        PackingTemplateDraft draft = ValidDraft() with
        {
            Items = [new PackingTemplateItemDraft("Product", s_variantId, null, 0, null)],
        };

        Result<Guid> result = await harness.CreateTemplate.CreateAsync(draft, Key, s_staff, CancellationToken.None);

        Assert.Equal(ErrorCode.Validation, result.Error.Code);
        Assert.Empty(harness.TemplateStore.Created);
    }

    [Fact]
    public async Task CreateTemplateAsync_UnknownVariant_ReturnsValidationAndWritesNothingAsync()
    {
        var harness = new Harness();
        harness.TemplateStore.ActiveVariants.Clear();

        Result<Guid> result = await harness.CreateTemplate.CreateAsync(ValidDraft(), Key, s_staff, CancellationToken.None);

        Assert.Equal(ErrorCode.Validation, result.Error.Code);
        Assert.Empty(harness.TemplateStore.Created);
    }

    [Fact]
    public async Task CreateTemplateAsync_ArchivedEquipment_ReturnsArchivedRecordAsync()
    {
        var harness = new Harness();
        harness.TemplateStore.ActiveEquipment[s_equipmentId] = false;

        Result<Guid> result = await harness.CreateTemplate.CreateAsync(ValidDraft(), Key, s_staff, CancellationToken.None);

        Assert.Equal(ErrorCode.ArchivedRecord, result.Error.Code);
        Assert.Empty(harness.TemplateStore.Created);
    }

    [Fact]
    public async Task CreateTemplateAsync_ConsumablesOnly_DoesNotLookUpAnyReferenceAsync()
    {
        var harness = new Harness();
        PackingTemplateDraft draft = ValidDraft() with
        {
            Items = [new PackingTemplateItemDraft("Consumable", null, "Tags", 10, null)],
        };

        Result<Guid> result = await harness.CreateTemplate.CreateAsync(draft, Key, s_staff, CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal(0, harness.TemplateStore.LookupCount);
    }

    [Fact]
    public async Task CreateTemplateAsync_RetryWithSameKeyAndBody_ReturnsSameIdAndCreatesOneAsync()
    {
        var harness = new Harness();

        Result<Guid> first = await harness.CreateTemplate.CreateAsync(ValidDraft(), Key, s_staff, CancellationToken.None);
        Result<Guid> retry = await harness.CreateTemplate.CreateAsync(ValidDraft(), Key, s_staff, CancellationToken.None);

        Assert.Equal(first.Value, retry.Value);
        Assert.Single(harness.TemplateStore.Created);
    }

    [Fact]
    public async Task CreateTemplateAsync_SameItemsInAnotherOrder_IsTheSameRequestAsync()
    {
        var harness = new Harness();
        PackingTemplateDraft reordered = ValidDraft() with { Items = [.. ValidDraft().Items!.Reverse()] };

        Result<Guid> first = await harness.CreateTemplate.CreateAsync(ValidDraft(), Key, s_staff, CancellationToken.None);
        Result<Guid> retry = await harness.CreateTemplate.CreateAsync(reordered, Key, s_staff, CancellationToken.None);

        Assert.Equal(first.Value, retry.Value);
        Assert.Single(harness.TemplateStore.Created);
    }

    [Fact]
    public async Task CreateTemplateAsync_SameKeyDifferentBody_ReturnsIdempotencyConflictAsync()
    {
        var harness = new Harness();
        await harness.CreateTemplate.CreateAsync(ValidDraft(), Key, s_staff, CancellationToken.None);

        Result<Guid> result = await harness.CreateTemplate.CreateAsync(
            ValidDraft() with { Name = "Other" },
            Key,
            s_staff,
            CancellationToken.None);

        Assert.Equal(ErrorCode.IdempotencyConflict, result.Error.Code);
        Assert.Single(harness.TemplateStore.Created);
    }

    [Fact]
    public async Task CreatePlanAsync_ValidTemplate_CopiesEveryItemAsDistinctKindsAsync()
    {
        var harness = new Harness();
        harness.TemplateReader.Template = TemplateView();
        var eventId = Guid.NewGuid();

        Result<int> result = await harness.CreatePlan.CreateAsync(
            new CreatePackingPlanRequest(eventId, harness.TemplateReader.Template.TemplateId),
            Key,
            s_staff,
            CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal(3, result.Value);
        NewPackingPlanRecord record = Assert.Single(harness.PlanStore.Created);
        Assert.Equal(eventId, record.EventId);
        Assert.Equal(s_now, record.CreatedAtUtc);
        Assert.Equal(3, record.Lines.Select(line => line.LineId).Distinct().Count());
        Assert.Equal(
            [PackingItemKind.Product, PackingItemKind.Consumable, PackingItemKind.Equipment],
            record.Lines.Select(line => line.Line.Kind));
        PackingPlanLine consumable = record.Lines[1].Line;
        Assert.Equal("Gift bags", consumable.DisplayName);
        Assert.Null(consumable.ReferenceId);
        Assert.Equal(50, consumable.PlannedQuantity);
        PackingPlanLine product = record.Lines[0].Line;
        Assert.Null(product.DisplayName);
        Assert.Equal("wrap", product.Instructions);
        Assert.All(record.Lines, line => Assert.False(line.Line.IsChecked));
        Assert.All(record.Lines, line => Assert.Equal(0, line.Line.ActualQuantity));
    }

    [Fact]
    public async Task CreatePlanAsync_TemplateEditedAfterCopy_LeavesTheStoredLinesUnchangedAsync()
    {
        var harness = new Harness();
        harness.TemplateReader.Template = TemplateView();
        await harness.CreatePlan.CreateAsync(
            new CreatePackingPlanRequest(Guid.NewGuid(), harness.TemplateReader.Template.TemplateId),
            Key,
            s_staff,
            CancellationToken.None);
        NewPackingPlanRecord record = Assert.Single(harness.PlanStore.Created);
        int[] quantitiesAtCopy = [.. record.Lines.Select(line => line.Line.PlannedQuantity)];

        harness.TemplateReader.Template = harness.TemplateReader.Template with
        {
            Items = [.. harness.TemplateReader.Template.Items.Select(item => item with { PlannedQuantity = 999, Instructions = "changed" })],
        };

        Assert.Equal(quantitiesAtCopy, record.Lines.Select(line => line.Line.PlannedQuantity));
        Assert.DoesNotContain(record.Lines, line => line.Line.Instructions == "changed");
    }

    [Fact]
    public async Task CreatePlanAsync_UnknownTemplate_ReturnsNotFoundAndWritesNothingAsync()
    {
        var harness = new Harness();

        Result<int> result = await harness.CreatePlan.CreateAsync(
            new CreatePackingPlanRequest(Guid.NewGuid(), Guid.NewGuid()),
            Key,
            s_staff,
            CancellationToken.None);

        Assert.Equal(ErrorCode.NotFound, result.Error.Code);
        Assert.Empty(harness.PlanStore.Created);
    }

    [Fact]
    public async Task CreatePlanAsync_InactiveTemplate_ReturnsArchivedRecordAsync()
    {
        var harness = new Harness();
        harness.TemplateReader.Template = TemplateView() with { IsActive = false };

        Result<int> result = await harness.CreatePlan.CreateAsync(
            new CreatePackingPlanRequest(Guid.NewGuid(), harness.TemplateReader.Template.TemplateId),
            Key,
            s_staff,
            CancellationToken.None);

        Assert.Equal(ErrorCode.ArchivedRecord, result.Error.Code);
        Assert.Empty(harness.PlanStore.Created);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public async Task CreatePlanAsync_MissingKey_ReturnsValidationAsync(string? key)
    {
        var harness = new Harness();

        Result<int> result = await harness.CreatePlan.CreateAsync(
            new CreatePackingPlanRequest(Guid.NewGuid(), Guid.NewGuid()),
            key,
            s_staff,
            CancellationToken.None);

        Assert.Equal(ErrorCode.Validation, result.Error.Code);
    }

    [Fact]
    public async Task CreatePlanAsync_EmptyTemplateId_ReturnsValidationAsync()
    {
        var harness = new Harness();

        Result<int> result = await harness.CreatePlan.CreateAsync(
            new CreatePackingPlanRequest(Guid.NewGuid(), Guid.Empty),
            Key,
            s_staff,
            CancellationToken.None);

        Assert.Equal(ErrorCode.Validation, result.Error.Code);
    }

    [Fact]
    public async Task CreatePlanAsync_StoreRefuses_ReturnsTheFailureAndReplaysItOnRetryAsync()
    {
        var harness = new Harness();
        harness.TemplateReader.Template = TemplateView();
        harness.PlanStore.Failure = ErrorCode.EventClosed;
        var request = new CreatePackingPlanRequest(Guid.NewGuid(), harness.TemplateReader.Template.TemplateId);

        Result<int> first = await harness.CreatePlan.CreateAsync(request, Key, s_staff, CancellationToken.None);
        harness.PlanStore.Failure = null;
        Result<int> retry = await harness.CreatePlan.CreateAsync(request, Key, s_staff, CancellationToken.None);

        Assert.Equal(ErrorCode.EventClosed, first.Error.Code);
        Assert.Equal(ErrorCode.EventClosed, retry.Error.Code);
        Assert.Empty(harness.PlanStore.Created);
    }

    [Fact]
    public async Task CreatePlanAsync_RetryWithSameKey_ReturnsSameCountAndCreatesOnePlanAsync()
    {
        var harness = new Harness();
        harness.TemplateReader.Template = TemplateView();
        var request = new CreatePackingPlanRequest(Guid.NewGuid(), harness.TemplateReader.Template.TemplateId);

        Result<int> first = await harness.CreatePlan.CreateAsync(request, Key, s_staff, CancellationToken.None);
        Result<int> retry = await harness.CreatePlan.CreateAsync(request, Key, s_staff, CancellationToken.None);

        Assert.Equal(3, first.Value);
        Assert.Equal(3, retry.Value);
        Assert.Single(harness.PlanStore.Created);
    }

    [Fact]
    public async Task CreatePlanAsync_SameKeyDifferentEvent_ReturnsIdempotencyConflictAsync()
    {
        var harness = new Harness();
        harness.TemplateReader.Template = TemplateView();
        Guid templateId = harness.TemplateReader.Template.TemplateId;
        await harness.CreatePlan.CreateAsync(new CreatePackingPlanRequest(Guid.NewGuid(), templateId), Key, s_staff, CancellationToken.None);

        Result<int> result = await harness.CreatePlan.CreateAsync(
            new CreatePackingPlanRequest(Guid.NewGuid(), templateId),
            Key,
            s_staff,
            CancellationToken.None);

        Assert.Equal(ErrorCode.IdempotencyConflict, result.Error.Code);
        Assert.Single(harness.PlanStore.Created);
    }

    private static PackingTemplateView TemplateView() =>
        new()
        {
            TemplateId = Guid.NewGuid(),
            Name = "Spring kit",
            IsActive = true,
            ItemCount = 3,
            CreatedAtUtc = s_now,
            ETagToken = "\"AAAA\"",
            Items =
            [
                new PackingItemView
                {
                    ItemId = Guid.NewGuid(),
                    Kind = PackingItemKind.Product,
                    ReferenceId = s_variantId,
                    Label = "Walnut tray",
                    PlannedQuantity = 4,
                    Instructions = "wrap",
                },
                new PackingItemView
                {
                    ItemId = Guid.NewGuid(),
                    Kind = PackingItemKind.Consumable,
                    Label = "Gift bags",
                    PlannedQuantity = 50,
                },
                new PackingItemView
                {
                    ItemId = Guid.NewGuid(),
                    Kind = PackingItemKind.Equipment,
                    ReferenceId = s_equipmentId,
                    Label = "Canopy",
                    PlannedQuantity = 1,
                },
            ],
        };

    private sealed class Harness
    {
        public Harness()
        {
            var timeProvider = new FixedTimeProvider(s_now);
            var identifiers = new GuidIdentifierGenerator();
            var pipeline = new IdempotencyPipeline(new InMemoryIdempotencyStore());
            CreateTemplate = new CreatePackingTemplateUseCase(TemplateStore, pipeline, identifiers, timeProvider);
            CreatePlan = new CreatePackingPlanUseCase(TemplateReader, PlanStore, new PassThroughRunner(), pipeline, identifiers, timeProvider);
            TemplateStore.ActiveVariants[s_variantId] = true;
            TemplateStore.ActiveEquipment[s_equipmentId] = true;
        }

        public FakeTemplateStore TemplateStore { get; } = new();

        public FakeTemplateReader TemplateReader { get; } = new();

        public FakePlanStore PlanStore { get; } = new();

        public CreatePackingTemplateUseCase CreateTemplate { get; }

        public CreatePackingPlanUseCase CreatePlan { get; }
    }

    private sealed class FakeTemplateStore : IPackingTemplateStore
    {
        public List<NewPackingTemplateRecord> Created { get; } = [];

        public Dictionary<Guid, bool> ActiveVariants { get; } = [];

        public Dictionary<Guid, bool> ActiveEquipment { get; } = [];

        public int LookupCount { get; private set; }

        public Task<PackingReferenceFacts> GetReferenceFactsAsync(
            IReadOnlyCollection<Guid> variantIds,
            IReadOnlyCollection<Guid> equipmentIds,
            CancellationToken cancellationToken)
        {
            LookupCount++;
            return Task.FromResult(new PackingReferenceFacts(
                ActiveVariants.Where(pair => variantIds.Contains(pair.Key)).ToDictionary(pair => pair.Key, pair => pair.Value),
                ActiveEquipment.Where(pair => equipmentIds.Contains(pair.Key)).ToDictionary(pair => pair.Key, pair => pair.Value)));
        }

        public Task CreateTemplateAsync(NewPackingTemplateRecord record, CancellationToken cancellationToken)
        {
            Created.Add(record);
            return Task.CompletedTask;
        }
    }

    private sealed class FakeTemplateReader : IPackingTemplateReader
    {
        public PackingTemplateView? Template { get; set; }

        public Task<Page<PackingTemplateView>> ListAsync(PageRequest page, CancellationToken cancellationToken) =>
            Task.FromResult(Page.Empty<PackingTemplateView>(page));

        public Task<PackingTemplateView?> GetAsync(Guid templateId, CancellationToken cancellationToken) =>
            Task.FromResult(Template is { } template && template.TemplateId == templateId ? template : null);
    }

    private sealed class FakePlanStore : IEventPackingPlanStore
    {
        public List<NewPackingPlanRecord> Created { get; } = [];

        public ErrorCode? Failure { get; set; }

        public Task<Result> CreatePlanAsync(NewPackingPlanRecord record, CancellationToken cancellationToken)
        {
            if (Failure is { } code)
            {
                return Task.FromResult(Result.Failure(code, "refused"));
            }

            Created.Add(record);
            return Task.FromResult(Result.Success());
        }
    }

    private sealed class PassThroughRunner : ITransactionRunner
    {
        public Task<Result<T>> RunAsync<T>(Func<CancellationToken, Task<Result<T>>> work, CancellationToken cancellationToken) =>
            work(cancellationToken);
    }

    private sealed class FixedTimeProvider : TimeProvider
    {
        private readonly DateTimeOffset _now;

        public FixedTimeProvider(DateTimeOffset now)
        {
            _now = now;
        }

        public override DateTimeOffset GetUtcNow() => _now;
    }

    private sealed class InMemoryIdempotencyStore : IIdempotencyStore
    {
        private readonly Dictionary<string, (PayloadHash Hash, ResultRef? Result)> _records = new(StringComparer.Ordinal);

        public Task<IdempotencyOutcome> BeginAsync(
            IdempotencyKey key,
            Caller caller,
            Operation operation,
            PayloadHash payloadHash,
            CancellationToken cancellationToken)
        {
            if (_records.TryGetValue(key.Value, out (PayloadHash Hash, ResultRef? Result) existing))
            {
                return Task.FromResult(IdempotencyDecision.ForExisting(existing.Hash, payloadHash, existing.Result));
            }

            _records[key.Value] = (payloadHash, null);
            return Task.FromResult(IdempotencyOutcome.New);
        }

        public Task CompleteAsync(IdempotencyKey key, ResultRef result, CancellationToken cancellationToken)
        {
            _records[key.Value] = (_records[key.Value].Hash, result);
            return Task.CompletedTask;
        }
    }
}
