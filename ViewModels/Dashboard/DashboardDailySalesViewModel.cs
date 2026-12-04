namespace smart_inventory.ViewModels.Dashboard;

public sealed class DashboardDailySalesViewModel
{
    public DateOnly Date { get; init; }
    public decimal TotalAmount { get; init; }
}
