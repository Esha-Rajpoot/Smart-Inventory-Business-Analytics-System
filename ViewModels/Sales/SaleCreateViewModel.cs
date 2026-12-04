using System.ComponentModel.DataAnnotations;

namespace smart_inventory.ViewModels.Sales;

public sealed class SaleCreateViewModel
{
    [Display(Name = "Sale date")]
    public DateTimeOffset SaleDate { get; set; } = DateTimeOffset.UtcNow;

    [MinLength(1, ErrorMessage = "Add at least one sale line.")]
    public List<SaleLineFormViewModel> Lines { get; set; } = [new()];

    public IReadOnlyList<SaleProductOptionViewModel> Products { get; set; } = [];
    public IReadOnlyList<SaleBatchOptionViewModel> Batches { get; set; } = [];
}
