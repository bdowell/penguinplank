using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Markets;

namespace UnitTests.Markets;

/// <summary>
/// Unit tests for <see cref="PackingTemplatePolicy"/>, <see cref="PackingReferencePolicy"/>,
/// <see cref="PackingPlanCopier"/> and <see cref="PackingItemKindNames"/> (requirements 6.8, 6.9, 6.10).
/// </summary>
public sealed class PackingTemplatePolicyTests
{
    private static readonly Guid s_variantId = Guid.NewGuid();
    private static readonly Guid s_equipmentId = Guid.NewGuid();

    private static PackingTemplateDraft Draft(params PackingTemplateItemDraft?[] items) =>
        new("  Spring kit  ", "  for markets ", items);

    private static PackingTemplateItemDraft Product(Guid? id = null, int? quantity = 3) =>
        new("Product", id ?? s_variantId, null, quantity, "  wrap in tissue ");

    private static PackingTemplateItemDraft Consumable(string? name = "Gift bags", int? quantity = 50) =>
        new("Consumable", null, name, quantity, null);

    private static PackingTemplateItemDraft Equipment(Guid? id = null, int? quantity = 1) =>
        new("equipment", id ?? s_equipmentId, null, quantity, null);

    [Fact]
    public void Resolve_AllThreeKinds_AcceptsAndNormalizesEachItem()
    {
        Result<PackingTemplateDetails> result = PackingTemplatePolicy.Resolve(Draft(Product(), Consumable(), Equipment()));

        Assert.True(result.IsSuccess);
        Assert.Equal("Spring kit", result.Value.Name);
        Assert.Equal("for markets", result.Value.Description);
        Assert.Equal(
            [PackingItemKind.Product, PackingItemKind.Consumable, PackingItemKind.Equipment],
            result.Value.Items.Select(item => item.Kind));
        Assert.Equal("wrap in tissue", result.Value.Items[0].Instructions);
        Assert.Null(result.Value.Items[0].DisplayName);
        Assert.Equal(s_variantId, result.Value.Items[0].ReferenceId);
        Assert.Equal("Gift bags", result.Value.Items[1].DisplayName);
        Assert.Null(result.Value.Items[1].ReferenceId);
        Assert.Equal(s_equipmentId, result.Value.Items[2].ReferenceId);
        Assert.Equal(50, result.Value.Items[1].PlannedQuantity);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("   ")]
    public void Resolve_BlankName_ReturnsValidation(string? name)
    {
        Result<PackingTemplateDetails> result = PackingTemplatePolicy.Resolve(Draft(Product()) with { Name = name });

        Assert.Equal(ErrorCode.Validation, result.Error.Code);
    }

    [Fact]
    public void Resolve_NoItems_ReturnsValidation()
    {
        Assert.Equal(ErrorCode.Validation, PackingTemplatePolicy.Resolve(Draft()).Error.Code);
        Assert.Equal(ErrorCode.Validation, PackingTemplatePolicy.Resolve(new PackingTemplateDraft("N", null, null)).Error.Code);
    }

    [Fact]
    public void Resolve_NullItem_ReturnsValidation()
    {
        Assert.Equal(ErrorCode.Validation, PackingTemplatePolicy.Resolve(Draft(Product(), null)).Error.Code);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(PackingTemplatePolicy.MaximumPlannedQuantity + 1)]
    public void Resolve_QuantityOutOfRange_ReturnsValidation(int? quantity)
    {
        Result<PackingTemplateDetails> result = PackingTemplatePolicy.Resolve(Draft(Product(quantity: quantity)));

        Assert.Equal(ErrorCode.Validation, result.Error.Code);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Gadget")]
    [InlineData("1")]
    public void Resolve_UnknownKind_ReturnsValidation(string? kind)
    {
        var item = new PackingTemplateItemDraft(kind, s_variantId, null, 1, null);

        Assert.Equal(ErrorCode.Validation, PackingTemplatePolicy.Resolve(Draft(item)).Error.Code);
    }

    [Fact]
    public void Resolve_ProductOrEquipmentWithoutReference_ReturnsValidation()
    {
        var product = new PackingTemplateItemDraft("Product", null, null, 1, null);
        var equipment = new PackingTemplateItemDraft("Equipment", Guid.Empty, null, 1, null);

        Assert.Equal(ErrorCode.Validation, PackingTemplatePolicy.Resolve(Draft(product)).Error.Code);
        Assert.Equal(ErrorCode.Validation, PackingTemplatePolicy.Resolve(Draft(equipment)).Error.Code);
    }

    [Fact]
    public void Resolve_ConsumableWithoutNameOrWithReference_ReturnsValidation()
    {
        var withReference = new PackingTemplateItemDraft("Consumable", s_variantId, "Bags", 1, null);

        Assert.Equal(ErrorCode.Validation, PackingTemplatePolicy.Resolve(Draft(Consumable(name: " "))).Error.Code);
        Assert.Equal(ErrorCode.Validation, PackingTemplatePolicy.Resolve(Draft(withReference)).Error.Code);
    }

    [Fact]
    public void Resolve_RepeatedReferenceOrConsumableName_ReturnsValidation()
    {
        Assert.Equal(ErrorCode.Validation, PackingTemplatePolicy.Resolve(Draft(Product(), Product(quantity: 9))).Error.Code);
        Assert.Equal(
            ErrorCode.Validation,
            PackingTemplatePolicy.Resolve(Draft(Consumable("Bags"), Consumable("BAGS "))).Error.Code);
    }

    [Fact]
    public void Resolve_SameIdUsedAsProductAndEquipment_IsNotARepeat()
    {
        Guid shared = Guid.NewGuid();

        Result<PackingTemplateDetails> result = PackingTemplatePolicy.Resolve(Draft(Product(shared), Equipment(shared)));

        Assert.True(result.IsSuccess);
    }

    [Fact]
    public void Resolve_TooLongInstructions_ReturnsValidation()
    {
        var item = new PackingTemplateItemDraft("Product", s_variantId, null, 1, new string('x', PackingTemplatePolicy.MaximumTextLength + 1));

        Assert.Equal(ErrorCode.Validation, PackingTemplatePolicy.Resolve(Draft(item)).Error.Code);
    }

    [Fact]
    public void Check_AllReferencesExistAndActive_Succeeds()
    {
        PackingTemplateDetails details = PackingTemplatePolicy.Resolve(Draft(Product(), Consumable(), Equipment())).Value;

        Result result = PackingReferencePolicy.Check(
            details.Items,
            new Dictionary<Guid, bool> { [s_variantId] = true },
            new Dictionary<Guid, bool> { [s_equipmentId] = true });

        Assert.True(result.IsSuccess);
    }

    [Fact]
    public void Check_MissingVariantOrEquipment_ReturnsValidation()
    {
        PackingTemplateDetails details = PackingTemplatePolicy.Resolve(Draft(Product(), Equipment())).Value;
        var none = new Dictionary<Guid, bool>();

        Result missingVariant = PackingReferencePolicy.Check(details.Items, none, new Dictionary<Guid, bool> { [s_equipmentId] = true });
        Result missingEquipment = PackingReferencePolicy.Check(details.Items, new Dictionary<Guid, bool> { [s_variantId] = true }, none);

        Assert.Equal(ErrorCode.Validation, missingVariant.Error.Code);
        Assert.Equal(ErrorCode.Validation, missingEquipment.Error.Code);
    }

    [Fact]
    public void Check_ArchivedVariantOrEquipment_ReturnsArchivedRecord()
    {
        PackingTemplateDetails details = PackingTemplatePolicy.Resolve(Draft(Product(), Equipment())).Value;

        Result archivedVariant = PackingReferencePolicy.Check(
            details.Items,
            new Dictionary<Guid, bool> { [s_variantId] = false },
            new Dictionary<Guid, bool> { [s_equipmentId] = true });
        Result archivedEquipment = PackingReferencePolicy.Check(
            details.Items,
            new Dictionary<Guid, bool> { [s_variantId] = true },
            new Dictionary<Guid, bool> { [s_equipmentId] = false });

        Assert.Equal(ErrorCode.ArchivedRecord, archivedVariant.Error.Code);
        Assert.Equal(ErrorCode.ArchivedRecord, archivedEquipment.Error.Code);
    }

    [Fact]
    public void Copy_TemplateItems_ProducesUnpackedLinesWithSameKindsAndQuantities()
    {
        PackingTemplateDetails details = PackingTemplatePolicy.Resolve(Draft(Product(), Consumable(), Equipment())).Value;

        IReadOnlyList<PackingPlanLine> lines = PackingPlanCopier.Copy(details.Items);

        Assert.Equal(details.Items.Count, lines.Count);
        for (int index = 0; index < lines.Count; index++)
        {
            Assert.Equal(details.Items[index].Kind, lines[index].Kind);
            Assert.Equal(details.Items[index].ReferenceId, lines[index].ReferenceId);
            Assert.Equal(details.Items[index].DisplayName, lines[index].DisplayName);
            Assert.Equal(details.Items[index].PlannedQuantity, lines[index].PlannedQuantity);
            Assert.Equal(details.Items[index].Instructions, lines[index].Instructions);
            Assert.Equal(0, lines[index].ActualQuantity);
            Assert.False(lines[index].IsChecked);
        }
    }

    [Theory]
    [InlineData("Product", true, PackingItemKind.Product)]
    [InlineData(" consumable ", true, PackingItemKind.Consumable)]
    [InlineData("EQUIPMENT", true, PackingItemKind.Equipment)]
    [InlineData("2", false, PackingItemKind.Product)]
    [InlineData("-1", false, PackingItemKind.Product)]
    [InlineData("", false, PackingItemKind.Product)]
    [InlineData(null, false, PackingItemKind.Product)]
    public void TryParse_KindName_AcceptsOnlyDefinedNames(string? value, bool expected, PackingItemKind expectedKind)
    {
        bool parsed = PackingItemKindNames.TryParse(value, out PackingItemKind kind);

        Assert.Equal(expected, parsed);
        Assert.Equal(expectedKind, kind);
    }

    [Theory]
    [InlineData(PackingItemKind.Product, "Product")]
    [InlineData(PackingItemKind.Consumable, "Consumable")]
    [InlineData(PackingItemKind.Equipment, "Equipment")]
    public void ToStored_Kind_IsTheMemberName(PackingItemKind kind, string expected)
    {
        Assert.Equal(expected, PackingItemKindNames.ToStored(kind));
    }
}
