using System.ComponentModel.DataAnnotations;

namespace smart_inventory.Models.Entities;

public class StockBatch
{
    public int BatchId { get; set; }
    public int ProductId { get; set; }

    [Required, StringLength(80)]
    public string BatchNumber { get; set; } = string.Empty;

    public decimal QuantityAvailable { get; set; }
    public decimal UnitPurchaseCost { get; set; }
    public DateOnly? ExpiryDate { get; set; }

    public Product Product { get; set; } = null!;
    public ICollection<PurchaseDetail> PurchaseDetails { get; set; } = new List<PurchaseDetail>();
    public ICollection<SaleDetail> SaleDetails { get; set; } = new List<SaleDetail>();
}
