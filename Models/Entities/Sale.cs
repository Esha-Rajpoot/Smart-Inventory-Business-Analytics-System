using System.ComponentModel.DataAnnotations;
using smart_inventory.Models.Identity;

namespace smart_inventory.Models.Entities;

public class Sale
{
    public int SaleId { get; set; }

    [Required, StringLength(450)]
    public string UserId { get; set; } = string.Empty;

    public DateTimeOffset SaleDate { get; set; } = DateTimeOffset.UtcNow;
    public decimal TotalAmount { get; set; }

    [Required, StringLength(30)]
    public string Status { get; set; } = "Recorded";

    public ApplicationUser User { get; set; } = null!;
    public ICollection<SaleDetail> SaleDetails { get; set; } = new List<SaleDetail>();
}
