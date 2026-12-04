namespace smart_inventory.ViewModels.Dashboard;

public sealed class DashboardRecentSaleViewModel
{
    public int SaleId { get; init; }
    public DateTimeOffset SaleDate { get; init; }
    public string RecordedBy { get; init; } = string.Empty;
    public decimal TotalAmount { get; init; }
}
