using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.Catalog;
using PenguinPlank.Application.Catalog.Persistence;
using PenguinPlank.Application.Catalog.UseCases;
using PenguinPlank.Domain.Common;

namespace UnitTests.Catalog.UseCases;

/// <summary>
/// Use-case behavior of <see cref="UpdatePieceUseCase"/> with a hand-written store and an injected
/// clock: an accepted edit is committed under the caller's version and audited, and each rejection
/// (invalid dimension, unreadable or stale version, unknown or archived piece) returns a typed
/// failure that records no audit entry (requirements R01 §1.3, §1.8; A4 §6.5, §6.6).
/// </summary>
public sealed class UpdatePieceUseCaseTests
{
    private static readonly Guid s_pieceId = new("99999999-9999-9999-9999-999999999999");
    private static readonly ActorContext s_actor = new(new Guid("88888888-8888-8888-8888-888888888888"), Role.Staff);

    private readonly FakePieceEditStore _store = new();
    private readonly RecordingAuditSink _auditSink = new();
    private readonly MutableTimeProvider _timeProvider = new(CatalogUseCaseFakes.FixedNow);

    private UpdatePieceUseCase CreateUseCase() => new(_store, _auditSink, _timeProvider);

    private static UpdatePieceRequest Request(string expectedVersion, Dimensions? dimensions = null) =>
        new()
        {
            PieceId = s_pieceId,
            ExpectedVersion = expectedVersion,
            Finish = "Oil",
            Story = "Cut from one slab.",
            Status = "Ready",
            Dimensions = dimensions,
        };

    [Fact]
    public async Task ExecuteAsync_ActivePieceCurrentVersion_CommitsEditWithClockInstantAndAuditsAsync()
    {
        _store.Facts = new PieceEditFacts { IsActive = true };
        string eTag = ETag.Encode([1, 2, 3, 4, 5, 6, 7, 8]);

        Result result = await CreateUseCase().ExecuteAsync(Request(eTag), s_actor, CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal(s_pieceId, _store.SavedRequest?.PieceId);
        Assert.Equal("Cut from one slab.", _store.SavedRequest?.Story);
        Assert.Equal(new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 }, _store.SavedRowVersion);
        Assert.Equal(CatalogUseCaseFakes.FixedNow, _store.SavedAtUtc);
        Assert.Single(_auditSink.Entries);
    }

    [Fact]
    public async Task ExecuteAsync_StoreReportsStaleVersion_ReturnsStaleFailureAndRecordsNoAuditAsync()
    {
        _store.Facts = new PieceEditFacts { IsActive = true };
        _store.SaveResult = Result.Failure(ErrorCode.StaleVersion, "stale");
        string eTag = ETag.Encode([1, 2, 3, 4, 5, 6, 7, 8]);

        Result result = await CreateUseCase().ExecuteAsync(Request(eTag), s_actor, CancellationToken.None);

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorCode.StaleVersion, result.Error.Code);
        Assert.Empty(_auditSink.Entries);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not a version")]
    public async Task ExecuteAsync_UnreadableVersion_ReturnsStaleFailureWithoutTouchingStoreAsync(string eTag)
    {
        _store.Facts = new PieceEditFacts { IsActive = true };

        Result result = await CreateUseCase().ExecuteAsync(Request(eTag), s_actor, CancellationToken.None);

        Assert.Equal(ErrorCode.StaleVersion, result.Error.Code);
        Assert.Null(_store.SavedRequest);
        Assert.Empty(_auditSink.Entries);
    }

    [Fact]
    public async Task ExecuteAsync_ArchivedPiece_IsRejectedWithoutSavingAsync()
    {
        _store.Facts = new PieceEditFacts { IsActive = false };
        string eTag = ETag.Encode([1, 2, 3, 4, 5, 6, 7, 8]);

        Result result = await CreateUseCase().ExecuteAsync(Request(eTag), s_actor, CancellationToken.None);

        Assert.True(result.IsFailure);
        Assert.Null(_store.SavedRequest);
        Assert.Empty(_auditSink.Entries);
    }

    [Fact]
    public async Task ExecuteAsync_UnknownPiece_ReturnsValidationFailureAsync()
    {
        _store.Facts = null;
        string eTag = ETag.Encode([1, 2, 3, 4, 5, 6, 7, 8]);

        Result result = await CreateUseCase().ExecuteAsync(Request(eTag), s_actor, CancellationToken.None);

        Assert.Equal(ErrorCode.Validation, result.Error.Code);
        Assert.Null(_store.SavedRequest);
    }

    [Fact]
    public async Task ExecuteAsync_DimensionWithoutUnit_IsRejectedBeforeLoadingAsync()
    {
        _store.Facts = new PieceEditFacts { IsActive = true };
        string eTag = ETag.Encode([1, 2, 3, 4, 5, 6, 7, 8]);

        Result result = await CreateUseCase().ExecuteAsync(
            Request(eTag, new Dimensions { Length = 10m, Unit = null }),
            s_actor,
            CancellationToken.None);

        Assert.Equal(ErrorCode.InvalidDimension, result.Error.Code);
        Assert.Equal(0, _store.FactsCalls);
        Assert.Null(_store.SavedRequest);
    }

    private sealed class FakePieceEditStore : IPieceEditStore
    {
        public PieceEditFacts? Facts { get; set; }

        public Result SaveResult { get; set; } = Result.Success();

        public int FactsCalls { get; private set; }

        public UpdatePieceRequest? SavedRequest { get; private set; }

        public byte[]? SavedRowVersion { get; private set; }

        public DateTimeOffset? SavedAtUtc { get; private set; }

        public Task<PieceEditFacts?> GetPieceEditFactsAsync(Guid pieceId, CancellationToken cancellationToken)
        {
            FactsCalls++;
            return Task.FromResult(Facts);
        }

        public Task<Result> SaveEditAsync(
            UpdatePieceRequest request,
            byte[] expectedRowVersion,
            DateTimeOffset updatedAtUtc,
            CancellationToken cancellationToken)
        {
            SavedRequest = request;
            SavedRowVersion = expectedRowVersion;
            SavedAtUtc = updatedAtUtc;
            return Task.FromResult(SaveResult);
        }
    }
}
