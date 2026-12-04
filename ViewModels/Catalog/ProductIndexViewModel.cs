using Microsoft.AspNetCore.Mvc.Rendering;

namespace smart_inventory.ViewModels.Catalog;

public sealed class ProductIndexViewModel
{
    public string? Search { get; init; }
    public int? CategoryId { get; init; }
    public IReadOnlyList<SelectListItem> Categories { get; init; } = [];
    public IReadOnlyList<ProductListItemViewModel> Products { get; init; } = [];
}
