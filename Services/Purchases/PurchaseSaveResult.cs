namespace smart_inventory.Services.Purchases;

public enum PurchaseSaveStatus
{
    Success,
    DuplicateSubmission,
    SupplierUnavailable,
    ProductUnavailable,
    InvalidLines,
    Failed
}

public sealed record PurchaseSaveResult(PurchaseSaveStatus Status, int? PurchaseId = null, string? Message = null)
{
    public bool Succeeded => Status == PurchaseSaveStatus.Success;
}
