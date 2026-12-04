using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using smart_inventory.Configuration;
using smart_inventory.Data;
using smart_inventory.Models.Identity;

namespace smart_inventory.Authorization;

public sealed class ApprovedStaffAuthorizationHandler(ApplicationDbContext db)
    : AuthorizationHandler<ApprovedStaffRequirement>
{
    protected override async Task HandleRequirementAsync(
        AuthorizationHandlerContext context,
        ApprovedStaffRequirement requirement)
    {
        var principal = context.User;
        if (!principal.IsInRole(AppRoleNames.Staff) ||
            principal.IsInRole(AppRoleNames.Admin) ||
            principal.IsInRole(AppRoleNames.SuperAdmin))
        {
            context.Succeed(requirement);
            return;
        }

        var userId = principal.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrWhiteSpace(userId))
        {
            return;
        }

        var approvalStatus = await db.Users
            .AsNoTracking()
            .Where(user => user.Id == userId)
            .Select(user => (StaffApprovalStatus?)user.ApprovalStatus)
            .SingleOrDefaultAsync();

        if (approvalStatus == StaffApprovalStatus.Approved)
        {
            context.Succeed(requirement);
        }
    }
}
