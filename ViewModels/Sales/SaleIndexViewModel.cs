namespace smart_inventory.ViewModels.Sales;

public sealed class SaleIndexViewModel
{
    public string? Search { get; init; }
    public DateOnly? FromDate { get; init; }
    public DateOnly? ToDate { get; init; }
    public IReadOnlyList<SaleListItemViewModel> Sales { get; init; } = [];
}
