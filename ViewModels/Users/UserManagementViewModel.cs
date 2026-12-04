using smart_inventory.Models.Identity;

namespace smart_inventory.ViewModels.Users;

public sealed class UserManagementViewModel
{
    public IReadOnlyList<UserListItemViewModel> Users { get; init; } = [];
}

public sealed class UserListItemViewModel
{
    public string Id { get; init; } = string.Empty;
    public string FullName { get; init; } = string.Empty;
    public string Email { get; init; } = string.Empty;
    public string Role { get; init; } = string.Empty;
    public bool IsActive { get; init; }
    public bool EmailConfirmed { get; init; }
    public StaffApprovalStatus ApprovalStatus { get; init; }
}
