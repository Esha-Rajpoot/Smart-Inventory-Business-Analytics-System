namespace smart_inventory.ViewModels.Suppliers;

public sealed class SupplierDetailsViewModel
{
    public int SupplierId { get; init; }
    public string Name { get; init; } = string.Empty;
    public string? Contact { get; init; }
    public string? Email { get; init; }
    public string? Address { get; init; }
    public bool IsActive { get; init; }
    public int PurchaseCount { get; init; }
}
