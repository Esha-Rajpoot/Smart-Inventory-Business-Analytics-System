using Microsoft.AspNetCore.Mvc.Rendering;

namespace smart_inventory.ViewModels.Inventory;

public sealed class InventoryIndexViewModel
{
    public string? Search { get; init; }
    public int? CategoryId { get; init; }
    public IReadOnlyList<SelectListItem> Categories { get; init; } = [];
    public IReadOnlyList<InventoryProductViewModel> Products { get; init; } = [];
    public int LowStockCount => Products.Count(product => product.IsLowStock);
}
