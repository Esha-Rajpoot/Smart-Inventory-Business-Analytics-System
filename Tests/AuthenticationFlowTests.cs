using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using smart_inventory.Configuration;
using smart_inventory.Data;
using smart_inventory.Models.Entities;
using smart_inventory.Models.Identity;
using Xunit;

namespace SmartInventory.Authentication.Tests;

public sealed class AuthenticationFlowTests
{
    private const string TestPassword = "Secure-Test-Pass1!";

    [Fact]
    public async Task Registration_validates_fields_prevents_duplicates_and_uses_staff_role()
    {
        await using var factory = new SmartInventoryWebFactory();
        using var client = factory.CreateHttpsClient();
        var invalidResponse = await PostFormAsync(client, "/Account/Register", new Dictionary<string, string>
        {
            ["FullName"] = "A",
            ["Email"] = "not-an-email",
            ["Password"] = "short",
            ["ConfirmPassword"] = "different"
        });

        Assert.Equal(HttpStatusCode.OK, invalidResponse.StatusCode);
        var invalidHtml = await invalidResponse.Content.ReadAsStringAsync();
        Assert.Contains("The email field is not a valid e-mail address", invalidHtml, StringComparison.OrdinalIgnoreCase);

        var email = NewEmail();
        var response = await PostRegistrationAsync(client, email);
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Contains("VerifyEmail", response.Headers.Location?.ToString());

        var user = await factory.FindUserAsync(email);
        Assert.NotNull(user);
        Assert.False(user.EmailConfirmed);
        Assert.False(user.IsActive);
        Assert.Equal(StaffApprovalStatus.Pending, user.ApprovalStatus);
        var roles = await factory.InScopeAsync(async (_, services) =>
            await services.GetRequiredService<UserManager<ApplicationUser>>().GetRolesAsync(user));
        Assert.Contains(AppRoleNames.Staff, roles);
        Assert.DoesNotContain(AppRoleNames.Admin, roles);
        Assert.DoesNotContain(AppRoleNames.SuperAdmin, roles);

        var emailMessage = Assert.Single(factory.EmailSender.Messages);
        var otp = await factory.InScopeAsync((db, _) => db.EmailVerificationOtps.SingleAsync(item => item.UserId == user.Id));
        Assert.NotEqual(emailMessage.Code, otp.OtpHash);
        Assert.Equal(otp.CreatedAt.AddMinutes(10), otp.ExpiresAt);
        Assert.Equal(0, otp.FailedAttempts);

        var duplicateResponse = await PostRegistrationAsync(client, email);
        Assert.Equal(HttpStatusCode.OK, duplicateResponse.StatusCode);
        Assert.Contains("already exists", await duplicateResponse.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);
        Assert.Single(factory.EmailSender.Messages);
    }

    [Fact]
    public async Task Failed_email_delivery_does_not_activate_account_and_invalidates_unsent_code()
    {
        await using var factory = new SmartInventoryWebFactory();
        factory.EmailSender.ShouldSucceed = false;
        using var client = factory.CreateHttpsClient();
        var email = NewEmail();

        var response = await PostRegistrationAsync(client, email);
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);

        var user = Assert.IsType<ApplicationUser>(await factory.FindUserAsync(email));
        Assert.False(user.EmailConfirmed);
        Assert.False(user.IsActive);
        Assert.Equal(StaffApprovalStatus.Pending, user.ApprovalStatus);
        var otp = await factory.InScopeAsync((db, _) => db.EmailVerificationOtps.SingleAsync(item => item.UserId == user.Id));
        Assert.True(otp.IsUsed);
        Assert.Empty(factory.EmailSender.Messages);
    }

    [Fact]
    public async Task Expired_otp_is_rejected_without_activating_account()
    {
        await using var factory = new SmartInventoryWebFactory();
        using var client = factory.CreateHttpsClient();
        var email = NewEmail();
        await PostRegistrationAsync(client, email);
        var user = Assert.IsType<ApplicationUser>(await factory.FindUserAsync(email));
        var sentCode = Assert.Single(factory.EmailSender.Messages).Code;
        await factory.InScopeAsync(async (db, _) =>
        {
            var otp = await db.EmailVerificationOtps.SingleAsync(
                item => item.UserId == user.Id, TestContext.Current.CancellationToken);
            otp.ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(-1);
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
            return true;
        });

        var response = await PostVerificationAsync(client, user.Id, sentCode);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("expired", await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken), StringComparison.OrdinalIgnoreCase);
        var savedOtp = await factory.InScopeAsync((db, _) => db.EmailVerificationOtps.SingleAsync(item => item.UserId == user.Id));
        Assert.True(savedOtp.IsUsed);
        var unchangedUser = Assert.IsType<ApplicationUser>(await factory.FindUserAsync(email));
        Assert.False(unchangedUser.EmailConfirmed);
        Assert.False(unchangedUser.IsActive);
    }

    [Fact]
    public async Task Otp_verification_activates_once_and_failed_attempts_are_limited()
    {
        await using var factory = new SmartInventoryWebFactory();
        using var client = factory.CreateHttpsClient();
        var email = NewEmail();
        await PostRegistrationAsync(client, email);
        var user = Assert.IsType<ApplicationUser>(await factory.FindUserAsync(email));
        var sentCode = Assert.Single(factory.EmailSender.Messages).Code;

        var tooSoon = await PostFormAsync(client, "/Account/ResendVerification", new Dictionary<string, string>
        {
            ["userId"] = user.Id
        }, $"/Account/VerifyEmail?userId={Uri.EscapeDataString(user.Id)}");
        Assert.Equal(HttpStatusCode.Redirect, tooSoon.StatusCode);
        Assert.Single(factory.EmailSender.Messages);

        var invalidToken = await PostVerificationAsync(client, user.Id, "111111");
        Assert.Equal(HttpStatusCode.OK, invalidToken.StatusCode);
        Assert.Contains("invalid", await invalidToken.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);
        var otpAfterFailure = await factory.InScopeAsync((db, _) => db.EmailVerificationOtps.SingleAsync(item => item.UserId == user.Id));
        Assert.Equal(1, otpAfterFailure.FailedAttempts);

        var success = await PostVerificationAsync(client, user.Id, sentCode);
        Assert.Equal(HttpStatusCode.Redirect, success.StatusCode);
        var activated = await factory.FindUserAsync(email);
        Assert.NotNull(activated);
        Assert.True(activated.EmailConfirmed);
        Assert.False(activated.IsActive);
        Assert.Equal(StaffApprovalStatus.Pending, activated.ApprovalStatus);

        var replay = await PostVerificationAsync(client, user.Id, sentCode, "/Account/Login");
        Assert.Equal(HttpStatusCode.Redirect, replay.StatusCode);
        var usedOtp = await factory.InScopeAsync((db, _) => db.EmailVerificationOtps.SingleAsync(item => item.UserId == user.Id));
        Assert.True(usedOtp.IsUsed);

        var limitedEmail = NewEmail();
        await PostRegistrationAsync(client, limitedEmail);
        var limitedUser = Assert.IsType<ApplicationUser>(await factory.FindUserAsync(limitedEmail));
        for (var attempt = 0; attempt < 5; attempt++)
        {
            await PostVerificationAsync(client, limitedUser.Id, "000000");
        }
        var lockedOtp = await factory.InScopeAsync((db, _) => db.EmailVerificationOtps.SingleAsync(item => item.UserId == limitedUser.Id));
        Assert.Equal(5, lockedOtp.FailedAttempts);
        Assert.True(lockedOtp.IsUsed);
        var lockedUser = await factory.FindUserAsync(limitedEmail);
        Assert.NotNull(lockedUser);
        Assert.False(lockedUser.IsActive);

        var expiredEmail = NewEmail();
        await PostRegistrationAsync(client, expiredEmail);
        var expiredUser = Assert.IsType<ApplicationUser>(await factory.FindUserAsync(expiredEmail));
        await factory.InScopeAsync(async (db, _) =>
        {
            var otp = await db.EmailVerificationOtps.SingleAsync(item => item.UserId == expiredUser.Id);
            otp.ExpiresAt = DateTimeOffset.UtcNow.AddSeconds(-1);
            await db.SaveChangesAsync();
            return true;
        });
        var expiredResponse = await PostVerificationAsync(client, expiredUser.Id, Assert.Single(factory.EmailSender.Messages, message => message.Email == expiredEmail).Code);
        Assert.Equal(HttpStatusCode.OK, expiredResponse.StatusCode);
        Assert.Contains("expired", await expiredResponse.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Unverified_and_deactivated_accounts_cannot_sign_in_and_logout_clears_access()
    {
        await using var factory = new SmartInventoryWebFactory();
        using var client = factory.CreateHttpsClient();
        var unverifiedEmail = NewEmail();
        await CreateUserAsync(factory, unverifiedEmail, isActive: false, emailConfirmed: false, AppRoleNames.Staff);

        var unverifiedLogin = await PostLoginAsync(client, unverifiedEmail);
        Assert.Equal(HttpStatusCode.OK, unverifiedLogin.StatusCode);
        Assert.Contains("Verify your email", await unverifiedLogin.Content.ReadAsStringAsync());

        var inactiveEmail = NewEmail();
        await CreateUserAsync(factory, inactiveEmail, isActive: false, emailConfirmed: true, AppRoleNames.Staff);
        var inactiveLogin = await PostLoginAsync(client, inactiveEmail);
        Assert.Equal(HttpStatusCode.OK, inactiveLogin.StatusCode);
        Assert.Contains("account is inactive", await inactiveLogin.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);

        var activeEmail = NewEmail();
        await CreateUserAsync(factory, activeEmail, isActive: true, emailConfirmed: true, AppRoleNames.Staff);
        var successfulLogin = await PostLoginAsync(client, activeEmail);
        Assert.Equal(HttpStatusCode.Redirect, successfulLogin.StatusCode);
        Assert.Contains("/", successfulLogin.Headers.Location?.ToString());
        var dashboard = await client.GetAsync("/");
        Assert.Equal(HttpStatusCode.OK, dashboard.StatusCode);
        var dashboardHtml = await dashboard.Content.ReadAsStringAsync();
        Assert.Contains("Sign out", dashboardHtml);
        Assert.Contains(AppRoleNames.Staff, dashboardHtml);

        var logout = await PostFormAsync(client, "/Account/Logout", new Dictionary<string, string>(), "/");
        Assert.Equal(HttpStatusCode.Redirect, logout.StatusCode);
        Assert.Equal(HttpStatusCode.Redirect, (await client.GetAsync("/")).StatusCode);

        using var anonymousClient = factory.CreateHttpsClient();
        var userManagement = await anonymousClient.GetAsync("/UserManagement/Index");
        Assert.Equal(HttpStatusCode.Redirect, userManagement.StatusCode);
        Assert.Contains("/Account/Login", userManagement.Headers.Location?.ToString());
    }

    [Fact]
    public async Task Policies_restrict_admin_and_staff_and_super_admin_can_manage_accounts()
    {
        await using var factory = new SmartInventoryWebFactory();

        using var staffClient = factory.CreateHttpsClient();
        var staffEmail = NewEmail();
        await CreateUserAsync(factory, staffEmail, isActive: true, emailConfirmed: true, AppRoleNames.Staff);
        Assert.Equal(HttpStatusCode.Redirect, (await PostLoginAsync(staffClient, staffEmail)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await staffClient.GetAsync("/Workspace/Placeholder?section=Products")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await staffClient.GetAsync("/Workspace/Placeholder?section=Inventory")).StatusCode);
        var forbiddenSettings = await staffClient.GetAsync("/Workspace/Placeholder?section=Settings");
        Assert.Equal(HttpStatusCode.Redirect, forbiddenSettings.StatusCode);
        Assert.Contains("/Account/AccessDenied", forbiddenSettings.Headers.Location?.ToString());
        Assert.Equal(HttpStatusCode.Redirect, (await staffClient.GetAsync("/UserManagement/Index")).StatusCode);

        using var adminClient = factory.CreateHttpsClient();
        var adminEmail = NewEmail();
        await CreateUserAsync(factory, adminEmail, isActive: true, emailConfirmed: true, AppRoleNames.Admin);
        Assert.Equal(HttpStatusCode.Redirect, (await PostLoginAsync(adminClient, adminEmail)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await adminClient.GetAsync("/Workspace/Placeholder?section=Categories")).StatusCode);
        Assert.Equal(HttpStatusCode.Redirect, (await adminClient.GetAsync("/UserManagement/Index")).StatusCode);

        using var superAdminClient = factory.CreateHttpsClient();
        var superAdminEmail = NewEmail();
        await CreateUserAsync(factory, superAdminEmail, isActive: true, emailConfirmed: true, AppRoleNames.SuperAdmin);
        Assert.Equal(HttpStatusCode.Redirect, (await PostLoginAsync(superAdminClient, superAdminEmail)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await superAdminClient.GetAsync("/Workspace/Placeholder?section=Settings")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await superAdminClient.GetAsync("/UserManagement/Index")).StatusCode);

        var staff = Assert.IsType<ApplicationUser>(await factory.FindUserAsync(staffEmail));
        var escalation = await PostFormAsync(superAdminClient, "/UserManagement/ChangeRole", new Dictionary<string, string>
        {
            ["userId"] = staff.Id,
            ["roleName"] = AppRoleNames.SuperAdmin
        }, "/UserManagement/Index");
        Assert.Equal(HttpStatusCode.BadRequest, escalation.StatusCode);
        var staffRoles = await factory.InScopeAsync(async (_, services) =>
            await services.GetRequiredService<UserManager<ApplicationUser>>().GetRolesAsync(staff));
        Assert.Equal(new[] { AppRoleNames.Staff }, staffRoles);

        var deactivate = await PostFormAsync(superAdminClient, "/UserManagement/SetActive", new Dictionary<string, string>
        {
            ["userId"] = staff.Id,
            ["isActive"] = "false"
        }, "/UserManagement/Index");
        Assert.Equal(HttpStatusCode.Redirect, deactivate.StatusCode);
        var deactivated = await factory.FindUserAsync(staffEmail);
        Assert.NotNull(deactivated);
        Assert.False(deactivated.IsActive);
        var staffAfterDeactivate = await staffClient.GetAsync("/");
        Assert.Equal(HttpStatusCode.Redirect, staffAfterDeactivate.StatusCode);
        Assert.Contains("/Account/Login", staffAfterDeactivate.Headers.Location?.ToString());
    }

    [Fact]
    public async Task User_management_audits_role_and_activation_changes_without_duplicate_entries()
    {
        await using var factory = new SmartInventoryWebFactory();
        using var superAdminClient = factory.CreateHttpsClient();
        var superAdminEmail = NewEmail();
        var superAdmin = await CreateUserAsync(factory, superAdminEmail, isActive: true, emailConfirmed: true, AppRoleNames.SuperAdmin);
        Assert.Equal(HttpStatusCode.Redirect, (await PostLoginAsync(superAdminClient, superAdminEmail)).StatusCode);

        var staffEmail = NewEmail();
        var staff = await CreateUserAsync(factory, staffEmail, isActive: false, emailConfirmed: true,
            AppRoleNames.Staff, StaffApprovalStatus.Approved);

        var roleChange = await PostFormAsync(superAdminClient, "/UserManagement/ChangeRole", new Dictionary<string, string>
        {
            ["userId"] = staff.Id,
            ["roleName"] = AppRoleNames.Admin
        }, "/UserManagement/Index");
        Assert.Equal(HttpStatusCode.Redirect, roleChange.StatusCode);

        var activate = await PostFormAsync(superAdminClient, "/UserManagement/SetActive", new Dictionary<string, string>
        {
            ["userId"] = staff.Id,
            ["isActive"] = "true"
        }, "/UserManagement/Index");
        Assert.Equal(HttpStatusCode.Redirect, activate.StatusCode);

        var deactivate = await PostFormAsync(superAdminClient, "/UserManagement/SetActive", new Dictionary<string, string>
        {
            ["userId"] = staff.Id,
            ["isActive"] = "false"
        }, "/UserManagement/Index");
        Assert.Equal(HttpStatusCode.Redirect, deactivate.StatusCode);

        await PostFormAsync(superAdminClient, "/UserManagement/SetActive", new Dictionary<string, string>
        {
            ["userId"] = staff.Id,
            ["isActive"] = "false"
        }, "/UserManagement/Index");

        var logs = await factory.InScopeAsync((db, _) => db.AuditLogs
            .Where(log => log.EntityName == "User" && log.RecordId == staff.Id)
            .OrderBy(log => log.AuditId)
            .ToListAsync());
        Assert.Equal(new[] { "RoleChanged", "Activated", "Deactivated" }, logs.Select(log => log.Action));
        Assert.All(logs, log => Assert.Equal(superAdmin.Id, log.UserId));
        Assert.All(logs, log => Assert.NotEqual(default, log.ChangedAt));
        Assert.All(logs, log => Assert.False(string.IsNullOrWhiteSpace(log.OldValues)));
        Assert.All(logs, log => Assert.False(string.IsNullOrWhiteSpace(log.NewValues)));
        Assert.Contains(AppRoleNames.Staff, logs[0].OldValues);
        Assert.Contains(AppRoleNames.Admin, logs[0].NewValues);
        Assert.Contains("false", logs[1].OldValues);
        Assert.Contains("true", logs[1].NewValues);
        Assert.Contains("true", logs[2].OldValues);
        Assert.Contains("false", logs[2].NewValues);
    }

    private static async Task<HttpResponseMessage> PostRegistrationAsync(HttpClient client, string email) =>
        await PostFormAsync(client, "/Account/Register", new Dictionary<string, string>
        {
            ["FullName"] = "Test Account",
            ["Email"] = email,
            ["Password"] = TestPassword,
            ["ConfirmPassword"] = TestPassword
        });

    private static async Task<HttpResponseMessage> PostVerificationAsync(
        HttpClient client,
        string userId,
        string code,
        string? tokenPath = null) =>
        await PostFormAsync(client, "/Account/VerifyEmail", new Dictionary<string, string>
        {
            ["UserId"] = userId,
            ["Code"] = code
        }, tokenPath ?? $"/Account/VerifyEmail?userId={Uri.EscapeDataString(userId)}");

    private static async Task<HttpResponseMessage> PostLoginAsync(HttpClient client, string email) =>
        await PostFormAsync(client, "/Account/Login", new Dictionary<string, string>
        {
            ["Email"] = email,
            ["Password"] = TestPassword,
            ["RememberMe"] = "false"
        });

    private static async Task<HttpResponseMessage> PostFormAsync(
        HttpClient client,
        string postPath,
        Dictionary<string, string> fields,
        string? tokenPath = null)
    {
        var page = await client.GetStringAsync(tokenPath ?? postPath.Replace("Logout", "Login", StringComparison.Ordinal));
        var token = Regex.Match(page, "<input[^>]*name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"", RegexOptions.IgnoreCase)
            .Groups[1].Value;
        Assert.False(string.IsNullOrWhiteSpace(token), $"No antiforgery token found on {tokenPath ?? postPath}.");
        fields["__RequestVerificationToken"] = WebUtility.HtmlDecode(token);
        return await client.PostAsync(postPath, new FormUrlEncodedContent(fields));
    }

    private static async Task<ApplicationUser> CreateUserAsync(
        SmartInventoryWebFactory factory,
        string email,
        bool isActive,
        bool emailConfirmed,
        string role,
        StaffApprovalStatus? approvalStatus = null)
    {
        return await factory.InScopeAsync(async (_, services) =>
        {
            var userManager = services.GetRequiredService<UserManager<ApplicationUser>>();
            var user = new ApplicationUser
            {
                UserName = email,
                Email = email,
                FullName = "Test Account",
                EmailConfirmed = emailConfirmed,
                IsActive = isActive,
                ApprovalStatus = approvalStatus ?? (emailConfirmed ? StaffApprovalStatus.Approved : StaffApprovalStatus.Pending)
            };
            var create = await userManager.CreateAsync(user, TestPassword);
            Assert.True(create.Succeeded, string.Join("; ", create.Errors.Select(error => error.Description)));
            var addRole = await userManager.AddToRoleAsync(user, role);
            Assert.True(addRole.Succeeded, string.Join("; ", addRole.Errors.Select(error => error.Description)));
            return user;
        });
    }

    private static string NewEmail() => $"user-{Guid.NewGuid():N}@example.test";
}
