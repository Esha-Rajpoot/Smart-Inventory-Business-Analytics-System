namespace smart_inventory.Models.Entities;

public class SaleDetail
{
    public int SaleDetailId { get; set; }
    public int SaleId { get; set; }
    public int BatchId { get; set; }
    public decimal Quantity { get; set; }
    public decimal UnitSalePrice { get; set; }

    public Sale Sale { get; set; } = null!;
    public StockBatch StockBatch { get; set; } = null!;
}
