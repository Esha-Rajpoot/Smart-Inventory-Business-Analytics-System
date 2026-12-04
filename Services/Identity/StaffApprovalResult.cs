namespace smart_inventory.Services.Identity;

public enum StaffApprovalResult
{
    Succeeded,
    NotFound,
    NotStaff,
    EmailNotVerified,
    AlreadyProcessed,
    Failed
}
