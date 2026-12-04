namespace smart_inventory.ViewModels.Sales;

public sealed class SaleDetailsLineViewModel
{
    public string ProductName { get; init; } = string.Empty;
    public string BatchNumber { get; init; } = string.Empty;
    public decimal Quantity { get; init; }
    public decimal UnitSalePrice { get; init; }
    public decimal LineTotal { get; init; }
}
