using PenguinPlank.Api.Endpoints;
using PenguinPlank.Application.Common;
using PenguinPlank.Application.Production;
using PenguinPlank.Contracts.Production;
using PenguinPlank.Domain.Common;

namespace UnitTests.Production;

/// <summary>
/// Unit tests for the pure parts of the production batch read side: sort-field parsing, the target-date range,
/// the list query binding, and the Staff-safe response mapping (requirements 3.9, 4.12, 15.2, 15.7).
/// </summary>
public sealed class ProductionBatchQueryTests
{
    private static readonly TimeZoneInfo s_zone = TimeZoneInfo.FindSystemTimeZoneById(LocalDateConverter.BusinessTimeZoneId);

    [Theory]
    [InlineData(null, ProductionBatchSortField.TargetDate)]
    [InlineData("  ", ProductionBatchSortField.TargetDate)]
    [InlineData("priority", ProductionBatchSortField.Priority)]
    [InlineData(" STATUS ", ProductionBatchSortField.Status)]
    [InlineData("createdAt", ProductionBatchSortField.CreatedAt)]
    public void TryParse_KnownOrBlankName_ResolvesField(string? value, ProductionBatchSortField expected)
    {
        bool parsed = ProductionBatchSorting.TryParse(value, out ProductionBatchSortField field);

        Assert.True(parsed);
        Assert.Equal(expected, field);
    }

    [Theory]
    [InlineData("name")]
    [InlineData("1")]
    [InlineData("99")]
    public void TryParse_UnknownNameOrNumber_IsRejected(string value)
    {
        Assert.False(ProductionBatchSorting.TryParse(value, out _));
    }

    [Fact]
    public void ToStoredBounds_FromAndTo_AreLocalDayStartAndNextDayStart()
    {
        var range = new TargetDateRange(new DateOnly(2026, 3, 7), new DateOnly(2026, 3, 8));

        StoredDateBounds bounds = range.ToStoredBounds(s_zone);

        // The range spans the spring-forward day, so the offsets differ across the bounds.
        Assert.Equal(new DateTimeOffset(2026, 3, 7, 0, 0, 0, TimeSpan.FromHours(-8)), bounds.InclusiveStart);
        Assert.Equal(new DateTimeOffset(2026, 3, 9, 0, 0, 0, TimeSpan.FromHours(-7)), bounds.ExclusiveEnd);
    }

    [Fact]
    public void ToStoredBounds_OpenEnds_StayOpen()
    {
        StoredDateBounds bounds = new TargetDateRange(null, DateOnly.MaxValue).ToStoredBounds(s_zone);

        Assert.Null(bounds.InclusiveStart);
        Assert.Null(bounds.ExclusiveEnd);
    }

    [Fact]
    public void IsOrdered_FromAfterTo_IsFalse()
    {
        Assert.False(new TargetDateRange(new DateOnly(2026, 5, 2), new DateOnly(2026, 5, 1)).IsOrdered);
        Assert.True(new TargetDateRange(new DateOnly(2026, 5, 1), new DateOnly(2026, 5, 1)).IsOrdered);
        Assert.True(TargetDateRange.Unbounded.IsOrdered);
    }

    [Fact]
    public void ToQuery_NothingSupplied_UsesDefaultsAndDefaultPaging()
    {
        ProductionBatchQuery query = ProductionBatchContractMapper.ToQuery(null, null, null, null, null, null, null, null, desc: false);

        Assert.Null(query.Status);
        Assert.Equal(ProductionBatchSortField.TargetDate, query.SortField);
        Assert.Equal(PageRequest.DefaultPageSize, query.Page.EffectivePageSize);
        Assert.Equal(PageRequest.MinimumPageNumber, query.Page.EffectivePageNumber);
    }

    [Fact]
    public void ToQuery_FiltersAndOversizedPage_AreCarriedAndClamped()
    {
        Guid variantId = Guid.NewGuid();

        ProductionBatchQuery query = ProductionBatchContractMapper.ToQuery(
            " InProgress ",
            3,
            new DateOnly(2026, 1, 1),
            new DateOnly(2026, 1, 31),
            variantId,
            page: 2,
            pageSize: 10_000,
            sort: "priority",
            desc: true);

        Assert.Equal("InProgress", query.Status);
        Assert.Equal(3, query.Priority);
        Assert.Equal(new DateOnly(2026, 1, 31), query.TargetDates.To);
        Assert.Equal(variantId, query.VariantId);
        Assert.Equal(ProductionBatchSortField.Priority, query.SortField);
        Assert.True(query.Descending);
        Assert.Equal(PageRequest.MaximumPageSize, query.Page.EffectivePageSize);
        Assert.Equal(2, query.Page.EffectivePageNumber);
    }

    [Fact]
    public void ToQuery_UnknownSortField_ThrowsFormatException()
    {
        Assert.Throws<CatalogContractFormatException>(() =>
            ProductionBatchContractMapper.ToQuery(null, null, null, null, null, null, null, "cost", desc: false));
    }

    [Fact]
    public void ToQuery_FromAfterTo_ThrowsFormatException()
    {
        Assert.Throws<CatalogContractFormatException>(() =>
            ProductionBatchContractMapper.ToQuery(
                null,
                null,
                new DateOnly(2026, 2, 2),
                new DateOnly(2026, 2, 1),
                null,
                null,
                null,
                null,
                desc: false));
    }

    [Fact]
    public void ToResponse_DetailView_CopiesBatchLineAndReworkScrapFields()
    {
        Guid parentId = Guid.NewGuid();
        Guid sublotId = Guid.NewGuid();
        var view = new ProductionBatchDetailView
        {
            BatchId = Guid.NewGuid(),
            WorkflowId = Guid.NewGuid(),
            Status = "Completed",
            Priority = 2,
            TargetDate = new DateOnly(2026, 4, 1),
            PlannedQuantity = 10,
            CompletedQuantity = 6,
            CreatedAtUtc = DateTimeOffset.UnixEpoch,
            ETagToken = "\"abc\"",
            Lines =
            [
                new ProductionBatchLineView
                {
                    LineId = sublotId,
                    ParentLineId = parentId,
                    VariantId = Guid.NewGuid(),
                    PlannedQuantity = 10,
                    AcceptedQuantity = 6,
                    ReworkQuantity = 3,
                    ScrapQuantity = 1,
                    ScrapReason = "Knot split",
                    ETagToken = "\"line\"",
                },
            ],
        };

        ProductionBatchDetailResponse response = ProductionBatchContractMapper.ToResponse(view);

        Assert.Equal(view.BatchId, response.BatchId);
        Assert.Equal("\"abc\"", response.ETag);
        Assert.Equal(new DateOnly(2026, 4, 1), response.TargetDate);
        ProductionBatchLineResponse line = Assert.Single(response.Lines);
        Assert.Equal(parentId, line.ParentLineId);
        Assert.Equal(3, line.ReworkQuantity);
        Assert.Equal(1, line.ScrapQuantity);
        Assert.Equal("Knot split", line.ScrapReason);
        Assert.Equal("\"line\"", line.ETag);
    }

    [Fact]
    public void Responses_ExposeNoCostField()
    {
        Type[] responseTypes =
        [
            typeof(ProductionBatchResponse),
            typeof(ProductionBatchDetailResponse),
            typeof(ProductionBatchLineResponse),
            typeof(StageHistoryEntryResponse),
        ];

        string[] names = [.. responseTypes.SelectMany(type => type.GetProperties()).Select(property => property.Name)];

        Assert.DoesNotContain(names, name =>
            name.Contains("Cost", StringComparison.OrdinalIgnoreCase)
            || name.Contains("Margin", StringComparison.OrdinalIgnoreCase)
            || name.Contains("Price", StringComparison.OrdinalIgnoreCase));
    }
}
