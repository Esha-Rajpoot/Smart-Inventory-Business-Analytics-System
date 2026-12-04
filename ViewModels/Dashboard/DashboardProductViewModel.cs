namespace smart_inventory.ViewModels.Dashboard;

public sealed class DashboardProductViewModel
{
    public int ProductId { get; init; }
    public string ProductName { get; init; } = string.Empty;
    public string CategoryName { get; init; } = string.Empty;
    public bool IsActive { get; init; }
    public decimal AvailableQuantity { get; init; }
    public decimal MinimumStock { get; init; }
    public bool IsLowStock { get; init; }
}
