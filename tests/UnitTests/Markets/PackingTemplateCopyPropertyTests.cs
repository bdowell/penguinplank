using CsCheck;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Markets;

namespace UnitTests.Markets;

/// <summary>
/// Property 30 (requirements 6.8, 6.9, 6.10): a validated packing template preserves each item's kind, planned
/// quantity and instructions, copying it into an Event packing plan yields lines with the same kind and quantity that
/// start unpacked and unchecked, and editing the template afterwards leaves the copied lines unchanged. The
/// relational side of the same property (stored lines survive a template edit) is covered by
/// <c>PackingApiTests.PostPackingPlan_TemplateEditedAfterCopy_LeavesPackingLinesUnchangedAsync</c>.
/// </summary>
public class PackingTemplateCopyPropertyTests
{
    private const int Iterations = 1000;

    private static readonly Gen<string?> s_genInstructions = Gen.Frequency(
        (1, Gen.Const(() => (string?)null)),
        (3, Gen.String[Gen.Char.AlphaNumeric, 1, 30].Select(text => (string?)("  " + text + " "))));

    // One item per index keeps the reference ids and consumable names unique, as the template policy requires.
    private static readonly Gen<List<PackingTemplateItemDraft>> s_genItems =
        Gen.Select(Gen.Enum<PackingItemKind>(), Gen.Int[1, PackingTemplatePolicy.MaximumPlannedQuantity], s_genInstructions)
            .List[1, 12]
            .Select(specs => specs
                .Select((spec, index) => ToDraft(spec.Item1, spec.Item2, spec.Item3, index))
                .ToList());

    [Fact]
    public void Resolve_AnyItemsOfAnyKind_PreservesKindQuantityAndInstructionsInOrder()
    {
        s_genItems.Sample(
            items =>
            {
                Result<PackingTemplateDetails> result = Resolve(items);

                Assert.True(result.IsSuccess);
                Assert.Equal(items.Count, result.Value.Items.Count);
                for (int index = 0; index < items.Count; index++)
                {
                    PackingTemplateItemDraft draft = items[index];
                    PackingItemDetails item = result.Value.Items[index];
                    Assert.Equal(draft.Kind, item.Kind.ToString());
                    Assert.Equal(draft.PlannedQuantity, item.PlannedQuantity);
                    Assert.Equal(draft.Instructions?.Trim(), item.Instructions);
                }
            },
            iter: Iterations);
    }

    [Fact]
    public void Copy_AnyValidTemplate_ProducesUnpackedUncheckedLinesWithTheSameKindsAndQuantities()
    {
        s_genItems.Sample(
            items =>
            {
                PackingTemplateDetails template = Resolve(items).Value;

                IReadOnlyList<PackingPlanLine> lines = PackingPlanCopier.Copy(template.Items);

                Assert.Equal(template.Items.Count, lines.Count);
                for (int index = 0; index < lines.Count; index++)
                {
                    PackingItemDetails item = template.Items[index];
                    PackingPlanLine line = lines[index];
                    Assert.Equal(item.Kind, line.Kind);
                    Assert.Equal(item.ReferenceId, line.ReferenceId);
                    Assert.Equal(item.DisplayName, line.DisplayName);
                    Assert.Equal(item.PlannedQuantity, line.PlannedQuantity);
                    Assert.Equal(item.Instructions, line.Instructions);
                    Assert.Equal(0, line.ActualQuantity);
                    Assert.False(line.IsChecked);
                }
            },
            iter: Iterations);
    }

    [Fact]
    public void Copy_TemplateEditedAfterTheCopy_LeavesTheCopiedLinesUnchanged()
    {
        Gen.Select(s_genItems, Gen.Int[1, PackingTemplatePolicy.MaximumPlannedQuantity]).Sample(
            sample =>
            {
                (List<PackingTemplateItemDraft> items, int newQuantity) = sample;
                List<PackingItemDetails> templateItems = [.. Resolve(items).Value.Items];
                IReadOnlyList<PackingPlanLine> lines = PackingPlanCopier.Copy(templateItems);
                PackingPlanLine[] before = [.. lines];

                // Edit the template: change every quantity, then drop its items.
                List<PackingItemDetails> edited = [.. templateItems.Select(item => item with { PlannedQuantity = newQuantity, Instructions = "edited" })];
                templateItems.Clear();
                templateItems.AddRange(edited);
                templateItems.RemoveAt(0);

                Assert.Equal(before.Length, lines.Count);
                for (int index = 0; index < before.Length; index++)
                {
                    Assert.Equal(before[index], lines[index]);
                }
            },
            iter: Iterations);
    }

    private static Result<PackingTemplateDetails> Resolve(List<PackingTemplateItemDraft> items) =>
        PackingTemplatePolicy.Resolve(new PackingTemplateDraft("Spring kit", null, items));

    private static PackingTemplateItemDraft ToDraft(PackingItemKind kind, int quantity, string? instructions, int index) =>
        kind == PackingItemKind.Consumable
            ? new PackingTemplateItemDraft(kind.ToString(), null, "Supply " + index, quantity, instructions)
            : new PackingTemplateItemDraft(kind.ToString(), Guid.NewGuid(), null, quantity, instructions);
}
