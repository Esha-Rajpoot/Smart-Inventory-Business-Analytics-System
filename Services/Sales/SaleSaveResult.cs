namespace smart_inventory.Services.Sales;

public enum SaleSaveStatus
{
    Success,
    InvalidLines,
    ProductUnavailable,
    InsufficientStock,
    Failed
}

public sealed record SaleSaveResult(SaleSaveStatus Status, int? SaleId = null, string? Message = null)
{
    public bool Succeeded => Status == SaleSaveStatus.Success;
}
