namespace smart_inventory.ViewModels.Suppliers;

public sealed class SupplierIndexViewModel
{
    public string? Search { get; init; }
    public string StatusFilter { get; init; } = "all";
    public IReadOnlyList<SupplierListItemViewModel> Suppliers { get; init; } = [];
}
