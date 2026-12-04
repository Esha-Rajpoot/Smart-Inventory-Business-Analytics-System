namespace smart_inventory.Services.Catalog;

public enum CatalogSaveStatus
{
    Success,
    NotFound,
    DuplicateName,
    InvalidCategory,
    Failed
}

public sealed record CatalogSaveResult(CatalogSaveStatus Status, string? Message = null)
{
    public bool Succeeded => Status == CatalogSaveStatus.Success;
}
