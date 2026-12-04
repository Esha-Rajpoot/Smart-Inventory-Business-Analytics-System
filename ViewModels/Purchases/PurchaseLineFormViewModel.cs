using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc.Rendering;

namespace smart_inventory.ViewModels.Purchases;

public sealed class PurchaseLineFormViewModel
{
    [Range(1, int.MaxValue, ErrorMessage = "Select an active product.")]
    [Display(Name = "Product")]
    public int ProductId { get; set; }

    [Range(typeof(decimal), "0.001", "999999999999999.999", ErrorMessage = "Quantity must be greater than zero.")]
    public decimal Quantity { get; set; }

    [Range(typeof(decimal), "0", "9999999999999999.99", ErrorMessage = "Unit cost must be zero or greater and fit the supported precision.")]
    [Display(Name = "Unit purchase cost")]
    public decimal UnitCost { get; set; }

    [Required, StringLength(80)]
    [Display(Name = "Batch number")]
    public string BatchNumber { get; set; } = string.Empty;

    [Display(Name = "Expiry date (optional)")]
    public DateOnly? ExpiryDate { get; set; }

    public IReadOnlyList<SelectListItem> Products { get; set; } = [];
}
