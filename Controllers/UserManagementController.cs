using System.Data;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using smart_inventory.Authorization;
using smart_inventory.Configuration;
using smart_inventory.Data;
using smart_inventory.Models.Entities;
using smart_inventory.Models.Identity;
using smart_inventory.ViewModels.Users;

namespace smart_inventory.Controllers;

[Authorize(Policy = AppPolicies.ManageUsers)]
public class UserManagementController(
    ApplicationDbContext db,
    UserManager<ApplicationUser> userManager,
    RoleManager<IdentityRole> roleManager) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Index()
    {
        var users = await userManager.Users.OrderBy(user => user.FullName).ToListAsync();
        var items = new List<UserListItemViewModel>(users.Count);
        foreach (var user in users)
        {
            var roles = await userManager.GetRolesAsync(user);
            items.Add(new UserListItemViewModel
            {
                Id = user.Id,
                FullName = user.FullName,
                Email = user.Email ?? string.Empty,
                Role = roles.FirstOrDefault() ?? "Unassigned",
                IsActive = user.IsActive,
                EmailConfirmed = user.EmailConfirmed,
                ApprovalStatus = user.ApprovalStatus
            });
        }

        return View(new UserManagementViewModel { Users = items });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ChangeRole(string userId, string roleName)
    {
        if (roleName is not (AppRoleNames.Admin or AppRoleNames.Staff) ||
            !await roleManager.RoleExistsAsync(roleName))
        {
            return BadRequest("Only the Admin and Staff roles can be assigned here.");
        }

        var user = await userManager.FindByIdAsync(userId);
        if (user is null)
        {
            return NotFound();
        }

        var actorUserId = userManager.GetUserId(User);
        if (actorUserId is null)
        {
            return Forbid();
        }

        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);

        if (user.Id == actorUserId)
        {
            TempData["ErrorMessage"] = "You cannot change your own role.";
            return RedirectToAction(nameof(Index));
        }

        if (!user.EmailConfirmed)
        {
            TempData["ErrorMessage"] = "Verify the user's email before changing their role.";
            return RedirectToAction(nameof(Index));
        }

        var currentRoles = await userManager.GetRolesAsync(user);
        if (currentRoles.Contains(AppRoleNames.SuperAdmin, StringComparer.Ordinal))
        {
            TempData["ErrorMessage"] = "A Super Admin role cannot be changed from user management.";
            return RedirectToAction(nameof(Index));
        }

        if (roleName == AppRoleNames.Admin &&
            currentRoles.Contains(AppRoleNames.Staff, StringComparer.Ordinal) &&
            user.ApprovalStatus != StaffApprovalStatus.Approved)
        {
            TempData["ErrorMessage"] = "A Staff application must be approved before it can be assigned Admin access.";
            return RedirectToAction(nameof(Index));
        }

        if (currentRoles.Count == 1 && currentRoles.Contains(roleName, StringComparer.Ordinal))
        {
            TempData["StatusMessage"] = "The user already has that role.";
            return RedirectToAction(nameof(Index));
        }

        try
        {
            var oldValues = JsonSerializer.Serialize(new
            {
                UserId = user.Id,
                Roles = currentRoles.OrderBy(role => role, StringComparer.Ordinal).ToArray(),
                user.IsActive
            });

            foreach (var currentRole in currentRoles)
            {
                var removeResult = await userManager.RemoveFromRoleAsync(user, currentRole);
                if (!removeResult.Succeeded)
                {
                    await transaction.RollbackAsync();
                    TempData["ErrorMessage"] = "The user's role was not changed. Try again.";
                    return RedirectToAction(nameof(Index));
                }
            }

            var addResult = await userManager.AddToRoleAsync(user, roleName);
            if (!addResult.Succeeded)
            {
                await transaction.RollbackAsync();
                TempData["ErrorMessage"] = "The user's role was not changed. Try again.";
                return RedirectToAction(nameof(Index));
            }

            var stampResult = await userManager.UpdateSecurityStampAsync(user);
            if (!stampResult.Succeeded)
            {
                await transaction.RollbackAsync();
                TempData["ErrorMessage"] = "The user's role was not changed. Try again.";
                return RedirectToAction(nameof(Index));
            }

            db.AuditLogs.Add(CreateUserAudit(actorUserId, user.Id, "RoleChanged", oldValues,
                JsonSerializer.Serialize(new
                {
                    UserId = user.Id,
                    Roles = new[] { roleName },
                    user.IsActive
                })));
            await db.SaveChangesAsync();
            await transaction.CommitAsync();
        }
        catch
        {
            await transaction.RollbackAsync();
            throw;
        }

        TempData["StatusMessage"] = "The user's role was updated.";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SetActive(string userId, bool isActive)
    {
        var user = await userManager.FindByIdAsync(userId);
        if (user is null)
        {
            return NotFound();
        }

        var actorUserId = userManager.GetUserId(User);
        if (actorUserId is null)
        {
            return Forbid();
        }

        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);

        if (user.Id == userManager.GetUserId(User) && !isActive)
        {
            TempData["ErrorMessage"] = "You cannot deactivate your own signed-in account.";
            return RedirectToAction(nameof(Index));
        }

        if (isActive && !user.EmailConfirmed)
        {
            TempData["ErrorMessage"] = "The user must verify their email before the account can be activated.";
            return RedirectToAction(nameof(Index));
        }

        var roles = await userManager.GetRolesAsync(user);
        if (isActive && roles.Contains(AppRoleNames.Staff, StringComparer.Ordinal) &&
            user.ApprovalStatus != StaffApprovalStatus.Approved)
        {
            TempData["ErrorMessage"] = "Pending or rejected Staff applications must be approved through Staff Approvals.";
            return RedirectToAction(nameof(Index));
        }

        if (!isActive && roles.Contains(AppRoleNames.SuperAdmin, StringComparer.Ordinal))
        {
            var otherActiveSuperAdmins = (await userManager.GetUsersInRoleAsync(AppRoleNames.SuperAdmin))
                .Count(candidate => candidate.Id != user.Id && candidate.IsActive && candidate.EmailConfirmed);
            if (otherActiveSuperAdmins == 0)
            {
                TempData["ErrorMessage"] = "The last active Super Admin account cannot be deactivated.";
                return RedirectToAction(nameof(Index));
            }
        }

        if (user.IsActive == isActive)
        {
            TempData["StatusMessage"] = isActive ? "The account is already active." : "The account is already deactivated.";
            return RedirectToAction(nameof(Index));
        }

        try
        {
            var oldValues = JsonSerializer.Serialize(new { UserId = user.Id, user.IsActive });
            user.IsActive = isActive;
            var updateResult = await userManager.UpdateAsync(user);
            if (!updateResult.Succeeded)
            {
                await transaction.RollbackAsync();
                TempData["ErrorMessage"] = "The account status was not changed. Try again.";
                return RedirectToAction(nameof(Index));
            }

            var stampResult = await userManager.UpdateSecurityStampAsync(user);
            if (!stampResult.Succeeded)
            {
                await transaction.RollbackAsync();
                TempData["ErrorMessage"] = "The account status was not changed. Try again.";
                return RedirectToAction(nameof(Index));
            }

            db.AuditLogs.Add(CreateUserAudit(actorUserId, user.Id,
                isActive ? "Activated" : "Deactivated", oldValues,
                JsonSerializer.Serialize(new { UserId = user.Id, user.IsActive })));
            await db.SaveChangesAsync();
            await transaction.CommitAsync();
        }
        catch
        {
            await transaction.RollbackAsync();
            throw;
        }

        TempData["StatusMessage"] = isActive ? "The account is active." : "The account is deactivated.";
        return RedirectToAction(nameof(Index));
    }

    private static AuditLog CreateUserAudit(
        string actorUserId,
        string targetUserId,
        string action,
        string oldValues,
        string newValues) => new()
    {
        UserId = actorUserId,
        EntityName = "User",
        RecordId = targetUserId,
        Action = action,
        OldValues = oldValues,
        NewValues = newValues,
        ChangedAt = DateTimeOffset.UtcNow
    };
}
