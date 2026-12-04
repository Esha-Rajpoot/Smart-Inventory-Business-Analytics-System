namespace smart_inventory.ViewModels.Purchases;

public sealed class PurchaseDetailsLineViewModel
{
    public string ProductName { get; init; } = string.Empty;
    public string BatchNumber { get; init; } = string.Empty;
    public decimal Quantity { get; init; }
    public decimal UnitCost { get; init; }
    public decimal LineTotal => Quantity * UnitCost;
    public DateOnly? ExpiryDate { get; init; }
}
