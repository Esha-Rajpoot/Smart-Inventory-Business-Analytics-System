namespace smart_inventory.ViewModels.Dashboard;

public sealed class DashboardFinancialViewModel
{
    public int TotalRecordedPurchases { get; init; }
    public decimal TotalPurchaseValue { get; init; }
    public int TotalRecordedSales { get; init; }
    public decimal TotalSalesRevenue { get; init; }
    public decimal MaximumDailySales { get; init; }
    public IReadOnlyList<DashboardRecentSaleViewModel> RecentSales { get; init; } = [];
    public IReadOnlyList<DashboardRecentPurchaseViewModel> RecentPurchases { get; init; } = [];
    public IReadOnlyList<DashboardDailySalesViewModel> SalesByDay { get; init; } = [];
}
