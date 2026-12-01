using System.Net;
using System.Text.Json;
using PenguinPlank.Contracts.Media;
using PenguinPlank.Domain.Media;
using PenguinPlank.Infrastructure.Persistence;

namespace IntegrationTests.Acceptance;

/// <summary>
/// Requirement 8.7 / A6: the Owner-only <c>GET /api/v1/admin/media-integrity</c> endpoint reports
/// metadata whose backing file is missing and stored files with no metadata, over the real HTTP
/// pipeline and a real SQL Server database. It is read-only.
/// </summary>
[Collection(AcceptanceApiTestGroup.Name)]
public sealed class MediaIntegrityAcceptanceTests
{
    private const string Route = "/api/v1/admin/media-integrity";

    private readonly AcceptanceApiFactory _factory;

    public MediaIntegrityAcceptanceTests(AcceptanceApiFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task GetMediaIntegrity_AsOwner_ReportsSeededMissingAndOrphanFilesWithoutDeletingAsync()
    {
        // Arrange: one metadata row with no file (missing), one file with no metadata (orphan), and
        // one metadata row with a file (healthy, must not be reported).
        string missingKey = $"missing-{Guid.NewGuid():N}";
        string orphanKey = $"orphan-{Guid.NewGuid():N}";
        string healthyKey = $"healthy-{Guid.NewGuid():N}";
        await SeedMediaAssetAsync(missingKey);
        await SeedMediaAssetAsync(healthyKey);
        Directory.CreateDirectory(_factory.MediaRootPath);
        string orphanPath = Path.Combine(_factory.MediaRootPath, orphanKey);
        await File.WriteAllBytesAsync(orphanPath, [1, 2, 3]);
        await File.WriteAllBytesAsync(Path.Combine(_factory.MediaRootPath, healthyKey), [4, 5, 6]);

        using HttpClient ownerClient = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);

        // Act
        using HttpResponseMessage response = await ownerClient.GetAsync(Route);

        // Assert
        string body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"GET {Route} -> {(int)response.StatusCode}: {body}");

        MediaIntegrityResponse report = JsonSerializer.Deserialize<MediaIntegrityResponse>(
            body,
            AcceptanceApiSession.Json)!;
        Assert.Contains(missingKey, report.MissingFileKeys);
        Assert.Contains(orphanKey, report.OrphanFileKeys);
        Assert.DoesNotContain(healthyKey, report.MissingFileKeys);
        Assert.DoesNotContain(healthyKey, report.OrphanFileKeys);
        Assert.DoesNotContain(orphanKey, report.MissingFileKeys);
        Assert.DoesNotContain(missingKey, report.OrphanFileKeys);
        Assert.False(report.IsClean);
        Assert.Equal(report.MissingFileKeys.Count, report.MissingFileCount);
        Assert.Equal(report.OrphanFileKeys.Count, report.OrphanFileCount);

        // The report names opaque keys only: no directory separator and no media root appears.
        Assert.DoesNotContain(_factory.MediaRootPath, body, StringComparison.OrdinalIgnoreCase);
        Assert.All(report.MissingFileKeys.Concat(report.OrphanFileKeys), key => Assert.DoesNotContain('\\', key));

        // Read-only: the orphan file is still on disk and the missing row is still in the database.
        Assert.True(File.Exists(orphanPath));
        await using PenguinPlankDbContext context = _factory.CreateContext();
        Assert.True(context.MediaAssets.Any(asset => asset.StorageKey == missingKey));
    }

    [Fact]
    public async Task GetMediaIntegrity_AsStaff_ReturnsForbiddenAsync()
    {
        using HttpClient staffClient = await AcceptanceApiSession.AuthenticateNewStaffAsync(
            _factory,
            $"staff-{Guid.NewGuid():N}@penguinplank.test",
            "Staff!Member#2025");

        using HttpResponseMessage response = await staffClient.GetAsync(Route);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task GetMediaIntegrity_Anonymous_ReturnsUnauthorizedAsync()
    {
        using HttpClient anonymousClient = _factory.CreateApiClient();

        using HttpResponseMessage response = await anonymousClient.GetAsync(Route);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    private async Task SeedMediaAssetAsync(string storageKey)
    {
        await using PenguinPlankDbContext context = _factory.CreateContext();
        context.MediaAssets.Add(new MediaAsset
        {
            Id = Guid.NewGuid(),
            StorageKey = storageKey,
            MimeType = "image/png",
            SizeBytes = 3,
            Checksum = "deadbeef",
            SortOrder = 0,
            Visibility = MediaVisibility.Private,
        });
        await context.SaveChangesAsync();
    }
}
