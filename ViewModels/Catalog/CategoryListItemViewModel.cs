namespace smart_inventory.ViewModels.Catalog;

public sealed class CategoryListItemViewModel
{
    public int CategoryId { get; init; }
    public string CategoryName { get; init; } = string.Empty;
    public string? Description { get; init; }
    public bool IsActive { get; init; }
    public int ProductCount { get; init; }
}
