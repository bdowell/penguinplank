using System.Reflection;
using System.Text.Json.Serialization;
using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.IdentityAdministration.Authorization;
using PenguinPlank.Contracts.Common;

namespace UnitTests.IdentityAdministration;

/// <summary>
/// Tests for <see cref="StaffFieldExclusionPolicy"/> and a guard over the public Phase B response contracts
/// (requirements 6.12, 9.14, 12.14, 14.7, 15.2, 15.7). Reflection here reads only public contract types.
/// </summary>
public sealed class StaffFieldExclusionPolicyTests
{
    private static readonly string[] s_phaseBNamespaces =
    [
        "PenguinPlank.Contracts.Inventory",
        "PenguinPlank.Contracts.Production",
        "PenguinPlank.Contracts.Markets",
        "PenguinPlank.Contracts.Sales",
        "PenguinPlank.Contracts.Dashboard",
    ];

    [Theory]
    [InlineData(Role.Owner, true)]
    [InlineData(Role.Staff, false)]
    public void CanViewOwnerFields_Role_AllowsOnlyOwner(Role role, bool expected)
    {
        Assert.Equal(expected, StaffFieldExclusionPolicy.CanViewOwnerFields(role));
    }

    [Fact]
    public void OwnerOnly_Staff_ReturnsNullAndOwnerReturnsValue()
    {
        Assert.Null(StaffFieldExclusionPolicy.OwnerOnly<decimal>(Role.Staff, 4.25m));
        Assert.Equal(4.25m, StaffFieldExclusionPolicy.OwnerOnly<decimal>(Role.Owner, 4.25m));
        Assert.Null(StaffFieldExclusionPolicy.OwnerOnly<decimal>(Role.Owner, null));
    }

    [Theory]
    [InlineData("UnitCost", true)]
    [InlineData("CostSnapshot", true)]
    [InlineData("BoothFee", true)]
    [InlineData("GrossMargin", true)]
    [InlineData("NetProfit", true)]
    [InlineData("Feed", false)]
    [InlineData("Costume", false)]
    [InlineData("Quantity", false)]
    public void IsOwnerOnlyFieldName_Name_MatchesWholeWordsOnly(string name, bool expected)
    {
        Assert.Equal(expected, StaffFieldExclusionPolicy.IsOwnerOnlyFieldName(name));
    }

    [Fact]
    public void PhaseBResponseContracts_OwnerOnlyNamedProperties_AreExactlyTheDeclaredNullableOmittedFields()
    {
        // Arrange
        Type[] responseTypes = typeof(PagedResponse<>).Assembly.GetExportedTypes()
            .Where(type => s_phaseBNamespaces.Contains(type.Namespace, StringComparer.Ordinal))
            .Where(type => !type.Name.EndsWith("Contract", StringComparison.Ordinal))
            .ToArray();

        // Act
        PropertyInfo[] ownerNamed = responseTypes
            .SelectMany(type => type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            .Where(property => StaffFieldExclusionPolicy.IsOwnerOnlyFieldName(property.Name))
            .Where(property => !StaffFieldExclusionPolicy.StaffVisibleFeeFields.Contains(
                $"{property.DeclaringType!.Name}.{property.Name}"))
            .ToArray();

        // Assert
        Assert.NotEmpty(responseTypes);
        string[] found = ownerNamed.Select(property => $"{property.DeclaringType!.Name}.{property.Name}").Order().ToArray();
        Assert.Equal(StaffFieldExclusionPolicy.OwnerOnlyResponseFields.Order().ToArray(), found);
        Assert.All(ownerNamed, property =>
        {
            Assert.NotNull(Nullable.GetUnderlyingType(property.PropertyType));
            JsonIgnoreAttribute? ignore = property.GetCustomAttribute<JsonIgnoreAttribute>();
            Assert.Equal(JsonIgnoreCondition.WhenWritingNull, ignore?.Condition);
        });
    }
}
