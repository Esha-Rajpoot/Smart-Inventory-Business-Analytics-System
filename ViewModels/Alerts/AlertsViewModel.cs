using smart_inventory.ViewModels.Inventory;

namespace smart_inventory.ViewModels.Alerts;

public sealed class AlertsViewModel
{
    public int LowStockProductCount { get; init; }
    public int OutOfStockProductCount { get; init; }
    public int ProductsRequiringAttentionCount { get; init; }
    public IReadOnlyList<InventoryProductViewModel> LowStockProducts { get; init; } = [];
    public IReadOnlyList<InventoryProductViewModel> OutOfStockProducts { get; init; } = [];
}
