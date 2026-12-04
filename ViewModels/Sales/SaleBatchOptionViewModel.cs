namespace smart_inventory.ViewModels.Sales;

public sealed class SaleBatchOptionViewModel
{
    public int BatchId { get; init; }
    public int ProductId { get; init; }
    public string BatchNumber { get; init; } = string.Empty;
    public decimal QuantityAvailable { get; init; }
    public DateOnly? ExpiryDate { get; init; }
}
