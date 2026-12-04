using System.ComponentModel.DataAnnotations;

namespace smart_inventory.ViewModels.Catalog;

public sealed class CategoryFormViewModel
{
    public int CategoryId { get; set; }

    [Required, StringLength(100)]
    [Display(Name = "Category name")]
    public string CategoryName { get; set; } = string.Empty;

    [StringLength(500)]
    public string? Description { get; set; }
}
