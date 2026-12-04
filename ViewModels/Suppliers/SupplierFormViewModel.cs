using System.ComponentModel.DataAnnotations;

namespace smart_inventory.ViewModels.Suppliers;

public sealed class SupplierFormViewModel
{
    public int SupplierId { get; set; }

    [Required, StringLength(150)]
    [Display(Name = "Supplier name")]
    public string Name { get; set; } = string.Empty;

    [StringLength(50)]
    [Display(Name = "Contact number")]
    public string? Contact { get; set; }

    [EmailAddress, StringLength(254)]
    public string? Email { get; set; }

    [StringLength(500)]
    public string? Address { get; set; }
}
