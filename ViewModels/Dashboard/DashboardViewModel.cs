namespace smart_inventory.ViewModels.Dashboard;

public sealed class DashboardViewModel
{
    public int ActiveProductCount { get; init; }
    public int ActiveSupplierCount { get; init; }
    public int ProductsWithStockCount { get; init; }
    public int LowStockProductCount { get; init; }
    public IReadOnlyList<DashboardProductViewModel> InventoryOverview { get; init; } = [];
    public IReadOnlyList<DashboardProductViewModel> LowStockProducts { get; init; } = [];
    public DashboardFinancialViewModel? FinancialAnalytics { get; init; }
}
