namespace PenguinPlank.Web.Fulfillment;

/// <summary>
/// The variants added to order planning by hand. It lives for the browser session so an item added on the Recipes page
/// is still there when the user opens Order Planning, which is a separate page.
/// </summary>
public sealed class PlanningBasket
{
    private readonly List<ManualPlanItem> _items = [];

    /// <summary>Gets the items in the order they were added.</summary>
    public IReadOnlyList<ManualPlanItem> Items => _items;

    /// <summary>Adds a variant with a quantity of one, or leaves it as is when it is already there.</summary>
    /// <param name="variantId">The variant.</param>
    /// <param name="label">The catalog name shown to the user.</param>
    public void Add(Guid variantId, string label)
    {
        if (_items.TrueForAll(item => item.VariantId != variantId))
        {
            _items.Add(new ManualPlanItem(variantId, label));
        }
    }

    /// <summary>Removes an item.</summary>
    /// <param name="item">The item to remove.</param>
    public void Remove(ManualPlanItem item) => _items.Remove(item);

    /// <summary>Removes every item whose quantity is not positive.</summary>
    public void RemoveEmpty() => _items.RemoveAll(item => item.Quantity <= 0);

    /// <summary>
    /// Gets the orders ticked as "already entered in Shopify" before orders could be linked to their Shopify order. The tick is
    /// kept so those orders are flagged until a link is saved; it is no longer set.
    /// </summary>
    public HashSet<Guid> OrdersAlreadyInShopify { get; } = [];

    private readonly Dictionary<string, LumberInputs> _lumber = new(StringComparer.Ordinal);

    /// <summary>
    /// Gets the batch drafts by order key, so the choices survive a trip to the recipe editor and back within the session.
    /// </summary>
    public Dictionary<string, OrderBatchDraft> BatchDrafts { get; } = new(StringComparer.Ordinal);

    /// <summary>Gets the on-hand and Buy amounts entered for a plan scope; each scope keeps its own.</summary>
    /// <param name="scopeKey">The scope: "all" for the combined view, or the order key.</param>
    /// <returns>The inputs, created empty on first use.</returns>
    public LumberInputs LumberFor(string scopeKey)
    {
        ArgumentNullException.ThrowIfNull(scopeKey);
        if (!_lumber.TryGetValue(scopeKey, out LumberInputs? inputs))
        {
            inputs = new LumberInputs();
            _lumber[scopeKey] = inputs;
        }

        return inputs;
    }
}
