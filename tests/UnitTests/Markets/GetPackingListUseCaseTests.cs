using PenguinPlank.Api.Endpoints;
using PenguinPlank.Application.Markets;
using PenguinPlank.Contracts.Markets;
using PenguinPlank.Domain.Markets;

namespace UnitTests.Markets;

/// <summary>Unit tests for <see cref="GetPackingListUseCase"/> and <see cref="PackingListContractMapper"/> (requirements 14.1, 14.2, 14.7).</summary>
public sealed class GetPackingListUseCaseTests
{
    private static readonly string[] s_ownerOnlyNameParts = ["fee", "cost", "margin", "profit"];

    [Fact]
    public async Task GetAsync_UnknownEvent_ReturnsNullAsync()
    {
        var useCase = new GetPackingListUseCase(new FakeReader(null));

        PackingListView? result = await useCase.GetAsync(Guid.NewGuid(), CancellationToken.None);

        Assert.Null(result);
    }

    [Fact]
    public async Task GetAsync_PassesEventIdAndTokenToReaderAsync()
    {
        var reader = new FakeReader(null);
        var useCase = new GetPackingListUseCase(reader);
        Guid eventId = Guid.NewGuid();
        using var cancellation = new CancellationTokenSource();

        await useCase.GetAsync(eventId, cancellation.Token);

        Assert.Equal((eventId, cancellation.Token), (reader.ReceivedEventId, reader.ReceivedToken));
    }

    [Fact]
    public void Build_MixedLines_GroupsByKindFlagsAndCounts()
    {
        PackingListSourceLine shortProduct = Line(PackingItemKind.Product, "Walnut tray", planned: 10, allocated: 4, packed: 3, eligible: 2, isChecked: false);
        PackingListSourceLine donePacked = Line(PackingItemKind.Product, "Birch board", planned: 2, allocated: 2, packed: 2, eligible: 0, isChecked: true);
        PackingListSourceLine missingTent = Line(PackingItemKind.Equipment, "Tent", planned: 1, allocated: 0, packed: 0, eligible: 0, isChecked: false);
        PackingListSourceLine bags = Line(PackingItemKind.Consumable, "Bags", planned: 20, allocated: 0, packed: 0, eligible: 0, isChecked: false);
        var source = new PackingListSource
        {
            EventId = Guid.NewGuid(),
            EventName = "Pier market",
            Lines = [missingTent, shortProduct, bags, donePacked],
        };

        PackingListView view = GetPackingListUseCase.Build(source);

        Assert.Equal(
            [PackingItemKind.Product, PackingItemKind.Consumable, PackingItemKind.Equipment],
            view.Groups.Select(group => group.Kind));
        Assert.Equal(["Birch board", "Walnut tray"], view.Groups[0].Lines.Select(line => line.Label));
        PackingListLineView shortage = view.Groups[0].Lines[1];
        Assert.Equal((10, 4, 3, 5), (shortage.PlannedQuantity, shortage.AllocatedQuantity, shortage.PackedQuantity, shortage.ShortageQuantity));
        Assert.True(shortage.IsUnfinishedProduct);
        Assert.False(view.Groups[0].Lines[0].IsUnfinishedProduct);
        Assert.False(Assert.Single(view.Groups[1].Lines).IsMissingEquipment);
        Assert.True(Assert.Single(view.Groups[2].Lines).IsMissingEquipment);
        Assert.Equal((1, 1, 1), (view.ShortageCount, view.MissingEquipmentCount, view.UnfinishedProductCount));
    }

    [Fact]
    public void Build_NoLines_ReturnsThreeEmptyGroups()
    {
        PackingListView view = GetPackingListUseCase.Build(new PackingListSource { EventId = Guid.NewGuid(), EventName = "Empty", Lines = [] });

        Assert.Equal(3, view.Groups.Count);
        Assert.All(view.Groups, group => Assert.Empty(group.Lines));
        Assert.Equal((0, 0, 0), (view.ShortageCount, view.MissingEquipmentCount, view.UnfinishedProductCount));
    }

    [Fact]
    public void ToResponse_SplitsByKindAndExposesNoFeeOrCostField()
    {
        PackingListView view = GetPackingListUseCase.Build(new PackingListSource
        {
            EventId = Guid.NewGuid(),
            EventName = "Pier market",
            Lines =
            [
                Line(PackingItemKind.Product, "Tray", planned: 1, allocated: 1, packed: 0, eligible: 1, isChecked: false),
                Line(PackingItemKind.Equipment, "Tent", planned: 1, allocated: 0, packed: 0, eligible: 0, isChecked: true),
            ],
        });

        PackingListResponse response = PackingListContractMapper.ToResponse(view);

        Assert.Equal("Product", Assert.Single(response.Products).Kind);
        Assert.Empty(response.Consumables);
        Assert.Equal("Equipment", Assert.Single(response.Equipment).Kind);
        string[] names =
        [
            .. typeof(PackingListResponse).GetProperties().Select(property => property.Name),
            .. typeof(PackingListLineResponse).GetProperties().Select(property => property.Name),
        ];
        Assert.DoesNotContain(names, name => s_ownerOnlyNameParts.Any(part => name.Contains(part, StringComparison.OrdinalIgnoreCase)));
    }

    [Fact]
    public void ToResponse_NullView_Throws()
    {
        Assert.Throws<ArgumentNullException>(() => PackingListContractMapper.ToResponse(null!));
    }

    [Fact]
    public void Constructor_NullReader_Throws()
    {
        Assert.Throws<ArgumentNullException>(() => new GetPackingListUseCase(null!));
    }

    private static PackingListSourceLine Line(PackingItemKind kind, string label, int planned, int allocated, int packed, int eligible, bool isChecked) =>
        new()
        {
            Input = new PackingListLineInput(Guid.NewGuid(), kind, planned, allocated, packed, eligible, isChecked),
            Label = label,
        };

    private sealed class FakeReader : IPackingListReader
    {
        private readonly PackingListSource? _source;

        public FakeReader(PackingListSource? source)
        {
            _source = source;
        }

        public Guid ReceivedEventId { get; private set; }

        public CancellationToken ReceivedToken { get; private set; }

        public Task<PackingListSource?> GetSourceAsync(Guid eventId, CancellationToken cancellationToken)
        {
            ReceivedEventId = eventId;
            ReceivedToken = cancellationToken;
            return Task.FromResult(_source);
        }
    }
}
