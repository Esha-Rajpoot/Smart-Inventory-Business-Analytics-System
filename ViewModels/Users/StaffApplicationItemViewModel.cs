using smart_inventory.Models.Identity;

namespace smart_inventory.ViewModels.Users;

public sealed class StaffApplicationItemViewModel
{
    public string UserId { get; init; } = string.Empty;
    public string FullName { get; init; } = string.Empty;
    public string Email { get; init; } = string.Empty;
    public DateTimeOffset RegisteredAt { get; init; }
    public bool EmailConfirmed { get; init; }
    public bool IsActive { get; init; }
    public StaffApprovalStatus ApprovalStatus { get; init; }
}
