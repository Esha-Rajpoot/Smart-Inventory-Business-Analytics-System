namespace smart_inventory.ViewModels.Sales;

public sealed class SaleDetailsViewModel
{
    public int SaleId { get; init; }
    public DateTimeOffset SaleDate { get; init; }
    public string RecordedBy { get; init; } = string.Empty;
    public decimal TotalAmount { get; init; }
    public string Status { get; init; } = string.Empty;
    public IReadOnlyList<SaleDetailsLineViewModel> Lines { get; init; } = [];
}
