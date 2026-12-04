using System.ComponentModel.DataAnnotations;

namespace smart_inventory.ViewModels.Sales;

public sealed class SaleLineFormViewModel
{
    [Range(1, int.MaxValue, ErrorMessage = "Select a product.")]
    public int ProductId { get; set; }

    [Range(1, int.MaxValue, ErrorMessage = "Select a stock batch.")]
    public int BatchId { get; set; }

    [Range(typeof(decimal), "0.001", "999999999999999.999", ErrorMessage = "Quantity must be greater than zero.")]
    public decimal Quantity { get; set; }

    [Range(typeof(decimal), "0.01", "9999999999999999.99", ErrorMessage = "Unit sale price must be greater than zero.")]
    [Display(Name = "Unit sale price")]
    public decimal UnitSalePrice { get; set; }
}
