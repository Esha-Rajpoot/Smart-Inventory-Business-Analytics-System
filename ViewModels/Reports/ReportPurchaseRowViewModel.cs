namespace smart_inventory.ViewModels.Reports;

public sealed class ReportPurchaseRowViewModel
{
    public int PurchaseId { get; init; }
    public DateTimeOffset PurchaseDate { get; init; }
    public string SupplierName { get; init; } = string.Empty;
    public decimal TotalAmount { get; init; }
}
