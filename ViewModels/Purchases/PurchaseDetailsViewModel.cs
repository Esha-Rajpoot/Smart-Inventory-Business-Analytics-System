namespace smart_inventory.ViewModels.Purchases;

public sealed class PurchaseDetailsViewModel
{
    public int PurchaseId { get; init; }
    public string SupplierName { get; init; } = string.Empty;
    public string RecordedBy { get; init; } = string.Empty;
    public DateTimeOffset PurchaseDate { get; init; }
    public decimal TotalAmount { get; init; }
    public string Status { get; init; } = string.Empty;
    public IReadOnlyList<PurchaseDetailsLineViewModel> Lines { get; init; } = [];
}
