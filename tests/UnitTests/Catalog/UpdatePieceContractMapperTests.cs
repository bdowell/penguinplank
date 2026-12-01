using PenguinPlank.Api.Endpoints;
using PenguinPlank.Application.Catalog;
using PenguinPlank.Contracts.Catalog;

namespace UnitTests.Catalog;

/// <summary>Behavior of the update-piece mapping in <see cref="CatalogContractMapper"/>.</summary>
public sealed class UpdatePieceContractMapperTests
{
    [Fact]
    public void ToRequest_UpdatePieceContract_CarriesRouteIdVersionAndEditableFields()
    {
        Guid pieceId = Guid.NewGuid();
        var contract = new UpdatePieceContract
        {
            Finish = "Oil",
            Story = "One slab.",
            Status = "Ready",
            Dimensions = new DimensionsContract { Length = 12m, Unit = "in" },
        };

        UpdatePieceRequest request = CatalogContractMapper.ToRequest(contract, pieceId, "if-match-token");

        Assert.Equal(pieceId, request.PieceId);
        Assert.Equal("if-match-token", request.ExpectedVersion);
        Assert.Equal("Oil", request.Finish);
        Assert.Equal("One slab.", request.Story);
        Assert.Equal("Ready", request.Status);
        Assert.Equal(12m, request.Dimensions?.Length);
        Assert.Equal("in", request.Dimensions?.Unit);
    }

    [Fact]
    public void ToRequest_UpdatePieceContractWithoutDimensions_LeavesDimensionsNull()
    {
        UpdatePieceRequest request = CatalogContractMapper.ToRequest(new UpdatePieceContract(), Guid.NewGuid(), "v1");

        Assert.Null(request.Dimensions);
    }
}
