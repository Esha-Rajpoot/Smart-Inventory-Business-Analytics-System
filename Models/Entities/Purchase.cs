using System.ComponentModel.DataAnnotations;
using smart_inventory.Models.Identity;

namespace smart_inventory.Models.Entities;

public class Purchase
{
    public int PurchaseId { get; set; }
    public Guid SubmissionKey { get; set; } = Guid.NewGuid();
    public int SupplierId { get; set; }

    [Required, StringLength(450)]
    public string UserId { get; set; } = string.Empty;

    public DateTimeOffset PurchaseDate { get; set; } = DateTimeOffset.UtcNow;
    public decimal TotalAmount { get; set; }

    [Required, StringLength(30)]
    public string Status { get; set; } = "Recorded";

    public Supplier Supplier { get; set; } = null!;
    public ApplicationUser User { get; set; } = null!;
    public ICollection<PurchaseDetail> PurchaseDetails { get; set; } = new List<PurchaseDetail>();
}
