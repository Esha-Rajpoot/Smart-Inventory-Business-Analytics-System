namespace smart_inventory.ViewModels.Inventory;

public sealed class InventoryProductViewModel
{
    public int ProductId { get; init; }
    public string ProductName { get; init; } = string.Empty;
    public string CategoryName { get; init; } = string.Empty;
    public bool IsActive { get; init; }
    public decimal AvailableQuantity { get; init; }
    public decimal MinimumStock { get; init; }
    public bool IsLowStock => AvailableQuantity <= MinimumStock;
    public IReadOnlyList<InventoryBatchViewModel> Batches { get; init; } = [];
}
