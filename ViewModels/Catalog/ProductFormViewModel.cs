using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc.Rendering;

namespace smart_inventory.ViewModels.Catalog;

public sealed class ProductFormViewModel
{
    public int ProductId { get; set; }

    [Range(1, int.MaxValue, ErrorMessage = "Select a category.")]
    [Display(Name = "Category")]
    public int CategoryId { get; set; }

    [Required, StringLength(150)]
    [Display(Name = "Product name")]
    public string ProductName { get; set; } = string.Empty;

    [Range(typeof(decimal), "0", "999999999999999.999", ErrorMessage = "Minimum stock must be zero or greater.")]
    [Display(Name = "Minimum stock")]
    public decimal MinimumStock { get; set; }

    public IReadOnlyList<SelectListItem> Categories { get; set; } = [];
}
