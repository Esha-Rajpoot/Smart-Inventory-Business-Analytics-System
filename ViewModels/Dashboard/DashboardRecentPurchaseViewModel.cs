namespace smart_inventory.ViewModels.Dashboard;

public sealed class DashboardRecentPurchaseViewModel
{
    public int PurchaseId { get; init; }
    public DateTimeOffset PurchaseDate { get; init; }
    public string SupplierName { get; init; } = string.Empty;
    public decimal TotalAmount { get; init; }
}
