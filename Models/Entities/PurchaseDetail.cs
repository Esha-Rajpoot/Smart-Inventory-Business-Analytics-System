namespace smart_inventory.Models.Entities;

public class PurchaseDetail
{
    public int PurchaseDetailId { get; set; }
    public int PurchaseId { get; set; }
    public int BatchId { get; set; }
    public decimal Quantity { get; set; }
    public decimal UnitCost { get; set; }

    public Purchase Purchase { get; set; } = null!;
    public StockBatch StockBatch { get; set; } = null!;
}
