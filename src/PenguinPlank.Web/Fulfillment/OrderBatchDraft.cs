using System.Globalization;
using PenguinPlank.Contracts.Production;

namespace PenguinPlank.Web.Fulfillment;

/// <summary>One product in an order that can become a batch.</summary>
public sealed class OrderBatchItem
{
    /// <summary>Creates the item.</summary>
    /// <param name="variantId">The variant.</param>
    /// <param name="title">The product name and wood.</param>
    /// <param name="sku">The variant's SKU.</param>
    /// <param name="ordered">The units ordered.</param>
    /// <param name="make">The units the plan says to make.</param>
    public OrderBatchItem(Guid variantId, string title, string? sku, int ordered, int make)
    {
        VariantId = variantId;
        Title = title;
        Sku = sku;
        Ordered = ordered;
        Make = make;
        Quantity = make.ToString(CultureInfo.InvariantCulture);
        Selected = make > 0;
    }

    /// <summary>Gets the variant.</summary>
    public Guid VariantId { get; }

    /// <summary>Gets the product name and wood.</summary>
    public string Title { get; }

    /// <summary>Gets the variant's SKU.</summary>
    public string? Sku { get; }

    /// <summary>Gets the units ordered.</summary>
    public int Ordered { get; }

    /// <summary>Gets the units the plan says to make.</summary>
    public int Make { get; }

    /// <summary>Gets or sets whether a batch is created for this item.</summary>
    public bool Selected { get; set; }

    /// <summary>Gets or sets the quantity text; it defaults to the make quantity.</summary>
    public string? Quantity { get; set; }

    /// <summary>Gets or sets the chosen workflow.</summary>
    public Guid? WorkflowId { get; set; }

    /// <summary>Gets or sets whether the variant has a saved lumber recipe.</summary>
    public bool HasRecipe { get; set; }

    /// <summary>Gets or sets the batches already made for this item from this order.</summary>
    public int ExistingBatches { get; set; }

    /// <summary>Gets or sets the batch created for this item in this session, once the server confirmed it.</summary>
    public Guid? CreatedBatchId { get; set; }

    /// <summary>Gets or sets the idempotency key of this item's create request, kept so a retry cannot make a second batch.</summary>
    public string? IdempotencyKey { get; set; }

    /// <summary>Gets or sets why the server refused this item's batch.</summary>
    public string? Error { get; set; }
}

/// <summary>A batch to create for one order item.</summary>
/// <param name="Item">The item.</param>
/// <param name="Contract">The create request.</param>
public sealed record OrderBatchRequest(OrderBatchItem Item, CreateBatchContract Contract);

/// <summary>
/// The batches to create from one order: one batch per product, each with its own workflow, quantity and the order it is
/// for. Every selected product needs a lumber recipe before its batch can be created.
/// </summary>
public sealed class OrderBatchDraft
{
    private const string DateFormat = "yyyy-MM-dd";

    /// <summary>The priority a batch gets unless changed.</summary>
    public const int DefaultPriority = 0;

    private OrderBatchDraft(PlanOrder order, IReadOnlyList<OrderBatchItem> items, IReadOnlyList<string> excluded)
    {
        Order = order;
        Items = items;
        Excluded = excluded;
        TargetDate = order.ShipBy?.ToString(DateFormat, CultureInfo.InvariantCulture);
    }

    /// <summary>Gets the order.</summary>
    public PlanOrder Order { get; }

    /// <summary>Gets one item per matched product.</summary>
    public IReadOnlyList<OrderBatchItem> Items { get; }

    /// <summary>Gets the lines that cannot become batches because they are not matched to a product.</summary>
    public IReadOnlyList<string> Excluded { get; }

    /// <summary>Gets or sets the target date text (yyyy-MM-dd); it defaults to the order's ship-by date.</summary>
    public string? TargetDate { get; set; }

    /// <summary>Gets or sets the priority text.</summary>
    public string? Priority { get; set; } = DefaultPriority.ToString(CultureInfo.InvariantCulture);

    /// <summary>Gets the selected items that still need a recipe.</summary>
    public IReadOnlyList<OrderBatchItem> MissingRecipes => [.. Items.Where(item => item.Selected && item.CreatedBatchId is null && !item.HasRecipe)];

    /// <summary>Creates the draft for an order.</summary>
    /// <param name="order">The order.</param>
    /// <param name="view">The order's single-order view, which carries its share of stock.</param>
    /// <param name="activeWorkflowIds">The active workflows; with exactly one, every item starts on it.</param>
    /// <returns>The draft.</returns>
    public static OrderBatchDraft Create(PlanOrder order, PlanViewModel view, IReadOnlyList<Guid> activeWorkflowIds)
    {
        ArgumentNullException.ThrowIfNull(order);
        ArgumentNullException.ThrowIfNull(view);
        ArgumentNullException.ThrowIfNull(activeWorkflowIds);
        Guid? onlyWorkflow = activeWorkflowIds.Count == 1 ? activeWorkflowIds[0] : null;
        OrderBatchItem[] items =
        [
            .. view.Groups.Select(group => new OrderBatchItem(group.VariantId, group.Title, group.Sku, group.Ordered, group.Make) { WorkflowId = onlyWorkflow }),
        ];
        string[] excluded = [.. view.Unmatched.Select(line => $"{line.Line.Quantity} × {line.Line.Description}")];
        return new OrderBatchDraft(order, items, excluded);
    }

    /// <summary>Applies what the server knows: recipes and the batches already made for this order.</summary>
    /// <param name="recipes">The variants with a saved recipe.</param>
    /// <param name="existing">The batches already made for this order (canceled ones excluded by the caller).</param>
    public void Apply(IReadOnlySet<Guid> recipes, IReadOnlyList<ProductionBatchResponse> existing)
    {
        ArgumentNullException.ThrowIfNull(recipes);
        ArgumentNullException.ThrowIfNull(existing);
        foreach (OrderBatchItem item in Items)
        {
            item.HasRecipe = recipes.Contains(item.VariantId);
            int before = item.ExistingBatches;
            item.ExistingBatches = existing.Count(batch => batch.VariantId == item.VariantId);

            // An item that already has a batch for this order starts unselected, so a second one is a deliberate choice.
            if (item.ExistingBatches > 0 && before == 0 && item.CreatedBatchId is null)
            {
                item.Selected = false;
            }
        }
    }

    /// <summary>Checks the draft and builds one request per selected item not yet created.</summary>
    /// <param name="requests">The requests, or empty when there is a problem.</param>
    /// <returns>Every problem found, or an empty list.</returns>
    public IReadOnlyList<string> Validate(out IReadOnlyList<OrderBatchRequest> requests)
    {
        List<string> problems = [];
        requests = [];
        OrderBatchItem[] selected = [.. Items.Where(item => item.Selected && item.CreatedBatchId is null)];
        if (selected.Length == 0)
        {
            problems.Add("Select at least one product to make.");
        }

        DateOnly? target = null;
        if (DateOnly.TryParseExact(TargetDate?.Trim(), DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out DateOnly date))
        {
            target = date;
        }
        else
        {
            problems.Add("Enter a target date.");
        }

        if (!int.TryParse(Priority?.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int priority) || priority > 1000)
        {
            problems.Add("The priority must be a whole number from 0 to 1000.");
        }

        List<OrderBatchRequest> built = [];
        foreach (OrderBatchItem item in selected)
        {
            if (!int.TryParse(item.Quantity?.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int quantity) || quantity <= 0)
            {
                problems.Add($"{item.Title}: enter a quantity of at least 1.");
            }

            if (item.WorkflowId is null)
            {
                problems.Add($"{item.Title}: choose a workflow.");
            }

            if (!item.HasRecipe)
            {
                problems.Add($"{item.Title}: create its recipe first.");
            }

            if (problems.Count == 0)
            {
                built.Add(new OrderBatchRequest(item, new CreateBatchContract
                {
                    WorkflowId = item.WorkflowId,
                    TargetDate = target,
                    Priority = priority,
                    Lines = [new BatchLineContract { VariantId = item.VariantId, Quantity = quantity }],
                    SourceOrder = new BatchSourceOrderContract { Channel = Order.Channel.ToString(), OrderId = Order.OrderId, OrderNumber = Order.Number },
                }));
            }
        }

        if (problems.Count == 0)
        {
            requests = built;
        }

        return problems;
    }
}

/// <summary>Checks a return address passed to another page, so only Order Planning pages are followed back.</summary>
public static class PlanningReturnUrl
{
    private const string Prefix = "order-planning/";

    /// <summary>Checks a return address.</summary>
    /// <param name="url">The address from the query string.</param>
    /// <returns>The address when it is a relative Order Planning page, otherwise <see langword="null"/>.</returns>
    public static string? Accept(string? url)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            return null;
        }

        string trimmed = url.Trim();
        return trimmed.StartsWith(Prefix, StringComparison.Ordinal)
            && !trimmed.Contains("//", StringComparison.Ordinal)
            && !trimmed.Contains(':', StringComparison.Ordinal)
            && !trimmed.Contains('\\', StringComparison.Ordinal)
                ? trimmed
                : null;
    }
}
