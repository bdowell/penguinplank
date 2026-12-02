using System.Globalization;
using PenguinPlank.Domain.Common;

namespace PenguinPlank.Domain.Markets;

/// <summary>The raw inputs of one packing template item, before validation.</summary>
/// <param name="Kind">The kind name: Product, Consumable or Equipment.</param>
/// <param name="ReferenceId">
/// The ProductVariant id of a Product item, or the reusable EventEquipment id of an Equipment item. Not used by a
/// Consumable.
/// </param>
/// <param name="DisplayName">The supply name of a Consumable item. Ignored for the other kinds.</param>
/// <param name="PlannedQuantity">The whole-unit quantity to pack.</param>
/// <param name="Instructions">Optional packing instructions.</param>
public sealed record PackingTemplateItemDraft(
    string? Kind,
    Guid? ReferenceId,
    string? DisplayName,
    int? PlannedQuantity,
    string? Instructions);

/// <summary>The raw inputs of a packing template, before validation.</summary>
/// <param name="Name">The template name.</param>
/// <param name="Description">An optional description.</param>
/// <param name="Items">The template items.</param>
public sealed record PackingTemplateDraft(
    string? Name,
    string? Description,
    IReadOnlyList<PackingTemplateItemDraft?>? Items);

/// <summary>One validated packing item, as held by a template and copied onto an Event packing plan.</summary>
/// <param name="Kind">The item kind.</param>
/// <param name="ReferenceId">
/// The referenced ProductVariant (Product) or EventEquipment (Equipment). <see langword="null"/> for a Consumable,
/// which has no catalog record.
/// </param>
/// <param name="DisplayName">The Consumable's name; <see langword="null"/> for the other kinds.</param>
/// <param name="PlannedQuantity">The positive whole-unit quantity.</param>
/// <param name="Instructions">The trimmed instructions, or <see langword="null"/>.</param>
public sealed record PackingItemDetails(
    PackingItemKind Kind,
    Guid? ReferenceId,
    string? DisplayName,
    int PlannedQuantity,
    string? Instructions);

/// <summary>A validated packing template.</summary>
/// <param name="Name">The trimmed name.</param>
/// <param name="Description">The trimmed description, or <see langword="null"/>.</param>
/// <param name="Items">The validated items.</param>
public sealed record PackingTemplateDetails(string Name, string? Description, IReadOnlyList<PackingItemDetails> Items);

/// <summary>
/// Validates the inputs of a packing template (requirement 6.8). The policy is pure: it reads only its arguments.
/// </summary>
/// <remarks>
/// A template accepts products, Consumables and Equipment. A Product or Equipment item must name the record it
/// references, because those are tracked by their own records. A Consumable has no record, so it needs a name and
/// no reference. Equipment is tracked by checklist and not by <c>InventoryBalance</c>. The same referenced record,
/// or the same Consumable name, may appear only once so the packing list has one line per thing.
/// </remarks>
public static class PackingTemplatePolicy
{
    /// <summary>The longest template or Consumable name.</summary>
    public const int MaximumNameLength = 200;

    /// <summary>The longest description or instruction text.</summary>
    public const int MaximumTextLength = 2000;

    /// <summary>The most items one template may hold.</summary>
    public const int MaximumItemCount = 200;

    /// <summary>The largest planned quantity of one item.</summary>
    public const int MaximumPlannedQuantity = 100_000;

    /// <summary>Validates a template draft.</summary>
    /// <param name="draft">The raw inputs.</param>
    /// <returns>The validated template, or an <see cref="ErrorCode.Validation"/> failure naming the first problem.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="draft"/> is <see langword="null"/>.</exception>
    public static Result<PackingTemplateDetails> Resolve(PackingTemplateDraft draft)
    {
        ArgumentNullException.ThrowIfNull(draft);

        string? name = Normalize(draft.Name);
        if (name is null)
        {
            return Fail("A template name is required.");
        }

        if (name.Length > MaximumNameLength)
        {
            return Fail($"The template name must be at most {MaximumNameLength} characters.");
        }

        string? description = Normalize(draft.Description);
        if (description is { Length: > MaximumTextLength })
        {
            return Fail($"The description must be at most {MaximumTextLength} characters.");
        }

        if (draft.Items is null || draft.Items.Count == 0)
        {
            return Fail("A template needs at least one item.");
        }

        if (draft.Items.Count > MaximumItemCount)
        {
            return Fail($"A template may hold at most {MaximumItemCount} items.");
        }

        var items = new List<PackingItemDetails>(draft.Items.Count);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (int index = 0; index < draft.Items.Count; index++)
        {
            Result<PackingItemDetails> item = ResolveItem(draft.Items[index], index + 1);
            if (item.IsFailure)
            {
                return Result.Failure<PackingTemplateDetails>(item.Error);
            }

            if (!seen.Add(IdentityOf(item.Value)))
            {
                return Fail($"Item {index + 1} repeats an item already on the template.");
            }

            items.Add(item.Value);
        }

        return Result.Success(new PackingTemplateDetails(name, description, items));
    }

    private static Result<PackingItemDetails> ResolveItem(PackingTemplateItemDraft? item, int position)
    {
        if (item is null)
        {
            return FailItem(position, "is empty.");
        }

        if (!PackingItemKindNames.TryParse(item.Kind, out PackingItemKind kind))
        {
            return FailItem(
                position,
                "needs a kind of " + string.Join(", ", Enum.GetNames<PackingItemKind>()) + ".");
        }

        if (item.PlannedQuantity is not int quantity || quantity < 1 || quantity > MaximumPlannedQuantity)
        {
            return FailItem(position, $"needs a planned quantity from 1 to {MaximumPlannedQuantity}.");
        }

        string? instructions = Normalize(item.Instructions);
        if (instructions is { Length: > MaximumTextLength })
        {
            return FailItem(position, $"has instructions longer than {MaximumTextLength} characters.");
        }

        if (kind == PackingItemKind.Consumable)
        {
            string? displayName = Normalize(item.DisplayName);
            if (displayName is null || displayName.Length > MaximumNameLength)
            {
                return FailItem(position, $"is a Consumable and needs a name of 1 to {MaximumNameLength} characters.");
            }

            if (item.ReferenceId is not null)
            {
                return FailItem(position, "is a Consumable and cannot reference a record.");
            }

            return Result.Success(new PackingItemDetails(kind, null, displayName, quantity, instructions));
        }

        if (item.ReferenceId is not Guid referenceId || referenceId == Guid.Empty)
        {
            string target = kind == PackingItemKind.Product ? "product variant" : "equipment record";
            return FailItem(position, $"needs the {target} it references.");
        }

        return Result.Success(new PackingItemDetails(kind, referenceId, null, quantity, instructions));
    }

    private static string IdentityOf(PackingItemDetails item) =>
        item.Kind == PackingItemKind.Consumable
            ? string.Create(CultureInfo.InvariantCulture, $"{item.Kind}:{item.DisplayName!.ToUpperInvariant()}")
            : string.Create(CultureInfo.InvariantCulture, $"{item.Kind}:{item.ReferenceId}");

    private static string? Normalize(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static Result<PackingItemDetails> FailItem(int position, string problem) =>
        Result.Failure<PackingItemDetails>(ErrorCode.Validation, $"Item {position} {problem}");

    private static Result<PackingTemplateDetails> Fail(string message) =>
        Result.Failure<PackingTemplateDetails>(ErrorCode.Validation, message);
}
