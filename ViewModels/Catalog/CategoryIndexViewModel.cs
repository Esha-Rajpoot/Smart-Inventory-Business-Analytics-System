namespace smart_inventory.ViewModels.Catalog;

public sealed class CategoryIndexViewModel
{
    public string? Search { get; init; }
    public IReadOnlyList<CategoryListItemViewModel> Categories { get; init; } = [];
}
