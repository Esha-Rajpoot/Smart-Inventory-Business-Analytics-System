using smart_inventory.ViewModels.Dashboard;

namespace smart_inventory.ViewModels.Analytics;

public sealed class AnalyticsViewModel
{
    public int ActiveProductCount { get; init; }
    public int ActiveSupplierCount { get; init; }
    public int ProductsWithStockCount { get; init; }
    public int ZeroStockProductCount { get; init; }
    public int LowStockProductCount { get; init; }
    public decimal SalesRevenueLastSevenDays { get; init; }
    public DashboardFinancialViewModel Financial { get; init; } = new();
    public IReadOnlyList<DashboardProductViewModel> InventoryProducts { get; init; } = [];
    public IReadOnlyList<DashboardProductViewModel> InStockProducts { get; init; } = [];
    public IReadOnlyList<DashboardProductViewModel> ZeroStockProducts { get; init; } = [];
    public IReadOnlyList<DashboardProductViewModel> LowStockProducts { get; init; } = [];
}
