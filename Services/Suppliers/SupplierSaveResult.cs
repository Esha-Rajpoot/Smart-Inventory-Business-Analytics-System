namespace smart_inventory.Services.Suppliers;

public enum SupplierSaveStatus
{
    Success,
    NotFound,
    DuplicateName,
    Failed
}

public sealed record SupplierSaveResult(SupplierSaveStatus Status, string? Message = null)
{
    public bool Succeeded => Status == SupplierSaveStatus.Success;
}
