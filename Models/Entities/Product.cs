using System.ComponentModel.DataAnnotations;

namespace smart_inventory.Models.Entities;

public class Product
{
    public int ProductId { get; set; }
    public int CategoryId { get; set; }

    [Required, StringLength(150)]
    public string ProductName { get; set; } = string.Empty;

    [Range(typeof(decimal), "0", "999999999999999.999")]
    public decimal MinimumStock { get; set; }
    public bool IsActive { get; set; } = true;

    public Category Category { get; set; } = null!;
    public ICollection<StockBatch> StockBatches { get; set; } = new List<StockBatch>();
}
