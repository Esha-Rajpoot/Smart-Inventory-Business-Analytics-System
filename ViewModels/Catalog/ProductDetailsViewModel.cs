namespace smart_inventory.ViewModels.Catalog;

public sealed class ProductDetailsViewModel
{
    public int ProductId { get; init; }
    public string ProductName { get; init; } = string.Empty;
    public int CategoryId { get; init; }
    public string CategoryName { get; init; } = string.Empty;
    public bool CategoryIsActive { get; init; }
    public decimal MinimumStock { get; init; }
    public bool IsActive { get; init; }
}
