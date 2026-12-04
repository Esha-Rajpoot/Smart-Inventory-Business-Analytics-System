using Microsoft.AspNetCore.Mvc.Rendering;

namespace smart_inventory.ViewModels.Purchases;

public sealed class PurchaseIndexViewModel
{
    public string? Search { get; init; }
    public int? SupplierId { get; init; }
    public DateOnly? FromDate { get; init; }
    public DateOnly? ToDate { get; init; }
    public IReadOnlyList<SelectListItem> Suppliers { get; init; } = [];
    public IReadOnlyList<PurchaseListItemViewModel> Purchases { get; init; } = [];
}
