namespace smart_inventory.ViewModels.Reports;

public sealed class ReportSaleRowViewModel
{
    public int SaleId { get; init; }
    public DateTimeOffset SaleDate { get; init; }
    public string RecordedBy { get; init; } = string.Empty;
    public decimal TotalAmount { get; init; }
}
