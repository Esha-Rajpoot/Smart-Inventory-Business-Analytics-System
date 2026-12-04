using System.Net;
using System.Security.Claims;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using smart_inventory.Authorization;
using smart_inventory.Configuration;
using smart_inventory.Data;
using smart_inventory.Models.Entities;
using smart_inventory.Models.Identity;
using Xunit;

namespace SmartInventory.Authentication.Tests;

public sealed class StaffApprovalWorkflowTests
{
    private const string TestPassword = "Staff-Approval-Test1!";

    [Theory]
    [InlineData(StaffApprovalStatus.Pending)]
    [InlineData(StaffApprovalStatus.Rejected)]
    public async Task Pending_and_rejected_staff_are_denied_by_protected_dashboard_policy(
        StaffApprovalStatus approvalStatus)
    {
        await using var factory = new SmartInventoryWebFactory();
        var staff = await CreateUserAsync(factory, AppRoleNames.Staff, emailConfirmed: true,
            isActive: approvalStatus == StaffApprovalStatus.Approved, approvalStatus);

        var authorization = await AuthorizeDashboardAsync(factory, staff.Id, AppRoleNames.Staff);

        Assert.False(authorization.Succeeded);
    }

    [Fact]
    public async Task Approved_staff_is_allowed_by_protected_dashboard_policy()
    {
        await using var factory = new SmartInventoryWebFactory();
        var staff = await CreateUserAsync(factory, AppRoleNames.Staff, emailConfirmed: true,
            isActive: true, StaffApprovalStatus.Approved);

        var authorization = await AuthorizeDashboardAsync(factory, staff.Id, AppRoleNames.Staff);

        Assert.True(authorization.Succeeded);
    }

    [Theory]
    [InlineData(StaffApprovalStatus.Pending, "waiting for administrator approval")]
    [InlineData(StaffApprovalStatus.Rejected, "application was not approved")]
    public async Task Pending_and_rejected_staff_cannot_sign_in(
        StaffApprovalStatus approvalStatus,
        string expectedMessage)
    {
        await using var factory = new SmartInventoryWebFactory();
        var staff = await CreateUserAsync(factory, AppRoleNames.Staff, emailConfirmed: true,
            isActive: false, approvalStatus);
        using var client = factory.CreateHttpsClient();
        var loginPage = await client.GetStringAsync("/Account/Login");
        var response = await client.PostAsync("/Account/Login", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["Email"] = staff.Email!,
            ["Password"] = TestPassword,
            ["RememberMe"] = "false",
            ["__RequestVerificationToken"] = ExtractAntiforgeryToken(loginPage)
        }));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains(expectedMessage,
            await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken),
            StringComparison.OrdinalIgnoreCase);
        Assert.Equal(HttpStatusCode.Redirect, (await client.GetAsync("/")).StatusCode);
    }

    [Theory]
    [InlineData(AppRoleNames.Admin, "Approve", StaffApprovalStatus.Approved, true)]
    [InlineData(AppRoleNames.SuperAdmin, "Reject", StaffApprovalStatus.Rejected, false)]
    public async Task Admin_and_super_admin_can_review_staff_applications_with_audit(
        string reviewerRole,
        string action,
        StaffApprovalStatus expectedStatus,
        bool expectedActive)
    {
        await using var factory = new SmartInventoryWebFactory();
        var reviewer = await CreateUserAsync(factory, reviewerRole, emailConfirmed: true,
            isActive: true, StaffApprovalStatus.Approved);
        var applicant = await CreateUserAsync(factory, AppRoleNames.Staff, emailConfirmed: true,
            isActive: false, StaffApprovalStatus.Pending);
        using var client = await CreateSignedInClientAsync(factory, reviewer);

        var page = await client.GetAsync("/StaffApprovals/Index");
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        var html = await page.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.Contains(applicant.FullName, html);
        Assert.Contains(applicant.Email!, html);
        Assert.Contains("Pending", html);

        var token = ExtractAntiforgeryToken(html);
        var response = await client.PostAsync($"/StaffApprovals/{action}", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["userId"] = applicant.Id,
            ["__RequestVerificationToken"] = token
        }));
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);

        var savedApplicant = Assert.IsType<ApplicationUser>(await factory.FindUserAsync(applicant.Email!));
        Assert.Equal(expectedStatus, savedApplicant.ApprovalStatus);
        Assert.Equal(expectedActive, savedApplicant.IsActive);
        var audit = await factory.InScopeAsync((db, _) => db.AuditLogs.SingleAsync(log =>
            log.EntityName == "StaffApplication" && log.RecordId == applicant.Id));
        Assert.Equal(reviewer.Id, audit.UserId);
        Assert.Equal(expectedStatus.ToString(), audit.Action);
        Assert.Contains(applicant.Id, audit.OldValues);
        Assert.Contains(expectedStatus.ToString(), audit.NewValues);

        var repeated = await client.PostAsync($"/StaffApprovals/{action}", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["userId"] = applicant.Id,
            ["__RequestVerificationToken"] = token
        }));
        Assert.Equal(HttpStatusCode.Redirect, repeated.StatusCode);
        Assert.Equal(1, await factory.InScopeAsync((db, _) => db.AuditLogs.CountAsync(log =>
            log.EntityName == "StaffApplication" && log.RecordId == applicant.Id)));
    }

    [Fact]
    public async Task Staff_cannot_open_or_submit_staff_approval_actions()
    {
        await using var factory = new SmartInventoryWebFactory();
        var staffReviewer = await CreateUserAsync(factory, AppRoleNames.Staff, emailConfirmed: true,
            isActive: true, StaffApprovalStatus.Approved);
        var applicant = await CreateUserAsync(factory, AppRoleNames.Staff, emailConfirmed: true,
            isActive: false, StaffApprovalStatus.Pending);
        using var client = await CreateSignedInClientAsync(factory, staffReviewer);

        var pageResponse = await client.GetAsync("/StaffApprovals/Index");
        Assert.Equal(HttpStatusCode.Redirect, pageResponse.StatusCode);
        Assert.Contains("AccessDenied", pageResponse.Headers.Location?.ToString());

        var token = ExtractAntiforgeryToken(await client.GetStringAsync("/Products"));
        var response = await client.PostAsync("/StaffApprovals/Approve", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["userId"] = applicant.Id,
            ["__RequestVerificationToken"] = token
        }));
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Contains("AccessDenied", response.Headers.Location?.ToString());

        var unchanged = Assert.IsType<ApplicationUser>(await factory.FindUserAsync(applicant.Email!));
        Assert.Equal(StaffApprovalStatus.Pending, unchanged.ApprovalStatus);
        Assert.False(unchanged.IsActive);
        Assert.Equal(0, await factory.InScopeAsync((db, _) => db.AuditLogs.CountAsync(log => log.EntityName == "StaffApplication")));
    }

    [Theory]
    [InlineData(AppRoleNames.Admin)]
    [InlineData(AppRoleNames.SuperAdmin)]
    public async Task Existing_administrative_roles_remain_allowed_by_approval_policy(string role)
    {
        await using var factory = new SmartInventoryWebFactory();
        var admin = await CreateUserAsync(factory, role, emailConfirmed: true,
            isActive: true, StaffApprovalStatus.Approved);

        var authorization = await AuthorizeDashboardAsync(factory, admin.Id, role);

        Assert.True(authorization.Succeeded);
    }

    private static Task<AuthorizationResult> AuthorizeDashboardAsync(
        SmartInventoryWebFactory factory,
        string userId,
        string role) =>
        factory.InScopeAsync((_, services) => services.GetRequiredService<IAuthorizationService>().AuthorizeAsync(
            new ClaimsPrincipal(new ClaimsIdentity(
            [
                new Claim(ClaimTypes.NameIdentifier, userId),
                new Claim(ClaimTypes.Role, role)
            ], "StaffApprovalTest")),
            AppPolicies.ViewDashboard));

    private static async Task<ApplicationUser> CreateUserAsync(
        SmartInventoryWebFactory factory,
        string role,
        bool emailConfirmed,
        bool isActive,
        StaffApprovalStatus approvalStatus)
    {
        var email = $"approval-{Guid.NewGuid():N}@example.test";
        return await factory.InScopeAsync(async (_, services) =>
        {
            var userManager = services.GetRequiredService<UserManager<ApplicationUser>>();
            var user = new ApplicationUser
            {
                UserName = email,
                Email = email,
                FullName = "Approval Test Account",
                EmailConfirmed = emailConfirmed,
                IsActive = isActive,
                ApprovalStatus = approvalStatus
            };
            var created = await userManager.CreateAsync(user, TestPassword);
            Assert.True(created.Succeeded, string.Join("; ", created.Errors.Select(error => error.Description)));
            var assigned = await userManager.AddToRoleAsync(user, role);
            Assert.True(assigned.Succeeded, string.Join("; ", assigned.Errors.Select(error => error.Description)));
            return user;
        });
    }

    private static async Task<HttpClient> CreateSignedInClientAsync(
        SmartInventoryWebFactory factory,
        ApplicationUser user)
    {
        var client = factory.CreateHttpsClient();
        var loginHtml = await client.GetStringAsync("/Account/Login");
        var token = ExtractAntiforgeryToken(loginHtml);
        var login = await client.PostAsync("/Account/Login", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["Email"] = user.Email!,
            ["Password"] = TestPassword,
            ["RememberMe"] = "false",
            ["__RequestVerificationToken"] = token
        }));
        Assert.Equal(HttpStatusCode.Redirect, login.StatusCode);
        return client;
    }

    private static string ExtractAntiforgeryToken(string html)
    {
        var token = Regex.Match(html,
                "<input[^>]*name=\\\"__RequestVerificationToken\\\"[^>]*value=\\\"([^\\\"]+)\\\"",
                RegexOptions.IgnoreCase)
            .Groups[1].Value;
        Assert.False(string.IsNullOrWhiteSpace(token));
        return WebUtility.HtmlDecode(token);
    }
}
