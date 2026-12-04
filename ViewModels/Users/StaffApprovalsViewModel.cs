namespace smart_inventory.ViewModels.Users;

public sealed class StaffApprovalsViewModel
{
    public IReadOnlyList<StaffApplicationItemViewModel> Applications { get; init; } =
        Array.Empty<StaffApplicationItemViewModel>();
}
