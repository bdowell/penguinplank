using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Markets;

namespace UnitTests.Markets;

/// <summary>
/// Unit tests for <see cref="EventDetailsPolicy"/>, <see cref="EventLocationCodePolicy"/>,
/// <see cref="EventStatusNames"/> and the wall-clock helpers of <see cref="LocalDateConverter"/>
/// (requirements 6.1, 6.2, 6.4, 6.5).
/// </summary>
public sealed class EventDetailsPolicyTests
{
    private const string LosAngeles = "America/Los_Angeles";

    private static readonly TimeZoneInfo s_losAngeles = TimeZoneInfo.FindSystemTimeZoneById(LosAngeles);

    private static EventDetailsDraft ValidDraft() => new(
        Name: "  Spring Market ",
        Venue: "Pier 39",
        Address: null,
        Timezone: LosAngeles,
        Start: new DateTime(2026, 5, 2, 9, 0, 0, DateTimeKind.Unspecified),
        End: new DateTime(2026, 5, 2, 17, 0, 0, DateTimeKind.Unspecified),
        Setup: new DateTime(2026, 5, 2, 7, 0, 0, DateTimeKind.Unspecified),
        LoadOut: new DateTime(2026, 5, 2, 18, 0, 0, DateTimeKind.Unspecified),
        ApplicationStatus: " Accepted ",
        ApplicationFee: 25.123456m,
        BoothFee: 100m,
        Notes: null,
        InternalDescription: "internal",
        PublicDescription: "public");

    [Fact]
    public void Resolve_ValidDraft_TrimsRoundsAndResolvesTimesInEventZone()
    {
        Result<EventDetails> result = EventDetailsPolicy.Resolve(ValidDraft());

        Assert.True(result.IsSuccess);
        EventDetails details = result.Value;
        Assert.Equal("Spring Market", details.Name);
        Assert.Equal("Accepted", details.ApplicationStatus);
        Assert.Equal(25.1235m, details.ApplicationFee);
        Assert.Equal(new DateTimeOffset(2026, 5, 2, 9, 0, 0, TimeSpan.FromHours(-7)), details.Start);
        Assert.Equal(TimeSpan.FromHours(-7), details.Start.Offset);
        Assert.Equal("internal", details.InternalDescription);
        Assert.Equal("public", details.PublicDescription);
    }

    [Fact]
    public void Resolve_WinterDate_UsesStandardOffset()
    {
        EventDetailsDraft draft = ValidDraft() with
        {
            Start = new DateTime(2026, 12, 5, 9, 0, 0),
            End = new DateTime(2026, 12, 5, 17, 0, 0),
            Setup = null,
            LoadOut = null,
        };

        Result<EventDetails> result = EventDetailsPolicy.Resolve(draft);

        Assert.Equal(TimeSpan.FromHours(-8), result.Value.Start.Offset);
    }

    [Fact]
    public void Resolve_EventSpanningSpringForward_ChangesOffsetAndLosesAnHour()
    {
        // 2026-03-08 02:00 to 03:00 does not exist in Los Angeles.
        EventDetailsDraft draft = ValidDraft() with
        {
            Start = new DateTime(2026, 3, 7, 20, 0, 0),
            End = new DateTime(2026, 3, 8, 12, 0, 0),
            Setup = null,
            LoadOut = null,
        };

        Result<EventDetails> result = EventDetailsPolicy.Resolve(draft);

        Assert.Equal(TimeSpan.FromHours(-8), result.Value.Start.Offset);
        Assert.Equal(TimeSpan.FromHours(-7), result.Value.End.Offset);
        // 16 wall-clock hours, minus the hour skipped by the spring-forward change.
        Assert.Equal(TimeSpan.FromHours(15), result.Value.End - result.Value.Start);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Resolve_MissingName_ReturnsValidation(string? name)
    {
        Result<EventDetails> result = EventDetailsPolicy.Resolve(ValidDraft() with { Name = name });

        Assert.Equal(ErrorCode.Validation, result.Error.Code);
    }

    [Fact]
    public void Resolve_MissingVenue_ReturnsValidation()
    {
        Assert.Equal(ErrorCode.Validation, EventDetailsPolicy.Resolve(ValidDraft() with { Venue = " " }).Error.Code);
    }

    [Fact]
    public void Resolve_MissingTimezone_ReturnsValidation()
    {
        Assert.Equal(ErrorCode.Validation, EventDetailsPolicy.Resolve(ValidDraft() with { Timezone = null }).Error.Code);
    }

    [Fact]
    public void Resolve_UnknownTimezone_ReturnsValidation()
    {
        Result<EventDetails> result = EventDetailsPolicy.Resolve(ValidDraft() with { Timezone = "Mars/Olympus" });

        Assert.Equal(ErrorCode.Validation, result.Error.Code);
    }

    [Fact]
    public void Resolve_MissingStartOrEnd_ReturnsValidation()
    {
        Assert.Equal(ErrorCode.Validation, EventDetailsPolicy.Resolve(ValidDraft() with { Start = null }).Error.Code);
        Assert.Equal(ErrorCode.Validation, EventDetailsPolicy.Resolve(ValidDraft() with { End = null }).Error.Code);
    }

    [Fact]
    public void Resolve_EndBeforeStart_ReturnsValidation()
    {
        EventDetailsDraft draft = ValidDraft() with { End = new DateTime(2026, 5, 2, 8, 59, 0), LoadOut = null };

        Assert.Equal(ErrorCode.Validation, EventDetailsPolicy.Resolve(draft).Error.Code);
    }

    [Fact]
    public void Resolve_SetupAfterStart_ReturnsValidation()
    {
        EventDetailsDraft draft = ValidDraft() with { Setup = new DateTime(2026, 5, 2, 9, 1, 0) };

        Assert.Equal(ErrorCode.Validation, EventDetailsPolicy.Resolve(draft).Error.Code);
    }

    [Fact]
    public void Resolve_LoadOutBeforeEnd_ReturnsValidation()
    {
        EventDetailsDraft draft = ValidDraft() with { LoadOut = new DateTime(2026, 5, 2, 16, 59, 0) };

        Assert.Equal(ErrorCode.Validation, EventDetailsPolicy.Resolve(draft).Error.Code);
    }

    [Fact]
    public void Resolve_NegativeFee_ReturnsValidation()
    {
        Assert.Equal(ErrorCode.Validation, EventDetailsPolicy.Resolve(ValidDraft() with { BoothFee = -0.01m }).Error.Code);
    }

    [Fact]
    public void Resolve_NameTooLong_ReturnsValidation()
    {
        EventDetailsDraft draft = ValidDraft() with { Name = new string('x', EventDetailsPolicy.MaximumNameLength + 1) };

        Assert.Equal(ErrorCode.Validation, EventDetailsPolicy.Resolve(draft).Error.Code);
    }

    [Fact]
    public void ToStoredInstant_TimeInsideSpringForwardGap_MovesToFirstValidMinute()
    {
        DateTimeOffset instant = LocalDateConverter.ToStoredInstant(new DateTime(2026, 3, 8, 2, 30, 0), s_losAngeles);

        Assert.Equal(new DateTimeOffset(2026, 3, 8, 3, 0, 0, TimeSpan.FromHours(-7)), instant);
    }

    [Theory]
    [InlineData(2026, 3, 8, 1, 59)]
    [InlineData(2026, 3, 8, 3, 0)]
    [InlineData(2026, 11, 1, 0, 59)]
    [InlineData(2026, 11, 1, 2, 0)]
    [InlineData(2026, 7, 4, 12, 0)]
    public void ToLocalDateTime_AfterToStoredInstant_RoundTripsWallClock(int year, int month, int day, int hour, int minute)
    {
        var wallClock = new DateTime(year, month, day, hour, minute, 0, DateTimeKind.Unspecified);

        DateTimeOffset stored = LocalDateConverter.ToStoredInstant(wallClock, s_losAngeles);

        Assert.Equal(wallClock, LocalDateConverter.ToLocalDateTime(stored, s_losAngeles));
    }

    [Fact]
    public void ForEvent_SameEvent_ReturnsSameCodeAndDifferentEventsDiffer()
    {
        var first = Guid.CreateVersion7();
        var second = Guid.CreateVersion7();

        string code = EventLocationCodePolicy.ForEvent(first);

        Assert.StartsWith(EventLocationCodePolicy.Prefix, code, StringComparison.Ordinal);
        Assert.Equal(code, EventLocationCodePolicy.ForEvent(first));
        Assert.NotEqual(code, EventLocationCodePolicy.ForEvent(second));
    }

    [Theory]
    [InlineData("InProgress", true, EventStatus.InProgress)]
    [InlineData(" accepted ", true, EventStatus.Accepted)]
    [InlineData("3", false, EventStatus.Planned)]
    [InlineData("-1", false, EventStatus.Planned)]
    [InlineData("Bogus", false, EventStatus.Planned)]
    [InlineData(null, false, EventStatus.Planned)]
    public void TryParse_Name_ParsesOnlyDefinedNames(string? value, bool expected, EventStatus expectedStatus)
    {
        bool parsed = EventStatusNames.TryParse(value, out EventStatus status);

        Assert.Equal(expected, parsed);
        Assert.Equal(expectedStatus, status);
    }

    [Fact]
    public void FromStored_UnknownPhaseALabel_ReadsAsPlanned()
    {
        Assert.Equal(EventStatus.Planned, EventStatusNames.FromStored("Tentative"));
        Assert.Equal(EventStatus.Closed, EventStatusNames.FromStored(EventStatusNames.ToStored(EventStatus.Closed)));
    }
}
