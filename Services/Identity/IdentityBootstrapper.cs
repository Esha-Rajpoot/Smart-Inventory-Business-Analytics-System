using System.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using smart_inventory.Configuration;
using smart_inventory.Data;
using smart_inventory.Models.Identity;

namespace smart_inventory.Services.Identity;

public sealed class IdentityBootstrapper(
    ApplicationDbContext dbContext,
    RoleManager<IdentityRole> roleManager,
    UserManager<ApplicationUser> userManager)
{
    private static readonly string[] RequiredRoles =
    [
        AppRoleNames.SuperAdmin,
        AppRoleNames.Admin,
        AppRoleNames.Staff
    ];

    public async Task EnsureRolesAsync()
    {
        foreach (var roleName in RequiredRoles)
        {
            if (await roleManager.RoleExistsAsync(roleName))
            {
                continue;
            }

            var result = await roleManager.CreateAsync(new IdentityRole(roleName));
            if (!result.Succeeded)
            {
                throw new InvalidOperationException($"Could not initialize the required '{roleName}' role.");
            }
        }
    }

    public async Task<(bool Succeeded, string Message)> InitializeFirstSuperAdminAsync(IConfiguration configuration)
    {
        var email = configuration["SuperAdminSetup:Email"]?.Trim();
        if (string.IsNullOrWhiteSpace(email))
        {
            return (false, "Set SuperAdminSetup:Email in user secrets or environment variables, then retry.");
        }

        await using var transaction = await dbContext.Database.BeginTransactionAsync(IsolationLevel.Serializable);

        // FindByEmailAsync applies Identity's normalizer, so the configured email can
            // match an existing account even if its letter casing differs.
            var configuredUser = await userManager.FindByEmailAsync(email);
            var existingSuperAdmins = await userManager.GetUsersInRoleAsync(AppRoleNames.SuperAdmin);
            if (existingSuperAdmins.Any(user => configuredUser is null || user.Id != configuredUser.Id))
            {
                await transaction.RollbackAsync();
                return (false, "A different Super Admin account already exists; no account was changed.");
            }

            // Seed only after the conflict check, and in the same transaction as account setup.
            await EnsureRolesAsync();

            if (configuredUser is not null)
            {
                var currentRoles = await userManager.GetRolesAsync(configuredUser);
                if (currentRoles.Contains(AppRoleNames.Staff, StringComparer.Ordinal))
                {
                    var removeStaffResult = await userManager.RemoveFromRoleAsync(configuredUser, AppRoleNames.Staff);
                    if (!removeStaffResult.Succeeded)
                    {
                        await transaction.RollbackAsync();
                        return (false, "The existing account's Staff role could not be removed. " + FormatErrors(removeStaffResult));
                    }
                }

                if (!currentRoles.Contains(AppRoleNames.SuperAdmin, StringComparer.Ordinal))
                {
                    var addSuperAdminResult = await userManager.AddToRoleAsync(configuredUser, AppRoleNames.SuperAdmin);
                    if (!addSuperAdminResult.Succeeded)
                    {
                        await transaction.RollbackAsync();
                        return (false, "The existing account could not be promoted. " + FormatErrors(addSuperAdminResult));
                    }
                }

                var accountNeedsUpdate = !configuredUser.EmailConfirmed || !configuredUser.IsActive ||
                                         configuredUser.ApprovalStatus != StaffApprovalStatus.Approved;
                configuredUser.EmailConfirmed = true;
                configuredUser.IsActive = true;
                configuredUser.ApprovalStatus = StaffApprovalStatus.Approved;
                if (accountNeedsUpdate)
                {
                    var updateResult = await userManager.UpdateAsync(configuredUser);
                    if (!updateResult.Succeeded)
                    {
                        await transaction.RollbackAsync();
                        return (false, "The existing account could not be activated. " + FormatErrors(updateResult));
                    }
                }

                await transaction.CommitAsync();
                return (true, "The existing account was promoted to Super Admin and activated. Its password and profile data were preserved.");
            }

            var fullName = configuration["SuperAdminSetup:FullName"]?.Trim();
            var password = configuration["SuperAdminSetup:Password"];
            if (string.IsNullOrWhiteSpace(fullName) || string.IsNullOrEmpty(password))
            {
                await transaction.RollbackAsync();
                return (false, "Set SuperAdminSetup:FullName and SuperAdminSetup:Password in user secrets or environment variables to create a new Super Admin account.");
            }

            var newUser = new ApplicationUser
            {
                UserName = email,
                Email = email,
                FullName = fullName,
                EmailConfirmed = true,
                IsActive = true,
                ApprovalStatus = StaffApprovalStatus.Approved,
                CreatedAt = DateTimeOffset.UtcNow
            };

            var createResult = await userManager.CreateAsync(newUser, password);
            if (!createResult.Succeeded)
            {
                await transaction.RollbackAsync();
                return (false, "The Super Admin account was not created. " + FormatErrors(createResult));
            }

            var newRoleResult = await userManager.AddToRoleAsync(newUser, AppRoleNames.SuperAdmin);
            if (!newRoleResult.Succeeded)
            {
                await transaction.RollbackAsync();
                return (false, "The Super Admin role could not be assigned; the account creation was rolled back. " + FormatErrors(newRoleResult));
            }

        await transaction.CommitAsync();
        return (true, "The first Super Admin account was created and activated.");
    }

    private static string FormatErrors(IdentityResult result) =>
        string.Join(" ", result.Errors.Select(error => error.Description));
}
