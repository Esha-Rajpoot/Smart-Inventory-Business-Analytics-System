namespace smart_inventory.ViewModels.Reports;

public sealed class ReportsViewModel
{
    public DateOnly? SalesFromDate { get; init; }
    public DateOnly? SalesToDate { get; init; }
    public DateOnly? PurchaseFromDate { get; init; }
    public DateOnly? PurchaseToDate { get; init; }
    public bool IsSalesDateRangeValid { get; init; } = true;
    public bool IsPurchaseDateRangeValid { get; init; } = true;
    public string? SalesDateRangeError { get; init; }
    public string? PurchaseDateRangeError { get; init; }
    public int TotalSalesCount { get; init; }
    public decimal TotalSalesRevenue { get; init; }
    public int TotalPurchaseCount { get; init; }
    public decimal TotalPurchaseValue { get; init; }
    public IReadOnlyList<ReportSaleRowViewModel> Sales { get; init; } = [];
    public IReadOnlyList<ReportPurchaseRowViewModel> Purchases { get; init; } = [];
    public IReadOnlyList<ReportInventoryRowViewModel> Inventory { get; init; } = [];
}
