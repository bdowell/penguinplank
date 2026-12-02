using System.Text.Json;
using PenguinPlank.Api.Endpoints;
using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.Common;
using PenguinPlank.Application.Markets;
using PenguinPlank.Contracts.Markets;
using PenguinPlank.Domain.Markets;

namespace UnitTests.Markets;

/// <summary>
/// Unit tests for <see cref="EventContractMapper"/>: the Staff projection omits the Owner-only fees, a time with
/// an offset is refused, and list query parsing (requirements 6.5, 6.11, 6.12).
/// </summary>
public sealed class EventContractMapperTests
{
    private static readonly JsonSerializerOptions s_webJson = new(JsonSerializerDefaults.Web);

    private static EventView ViewWithFees() => new()
    {
        EventId = Guid.NewGuid(),
        Name = "Spring Market",
        Venue = "Pier 39",
        Timezone = "America/Los_Angeles",
        Start = new DateTime(2026, 5, 2, 9, 0, 0),
        End = new DateTime(2026, 5, 2, 17, 0, 0),
        Status = EventStatus.Planned,
        PublicationState = "Draft",
        ApplicationFee = 12.5m,
        BoothFee = 80m,
        CreatedAtUtc = DateTimeOffset.UnixEpoch,
        ETagToken = "\"AAAAAAAAB9E=\"",
    };

    [Fact]
    public void ToResponse_StaffRole_OmitsFeesEvenWhenViewCarriesThem()
    {
        EventResponse response = EventContractMapper.ToResponse(ViewWithFees(), Role.Staff);

        string json = JsonSerializer.Serialize(response, s_webJson);
        Assert.Null(response.ApplicationFee);
        Assert.Null(response.BoothFee);
        Assert.DoesNotContain("applicationFee", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("boothFee", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("12.5", json, StringComparison.Ordinal);
    }

    [Fact]
    public void ToResponse_OwnerRole_IncludesFees()
    {
        EventResponse response = EventContractMapper.ToResponse(ViewWithFees(), Role.Owner);

        Assert.Equal(12.5m, response.ApplicationFee);
        Assert.Equal(80m, response.BoothFee);
        Assert.Equal("Planned", response.Status);
    }

    [Theory]
    [InlineData(DateTimeKind.Utc)]
    [InlineData(DateTimeKind.Local)]
    public void ToDraft_TimeWithOffsetOrUtcMarker_IsRefused(DateTimeKind kind)
    {
        var contract = new EventContract { Start = new DateTime(2026, 5, 2, 9, 0, 0, kind) };

        Assert.Throws<CatalogContractFormatException>(() => EventContractMapper.ToDraft(contract));
    }

    [Fact]
    public void ToDraft_LocalTimes_PassThroughUnchanged()
    {
        var start = new DateTime(2026, 5, 2, 9, 0, 0, DateTimeKind.Unspecified);

        EventDetailsDraft draft = EventContractMapper.ToDraft(new EventContract { Name = "n", Start = start });

        Assert.Equal(start, draft.Start);
        Assert.Equal("n", draft.Name);
    }

    [Fact]
    public void ToQuery_NoArguments_UsesDefaults()
    {
        EventQuery query = EventContractMapper.ToQuery(null, null, null, null, null, null, desc: false);

        Assert.Null(query.Status);
        Assert.Equal(EventSortField.Start, query.SortField);
        Assert.Equal(PageRequest.DefaultPageSize, query.Page.EffectivePageSize);
    }

    [Fact]
    public void ToQuery_PageSizeAboveMaximum_ClampsToMaximum()
    {
        EventQuery query = EventContractMapper.ToQuery("applied", null, null, 2, 5000, "name", desc: true);

        Assert.Equal(EventStatus.Applied, query.Status);
        Assert.Equal(EventSortField.Name, query.SortField);
        Assert.True(query.Descending);
        Assert.Equal(PageRequest.MaximumPageSize, query.Page.EffectivePageSize);
        Assert.Equal(2, query.Page.EffectivePageNumber);
    }

    [Fact]
    public void ToQuery_UnknownStatus_IsRefused()
    {
        Assert.Throws<CatalogContractFormatException>(
            () => EventContractMapper.ToQuery("Bogus", null, null, null, null, null, desc: false));
    }

    [Fact]
    public void ToQuery_UnknownSort_IsRefused()
    {
        Assert.Throws<CatalogContractFormatException>(
            () => EventContractMapper.ToQuery(null, null, null, null, null, "venue", desc: false));
    }

    [Fact]
    public void ToQuery_RangeOutOfOrder_IsRefused()
    {
        Assert.Throws<CatalogContractFormatException>(
            () => EventContractMapper.ToQuery(null, new DateOnly(2026, 6, 1), new DateOnly(2026, 5, 1), null, null, null, desc: false));
    }
}
