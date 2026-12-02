using Microsoft.EntityFrameworkCore;
using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.Markets;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Inventory;
using PenguinPlank.Domain.Markets;
using PenguinPlank.Infrastructure.Markets;
using PenguinPlank.Infrastructure.Persistence;
using PenguinPlank.Infrastructure.Persistence.Concurrency;

namespace IntegrationTests.Persistence;

/// <summary>
/// Integration tests for <see cref="EfEventStore"/> on SQL Server: the Event and its one Event Location are saved
/// atomically, the reader hides fees from Staff, and the schema refuses a second Event Location for the same
/// Event (requirements 6.4, 6.12, 17.2).
/// </summary>
public sealed class EventStoreIntegrationTests : IClassFixture<SqlServerDatabaseFixture>
{
    private static readonly TimeZoneInfo s_zone = TimeZoneInfo.FindSystemTimeZoneById(LocalDateConverter.BusinessTimeZoneId);

    private readonly SqlServerDatabaseFixture _fixture;

    public EventStoreIntegrationTests(SqlServerDatabaseFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task CreateEventAsync_DuplicateLocationCode_SavesNeitherEventNorLocationAsync()
    {
        string takenCode = $"EVT-TAKEN{Guid.NewGuid():N}"[..20];
        await using (PenguinPlankDbContext seed = _fixture.CreateContext())
        {
            seed.Locations.Add(new Location { Id = Guid.NewGuid(), LocationCode = takenCode, Name = "Taken", Type = LocationType.Workshop });
            await seed.SaveChangesAsync();
        }

        await using PenguinPlankDbContext context = _fixture.CreateContext();
        EfEventStore store = NewStore(context);
        NewEventRecord record = NewRecord(takenCode);

        await Assert.ThrowsAsync<DbUpdateException>(() => store.CreateEventAsync(record, CancellationToken.None));

        await using PenguinPlankDbContext verify = _fixture.CreateContext();
        Assert.False(await verify.Events.AnyAsync(candidate => candidate.Id == record.EventId));
        Assert.False(await verify.Locations.AnyAsync(candidate => candidate.Id == record.LocationId));
    }

    [Fact]
    public async Task CreateEventAsync_ValidRecord_SavesEventAndLinkedLocationTogetherAsync()
    {
        await using PenguinPlankDbContext context = _fixture.CreateContext();
        NewEventRecord record = NewRecord($"EVT-{Guid.NewGuid():N}"[..16]);

        await NewStore(context).CreateEventAsync(record, CancellationToken.None);

        await using PenguinPlankDbContext verify = _fixture.CreateContext();
        Assert.Equal("Planned", (await verify.Events.SingleAsync(candidate => candidate.Id == record.EventId)).Status);
        Location location = await verify.Locations.SingleAsync(candidate => candidate.Id == record.LocationId);
        Assert.Equal(record.EventId, location.EventId);
        Assert.Equal(LocationType.Event, location.Type);
    }

    [Fact]
    public async Task Locations_SecondEventLocationForSameEvent_IsRejectedByTheDatabaseAsync()
    {
        await using PenguinPlankDbContext context = _fixture.CreateContext();
        NewEventRecord record = NewRecord($"EVT-{Guid.NewGuid():N}"[..16]);
        await NewStore(context).CreateEventAsync(record, CancellationToken.None);

        await using PenguinPlankDbContext second = _fixture.CreateContext();
        second.Locations.Add(new Location
        {
            Id = Guid.NewGuid(),
            LocationCode = $"EVT-{Guid.NewGuid():N}"[..16],
            Name = "Second",
            Type = LocationType.Event,
            EventId = record.EventId,
        });

        await Assert.ThrowsAsync<DbUpdateException>(() => second.SaveChangesAsync());
    }

    [Fact]
    public async Task Reader_StaffActor_ReturnsNullFeesWhileOwnerSeesThemAsync()
    {
        await using PenguinPlankDbContext context = _fixture.CreateContext();
        NewEventRecord record = NewRecord($"EVT-{Guid.NewGuid():N}"[..16]);
        await NewStore(context).CreateEventAsync(record, CancellationToken.None);

        await using PenguinPlankDbContext readContext = _fixture.CreateContext();
        var reader = new EfEventReader(readContext, s_zone);
        EventView? asStaff = await reader.GetAsync(record.EventId, new ActorContext(Guid.NewGuid(), Role.Staff), CancellationToken.None);
        EventView? asOwner = await reader.GetAsync(record.EventId, new ActorContext(Guid.NewGuid(), Role.Owner), CancellationToken.None);

        Assert.NotNull(asStaff);
        Assert.Null(asStaff.ApplicationFee);
        Assert.Null(asStaff.BoothFee);
        Assert.Equal(12.5m, asOwner!.ApplicationFee);
        Assert.Equal(80m, asOwner.BoothFee);
        Assert.Equal(record.LocationCode, asOwner.LocationCode);
        Assert.Equal(new DateTime(2030, 3, 9, 9, 0, 0), asOwner.Start);
    }

    private static EfEventStore NewStore(PenguinPlankDbContext context) =>
        new(context, new EfConcurrentUpdateExecutor(context));

    private static NewEventRecord NewRecord(string locationCode)
    {
        var details = EventDetailsPolicy.Resolve(new EventDetailsDraft(
            "Persisted Market",
            "Pier 39",
            null,
            LocalDateConverter.BusinessTimeZoneId,
            new DateTime(2030, 3, 9, 9, 0, 0),
            new DateTime(2030, 3, 9, 17, 0, 0),
            null,
            null,
            null,
            12.5m,
            80m,
            null,
            null,
            null)).Value;
        return new NewEventRecord
        {
            EventId = Guid.NewGuid(),
            LocationId = Guid.NewGuid(),
            LocationCode = locationCode,
            Details = details,
            Status = EventStatus.Planned,
            CreatedAtUtc = DateTimeOffset.UtcNow,
        };
    }
}
