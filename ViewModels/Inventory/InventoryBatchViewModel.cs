namespace smart_inventory.ViewModels.Inventory;

public sealed class InventoryBatchViewModel
{
    public string BatchNumber { get; init; } = string.Empty;
    public decimal QuantityAvailable { get; init; }
    public DateOnly? ExpiryDate { get; init; }
}
