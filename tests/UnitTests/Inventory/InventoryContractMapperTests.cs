using PenguinPlank.Api.Endpoints;
using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.Inventory;
using PenguinPlank.Contracts.Inventory;
using PenguinPlank.Domain.Inventory;

namespace UnitTests.Inventory;

/// <summary>Unit tests for the stock contract allowlists in <see cref="InventoryContractMapper"/> (requirements 2.7, 15.1).</summary>
public class InventoryContractMapperTests
{
    [Fact]
    public void ToResponse_BalanceForStaff_WithholdsCostEvenWhenViewCarriesIt()
    {
        InventoryBalanceView view = NewBalance();

        InventoryBalanceResponse response = InventoryContractMapper.ToResponse(view, Role.Staff);

        Assert.Null(response.UnitCost);
        Assert.Null(response.TotalCost);
        Assert.Equal(view.ETagToken, response.ETag);
        Assert.DoesNotContain("ost", System.Text.Json.JsonSerializer.Serialize(response), StringComparison.Ordinal);
    }

    [Fact]
    public void ToResponse_BalanceForOwner_IncludesCost()
    {
        InventoryBalanceResponse response = InventoryContractMapper.ToResponse(NewBalance(), Role.Owner);

        Assert.Equal(4.5m, response.UnitCost);
        Assert.Equal(9m, response.TotalCost);
    }

    [Fact]
    public void ToResponse_MovementForStaff_WithholdsLineCost()
    {
        var view = new InventoryMovementView
        {
            MovementId = Guid.NewGuid(),
            MovementType = MovementType.Receipt,
            MovementDate = DateTimeOffset.UnixEpoch,
            Lines = [new InventoryMovementLineView { LineId = Guid.NewGuid(), VariantId = Guid.NewGuid(), Quantity = 2, CarriedCost = 9m }],
        };

        InventoryMovementResponse response = InventoryContractMapper.ToResponse(view, Role.Staff);

        Assert.Equal("Receipt", response.MovementType);
        Assert.Null(response.Lines[0].CarriedCost);
    }

    [Fact]
    public void ToRequest_RemovalBodyNamingOtherType_Throws()
    {
        var contract = new DamageOrDonationContract
        {
            MovementType = "Donation",
            SourceLocationId = Guid.NewGuid(),
            Lines = [new StockLineContract { VariantId = Guid.NewGuid(), Quantity = 1 }],
        };

        Assert.Throws<CatalogContractFormatException>(
            () => InventoryContractMapper.ToRequest(contract, MovementType.Damage));
    }

    [Theory]
    [InlineData("receipt", MovementType.Receipt)]
    [InlineData("Correction", MovementType.Correction)]
    public void ParseMovementType_KnownName_ReturnsType(string value, MovementType expected)
    {
        Assert.Equal(expected, InventoryContractMapper.ParseMovementType(value));
    }

    [Theory]
    [InlineData("Teleport")]
    [InlineData("4")]
    public void ParseMovementType_UnknownName_Throws(string value)
    {
        Assert.Throws<CatalogContractFormatException>(() => InventoryContractMapper.ParseMovementType(value));
    }

    private static InventoryBalanceView NewBalance() =>
        new()
        {
            BalanceId = Guid.NewGuid(),
            VariantId = Guid.NewGuid(),
            LocationId = Guid.NewGuid(),
            Quantity = 2,
            UnitCost = 4.5m,
            TotalCost = 9m,
            ETagToken = "\"AAAAAAAAB9c=\"",
        };
}
