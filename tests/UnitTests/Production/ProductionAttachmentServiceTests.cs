using System.Text;
using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.Production;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Production;

namespace PenguinPlank.UnitTests.Production;

/// <summary>Uploads are owner-only, validated before anything is stored, and leave no file behind when they fail.</summary>
public sealed class ProductionAttachmentServiceTests
{
    private static readonly ActorContext s_owner = new(Guid.NewGuid(), Role.Owner);
    private static readonly ActorContext s_staff = new(Guid.NewGuid(), Role.Staff);
    private static readonly AttachmentPlacement s_design = new(AttachmentKind.Design, Guid.NewGuid(), null, Guid.NewGuid());
    private static readonly byte[] s_c2d = Encoding.ASCII.GetBytes("SQLite format 3\0rest of file");
    private readonly FakeStore _store = new();
    private readonly FakeFiles _files = new();

    [Fact]
    public async Task CreateAsync_Owner_StoresTheFileThenTheRecordAsync()
    {
        Result<Guid> created = await Service().CreateAsync(s_design, "Body cutout", Upload("body.c2d", s_c2d), s_owner, CancellationToken.None);

        Assert.True(created.IsSuccess);
        (ProductionAttachment attachment, ProductionAttachmentVersion version) = Assert.Single(_store.Added);
        Assert.Equal(("Body cutout", 1, "body.c2d"), (attachment.Title, version.VersionNumber, version.FileName));
        Assert.Equal(s_owner.UserId, version.UploadedByUserId);
        Assert.Equal(version.StorageKey, Assert.Single(_files.Saved));
        Assert.Empty(_files.Deleted);
    }

    [Fact]
    public async Task Commands_Staff_AreForbiddenAndStoreNothingAsync()
    {
        ProductionAttachmentService service = Service();

        Result<Guid> created = await service.CreateAsync(s_design, "Body cutout", Upload("body.c2d", s_c2d), s_staff, CancellationToken.None);
        Result replaced = await service.AddVersionAsync(Guid.NewGuid(), "\"AAAAAAAAAAA=\"", Upload("body.c2d", s_c2d), s_staff, CancellationToken.None);
        Result renamed = await service.UpdateAsync(Guid.NewGuid(), "\"AAAAAAAAAAA=\"", "New", null, s_staff, CancellationToken.None);
        Result assigned = await service.AssignAsync(Guid.NewGuid(), Guid.NewGuid(), null, s_staff, CancellationToken.None);
        Result<int> assignedAll = await service.AssignCurrentAsync(Guid.NewGuid(), s_staff, CancellationToken.None);

        Assert.All([created.Error.Code, replaced.Error.Code, renamed.Error.Code, assigned.Error.Code, assignedAll.Error.Code], code => Assert.Equal(ErrorCode.Forbidden, code));
        Assert.Empty(_files.Saved);
        Assert.Empty(_store.Added);
    }

    [Fact]
    public async Task CreateAsync_InvalidFile_IsRejectedBeforeAnythingIsStoredAsync()
    {
        Result<Guid> created = await Service().CreateAsync(s_design, "Body cutout", Upload("body.nc", Encoding.ASCII.GetBytes("G0 X0")), s_owner, CancellationToken.None);

        Assert.Equal(ErrorCode.Validation, created.Error.Code);
        Assert.Empty(_files.Saved);
        Assert.Empty(_store.Added);
    }

    [Fact]
    public async Task CreateAsync_RecordSaveFails_DeletesTheStoredFileAsync()
    {
        _store.FailAdd = true;

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            Service().CreateAsync(s_design, "Body cutout", Upload("body.c2d", s_c2d), s_owner, CancellationToken.None));

        Assert.Equal(_files.Saved, _files.Deleted);
    }

    [Fact]
    public async Task AddVersionAsync_StaleVersion_DeletesTheStoredFileAndReportsItAsync()
    {
        _store.VersionResult = Result.Failure(ErrorCode.StaleVersion, "changed");

        Result result = await Service().AddVersionAsync(Guid.NewGuid(), "\"AAAAAAAAAAA=\"", Upload("body.c2d", s_c2d), s_owner, CancellationToken.None);

        Assert.Equal(ErrorCode.StaleVersion, result.Error.Code);
        Assert.Single(_files.Saved);
        Assert.Equal(_files.Saved, _files.Deleted);
    }

    [Fact]
    public async Task AddVersionAsync_MissingIfMatch_IsStaleWithoutStoringAsync()
    {
        Result result = await Service().AddVersionAsync(Guid.NewGuid(), null, Upload("body.c2d", s_c2d), s_owner, CancellationToken.None);

        Assert.Equal(ErrorCode.StaleVersion, result.Error.Code);
        Assert.Empty(_files.Saved);
    }

    private ProductionAttachmentService Service() =>
        new(_store, _files, new GuidIdentifierGenerator(), TimeProvider.System, new ProductionAttachmentOptions());

    private static AttachmentUpload Upload(string name, byte[] content) => new(name, new MemoryStream(content), content.Length);

    private sealed class FakeFiles : IAttachmentFileStore
    {
        public List<string> Saved { get; } = [];

        public List<string> Deleted { get; } = [];

        public Task<Result<StoredAttachmentFile>> SaveAsync(Stream content, long maximumBytes, CancellationToken cancellationToken)
        {
            string key = Guid.NewGuid().ToString("N");
            Saved.Add(key);
            return Task.FromResult(Result.Success(new StoredAttachmentFile(key, content.Length, "checksum")));
        }

        public Task<Stream?> OpenAsync(string storageKey, CancellationToken cancellationToken) => Task.FromResult<Stream?>(null);

        public Task DeleteAsync(string storageKey, CancellationToken cancellationToken)
        {
            Deleted.Add(storageKey);
            return Task.CompletedTask;
        }
    }

    private sealed class FakeStore : IProductionAttachmentStore
    {
        public List<(ProductionAttachment, ProductionAttachmentVersion)> Added { get; } = [];

        public bool FailAdd { get; set; }

        public Result VersionResult { get; set; } = Result.Success();

        public Task<Result<Guid?>> CheckPlacementAsync(AttachmentPlacement placement, CancellationToken cancellationToken) => Task.FromResult(Result.Success<Guid?>(Guid.NewGuid()));

        public Task AddAsync(ProductionAttachment attachment, ProductionAttachmentVersion version, CancellationToken cancellationToken)
        {
            if (FailAdd)
            {
                throw new InvalidOperationException("The database is unavailable.");
            }

            Added.Add((attachment, version));
            return Task.CompletedTask;
        }

        public Task<Result<AttachmentKind>> GetKindAsync(Guid attachmentId, CancellationToken cancellationToken) => Task.FromResult(Result.Success(AttachmentKind.Design));

        public Task<Result> AddVersionAsync(Guid attachmentId, byte[] expectedRowVersion, ProductionAttachmentVersion version, CancellationToken cancellationToken) => Task.FromResult(VersionResult);

        public Task<Result> UpdateAsync(Guid attachmentId, byte[] expectedRowVersion, string? title, bool? archived, Guid actorId, DateTimeOffset nowUtc, CancellationToken cancellationToken) => Task.FromResult(Result.Success());

        public Task<IReadOnlyList<AttachmentView>> ListAsync(Guid? productId, Guid? workflowId, bool includeArchived, CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<AttachmentView>>([]);

        public Task<StoredAttachmentVersion?> GetVersionAsync(Guid versionId, CancellationToken cancellationToken) => Task.FromResult<StoredAttachmentVersion?>(null);

        public Task<BatchAttachmentsView?> GetBatchAsync(Guid batchId, CancellationToken cancellationToken) => Task.FromResult<BatchAttachmentsView?>(null);

        public Task<Result> AssignAsync(Guid batchId, Guid attachmentId, Guid? versionId, Guid actorId, DateTimeOffset nowUtc, CancellationToken cancellationToken) => Task.FromResult(Result.Success());

        public Task<Result<int>> AssignCurrentAsync(Guid batchId, Guid actorId, DateTimeOffset nowUtc, CancellationToken cancellationToken) => Task.FromResult(Result.Success(0));
    }
}
