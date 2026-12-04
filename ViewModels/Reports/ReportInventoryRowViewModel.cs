namespace smart_inventory.ViewModels.Reports;

public sealed class ReportInventoryRowViewModel
{
    public string ProductName { get; init; } = string.Empty;
    public string CategoryName { get; init; } = string.Empty;
    public bool IsActive { get; init; }
    public decimal AvailableQuantity { get; init; }
    public decimal MinimumStock { get; init; }
    public string StockStatus { get; init; } = string.Empty;
}
