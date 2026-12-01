using PenguinPlank.Api.Endpoints;
using PenguinPlank.Contracts.Media;
using PenguinPlank.Domain.Media;

namespace UnitTests.Media;

public sealed class MediaIntegrityContractMapperTests
{
    [Fact]
    public void ToResponse_ReportWithFindings_CarriesCountsAndKeys()
    {
        var report = new MediaIntegrityReport(["a", "b"], ["z"]);

        MediaIntegrityResponse response = MediaIntegrityContractMapper.ToResponse(report);

        Assert.False(response.IsClean);
        Assert.Equal(2, response.MissingFileCount);
        Assert.Equal(1, response.OrphanFileCount);
        Assert.Equal(["a", "b"], response.MissingFileKeys);
        Assert.Equal(["z"], response.OrphanFileKeys);
    }

    [Fact]
    public void ToResponse_CleanReport_IsCleanWithZeroCounts()
    {
        MediaIntegrityResponse response = MediaIntegrityContractMapper.ToResponse(new MediaIntegrityReport([], []));

        Assert.True(response.IsClean);
        Assert.Equal(0, response.MissingFileCount);
        Assert.Equal(0, response.OrphanFileCount);
    }

    [Fact]
    public void ToResponse_NullReport_Throws()
    {
        Assert.Throws<ArgumentNullException>(() => MediaIntegrityContractMapper.ToResponse(null!));
    }
}
