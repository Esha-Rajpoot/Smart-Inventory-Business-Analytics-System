using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using smart_inventory.Configuration;
using smart_inventory.Models.Identity;
using smart_inventory.Services.Identity;
using Xunit;

namespace SmartInventory.Authentication.Tests;

public sealed class IdentityBootstrapperTests
{
    private const string ExistingPassword = "Original-Account-Pass1!";
    private const string SetupPassword = "Setup-Only-Password2!";

    [Fact]
    public async Task Existing_normalized_email_is_promoted_without_changing_password_or_profile_and_is_idempotent()
    {
        await using var factory = new SmartInventoryWebFactory();
        var email = $"esha-{Guid.NewGuid():N}@example.test";
        var user = await CreateUserAsync(factory, email, AppRoleNames.Staff);
        var originalPasswordHash = user.PasswordHash;

        var firstRun = await InitializeAsync(factory, email.ToUpperInvariant(), "Configured Name Must Not Replace Existing Name", SetupPassword);
        var secondRun = await InitializeAsync(factory, email.ToUpperInvariant(), "Configured Name Must Not Replace Existing Name", SetupPassword);

        Assert.True(firstRun.Succeeded, firstRun.Message);
        Assert.True(secondRun.Succeeded, secondRun.Message);

        var persistedUser = Assert.IsType<ApplicationUser>(await factory.FindUserAsync(email));
        Assert.Equal(user.Id, persistedUser.Id);
        Assert.Equal("Existing Account Name", persistedUser.FullName);
        Assert.Equal(originalPasswordHash, persistedUser.PasswordHash);
        Assert.Equal("+15550001001", persistedUser.PhoneNumber);
        Assert.True(persistedUser.EmailConfirmed);
        Assert.True(persistedUser.IsActive);
        Assert.Equal(StaffApprovalStatus.Approved, persistedUser.ApprovalStatus);

        var roles = await factory.InScopeAsync(async (_, services) =>
            await services.GetRequiredService<UserManager<ApplicationUser>>().GetRolesAsync(persistedUser));
        Assert.Equal(new[] { AppRoleNames.SuperAdmin }, roles);

        var passwordChecks = await factory.InScopeAsync(async (_, services) =>
        {
            var userManager = services.GetRequiredService<UserManager<ApplicationUser>>();
            return (
                OriginalPasswordWorks: await userManager.CheckPasswordAsync(persistedUser, ExistingPassword),
                SetupPasswordWorks: await userManager.CheckPasswordAsync(persistedUser, SetupPassword));
        });
        Assert.True(passwordChecks.OriginalPasswordWorks);
        Assert.False(passwordChecks.SetupPasswordWorks);

        var matchingAccountCount = await factory.InScopeAsync((db, _) =>
            db.Users.CountAsync(account => account.NormalizedEmail == email.ToUpperInvariant()));
        Assert.Equal(1, matchingAccountCount);
    }

    [Fact]
    public async Task Different_existing_super_admin_prevents_promotion_of_configured_staff_account()
    {
        await using var factory = new SmartInventoryWebFactory();
        var staffEmail = $"staff-{Guid.NewGuid():N}@example.test";
        var superAdminEmail = $"owner-{Guid.NewGuid():N}@example.test";
        var staffUser = await CreateUserAsync(factory, staffEmail, AppRoleNames.Staff);
        var superAdminUser = await CreateUserAsync(factory, superAdminEmail, AppRoleNames.SuperAdmin);
        var originalStaffHash = staffUser.PasswordHash;
        var originalSuperAdminHash = superAdminUser.PasswordHash;
        await factory.InScopeAsync(async (_, services) =>
        {
            var roleManager = services.GetRequiredService<RoleManager<IdentityRole>>();
            var adminRole = await roleManager.FindByNameAsync(AppRoleNames.Admin);
            Assert.NotNull(adminRole);
            var deleteResult = await roleManager.DeleteAsync(adminRole);
            Assert.True(deleteResult.Succeeded);
            return true;
        });

        var result = await InitializeAsync(factory, staffEmail, "Must Not Replace", SetupPassword);

        Assert.False(result.Succeeded);
        Assert.Contains("different Super Admin", result.Message, StringComparison.OrdinalIgnoreCase);

        var unchangedStaff = Assert.IsType<ApplicationUser>(await factory.FindUserAsync(staffEmail));
        Assert.False(unchangedStaff.EmailConfirmed);
        Assert.False(unchangedStaff.IsActive);
        Assert.Equal("Existing Account Name", unchangedStaff.FullName);
        Assert.Equal(originalStaffHash, unchangedStaff.PasswordHash);

        var unchangedSuperAdmin = Assert.IsType<ApplicationUser>(await factory.FindUserAsync(superAdminEmail));
        Assert.Equal(originalSuperAdminHash, unchangedSuperAdmin.PasswordHash);
        var staffRoles = await factory.InScopeAsync(async (_, services) =>
        {
            var userManager = services.GetRequiredService<UserManager<ApplicationUser>>();
            var roleManager = services.GetRequiredService<RoleManager<IdentityRole>>();
            return (
                Roles: await userManager.GetRolesAsync(unchangedStaff),
                AdminRoleStillMissing: !await roleManager.RoleExistsAsync(AppRoleNames.Admin));
        });
        Assert.Equal(new[] { AppRoleNames.Staff }, staffRoles.Roles);
        Assert.True(staffRoles.AdminRoleStillMissing);
    }

    [Fact]
    public async Task Missing_email_creates_new_super_admin_and_ensures_role_exists()
    {
        await using var factory = new SmartInventoryWebFactory();
        var email = $"new-admin-{Guid.NewGuid():N}@example.test";

        await factory.InScopeAsync(async (_, services) =>
        {
            var roleManager = services.GetRequiredService<RoleManager<IdentityRole>>();
            var role = await roleManager.FindByNameAsync(AppRoleNames.SuperAdmin);
            Assert.NotNull(role);
            var deleteResult = await roleManager.DeleteAsync(role);
            Assert.True(deleteResult.Succeeded);
            return true;
        });

        var firstRun = await InitializeAsync(factory, email, "New Initial Admin", SetupPassword);
        var secondRun = await InitializeAsync(factory, email, "New Initial Admin", "Different-Setup-Password3!");

        Assert.True(firstRun.Succeeded, firstRun.Message);
        Assert.True(secondRun.Succeeded, secondRun.Message);
        var user = Assert.IsType<ApplicationUser>(await factory.FindUserAsync(email));
        Assert.Equal("New Initial Admin", user.FullName);
        Assert.True(user.EmailConfirmed);
        Assert.True(user.IsActive);
        Assert.Equal(StaffApprovalStatus.Approved, user.ApprovalStatus);

        var identityState = await factory.InScopeAsync(async (_, services) =>
        {
            var userManager = services.GetRequiredService<UserManager<ApplicationUser>>();
            var roleManager = services.GetRequiredService<RoleManager<IdentityRole>>();
            return (
                Roles: await userManager.GetRolesAsync(user),
                SetupPasswordWorks: await userManager.CheckPasswordAsync(user, SetupPassword),
                RoleExists: await roleManager.RoleExistsAsync(AppRoleNames.SuperAdmin));
        });
        Assert.Equal(new[] { AppRoleNames.SuperAdmin }, identityState.Roles);
        Assert.True(identityState.SetupPasswordWorks);
        Assert.True(identityState.RoleExists);

        var accountCount = await factory.InScopeAsync((db, _) =>
            db.Users.CountAsync(account => account.NormalizedEmail == email.ToUpperInvariant()));
        Assert.Equal(1, accountCount);
    }

    private static Task<(bool Succeeded, string Message)> InitializeAsync(
        SmartInventoryWebFactory factory,
        string email,
        string? fullName,
        string? password) =>
        factory.InScopeAsync(async (_, services) =>
        {
            var settings = new Dictionary<string, string?>
            {
                ["SuperAdminSetup:Email"] = email,
                ["SuperAdminSetup:FullName"] = fullName,
                ["SuperAdminSetup:Password"] = password
            };
            var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
            var bootstrapper = services.GetRequiredService<IdentityBootstrapper>();
            return await bootstrapper.InitializeFirstSuperAdminAsync(configuration);
        });

    private static Task<ApplicationUser> CreateUserAsync(
        SmartInventoryWebFactory factory,
        string email,
        string role) =>
        factory.InScopeAsync(async (_, services) =>
        {
            var userManager = services.GetRequiredService<UserManager<ApplicationUser>>();
            var user = new ApplicationUser
            {
                UserName = email,
                Email = email,
                FullName = "Existing Account Name",
                PhoneNumber = "+15550001001",
                EmailConfirmed = false,
                IsActive = false
            };

            var createResult = await userManager.CreateAsync(user, ExistingPassword);
            Assert.True(createResult.Succeeded, string.Join("; ", createResult.Errors.Select(error => error.Description)));
            var roleResult = await userManager.AddToRoleAsync(user, role);
            Assert.True(roleResult.Succeeded, string.Join("; ", roleResult.Errors.Select(error => error.Description)));
            return user;
        });
}
