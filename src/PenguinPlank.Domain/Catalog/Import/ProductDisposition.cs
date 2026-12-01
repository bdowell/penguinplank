namespace PenguinPlank.Domain.Catalog.Import;

/// <summary>The product action for one plan row.</summary>
/// <param name="Kind">The kind of action.</param>
/// <param name="ProductId">The existing product id when <paramref name="Kind"/> is <see cref="ProductDispositionKind.UseExisting"/>; otherwise <see langword="null"/>.</param>
public sealed record ProductDisposition(ProductDispositionKind Kind, Guid? ProductId)
{
    /// <summary>Gets the disposition for rows with no product action.</summary>
    public static ProductDisposition NotApplicable { get; } = new(ProductDispositionKind.NotApplicable, null);

    /// <summary>Gets the disposition that creates a new product.</summary>
    public static ProductDisposition CreateNew { get; } = new(ProductDispositionKind.CreateNew, null);

    /// <summary>Creates the disposition that reuses an existing product.</summary>
    /// <param name="productId">The existing product id.</param>
    /// <returns>The disposition.</returns>
    public static ProductDisposition UseExisting(Guid productId)
    {
        return new ProductDisposition(ProductDispositionKind.UseExisting, productId);
    }
}
