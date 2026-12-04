namespace smart_inventory.ViewModels.Catalog;

public sealed class ProductListItemViewModel
{
    public int ProductId { get; init; }
    public int CategoryId { get; init; }
    public string ProductName { get; init; } = string.Empty;
    public string CategoryName { get; init; } = string.Empty;
    public decimal MinimumStock { get; init; }
    public bool IsActive { get; init; }
}
