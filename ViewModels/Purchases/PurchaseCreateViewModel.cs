using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc.Rendering;

namespace smart_inventory.ViewModels.Purchases;

public sealed class PurchaseCreateViewModel
{
    [Required]
    [Range(1, int.MaxValue, ErrorMessage = "Select an active supplier.")]
    [Display(Name = "Supplier")]
    public int SupplierId { get; set; }

    [Required]
    [Display(Name = "Purchase date")]
    public DateTimeOffset PurchaseDate { get; set; } = DateTimeOffset.UtcNow;

    [Required]
    public Guid SubmissionKey { get; set; }

    [MinLength(1, ErrorMessage = "Add at least one purchase line.")]
    public List<PurchaseLineFormViewModel> Lines { get; set; } = [new()];

    public IReadOnlyList<SelectListItem> Suppliers { get; set; } = [];
}
