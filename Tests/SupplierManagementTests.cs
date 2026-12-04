using System.ComponentModel.DataAnnotations;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using smart_inventory.Configuration;
using smart_inventory.Models.Entities;
using smart_inventory.Models.Identity;
using smart_inventory.Services.Suppliers;
using smart_inventory.ViewModels.Suppliers;
using Xunit;

namespace SmartInventory.Authentication.Tests;

public sealed class SupplierManagementTests
{
    private const string TestPassword = "Supplier-Test-Pass1!";

    [Fact]
    public async Task Supplier_create_update_and_audit_record_safe_snapshots()
    {
        await using var factory = new SmartInventoryWebFactory();
        var actor = await CreateUserAsync(factory, AppRoleNames.Admin);

        var created = await SupplierAsync(factory, (manager, _) => manager.CreateAsync(new SupplierFormViewModel
        {
            Name = "  Northwind Medical  ",
            Contact = "+1 555 0100",
            Email = "orders@northwind.example",
            Address = "42 Market Street"
        }, actor.Id));
        Assert.Equal(SupplierSaveStatus.Success, created.Status);
        var saved = await factory.InScopeAsync((db, _) => db.Suppliers.SingleAsync());
        Assert.Equal("Northwind Medical", saved.Name);
        Assert.True(saved.IsActive);

        var edited = await SupplierAsync(factory, (manager, _) => manager.UpdateAsync(new SupplierFormViewModel
        {
            SupplierId = saved.SupplierId,
            Name = "Northwind Health",
            Contact = "+1 555 0101",
            Email = "new-orders@northwind.example",
            Address = "43 Market Street"
        }, actor.Id));
        Assert.Equal(SupplierSaveStatus.Success, edited.Status);

        var logs = await factory.InScopeAsync((db, _) => db.AuditLogs
            .Where(log => log.EntityName == "Supplier")
            .OrderBy(log => log.AuditId)
            .ToListAsync());
        Assert.Equal(new[] { "Created", "Updated" }, logs.Select(log => log.Action));
        Assert.All(logs, log => Assert.Equal(actor.Id, log.UserId));
        Assert.All(logs, log => Assert.Equal(saved.SupplierId.ToString(), log.RecordId));
        Assert.All(logs, log => Assert.True(log.ChangedAt > DateTimeOffset.UtcNow.AddMinutes(-1)));
        Assert.Contains("Northwind Medical", logs[0].NewValues);
        Assert.Contains("Northwind Health", logs[1].NewValues);
        Assert.DoesNotContain("orders@northwind.example", logs[0].NewValues);
        Assert.DoesNotContain("+1 555 0100", logs[0].NewValues);
        Assert.True(JsonDocument.Parse(logs[0].NewValues!).RootElement.GetProperty("hasEmail").GetBoolean());

        var details = await SupplierAsync(factory, (manager, _) => manager.GetSupplierDetailsAsync(saved.SupplierId));
        Assert.NotNull(details);
        Assert.Equal("Northwind Health", details.Name);
    }

    [Fact]
    public async Task Supplier_name_is_trimmed_and_unique_across_case_and_inactive_records()
    {
        await using var factory = new SmartInventoryWebFactory();
        var actor = await CreateUserAsync(factory, AppRoleNames.SuperAdmin);
        var model = new SupplierFormViewModel { Name = "  Alpine Foods " };

        Assert.Equal(SupplierSaveStatus.Success, (await SupplierAsync(factory, (service, _) => service.CreateAsync(model, actor.Id))).Status);
        await factory.InScopeAsync(async (db, _) =>
        {
            var supplier = await db.Suppliers.SingleAsync();
            db.Entry(supplier).Property<string>("NormalizedName").CurrentValue = supplier.Name.Trim(' ').ToLowerInvariant();
            await db.SaveChangesAsync();
            return true;
        });
        Assert.Equal(SupplierSaveStatus.DuplicateName,
            (await SupplierAsync(factory, (service, _) => service.CreateAsync(new SupplierFormViewModel { Name = "alpine foods" }, actor.Id))).Status);

        var supplier = await factory.InScopeAsync((db, _) => db.Suppliers.SingleAsync());
        Assert.Equal(SupplierSaveStatus.Success, (await SupplierAsync(factory, (service, _) => service.SetActiveAsync(supplier.SupplierId, false, actor.Id))).Status);
        Assert.Empty(await SupplierAsync(factory, (service, _) => service.GetActiveSupplierOptionsAsync()));
        Assert.Equal(SupplierSaveStatus.DuplicateName,
            (await SupplierAsync(factory, (service, _) => service.CreateAsync(new SupplierFormViewModel { Name = " ALPINE FOODS " }, actor.Id))).Status);
        Assert.Equal(SupplierSaveStatus.Success,
            (await SupplierAsync(factory, (service, _) => service.CreateAsync(new SupplierFormViewModel { Name = "\tALPINE FOODS\t" }, actor.Id))).Status);
        var tabPadded = await factory.InScopeAsync((db, _) => db.Suppliers.SingleAsync(item => item.Name.StartsWith("\t")));
        Assert.Equal("\tALPINE FOODS\t", tabPadded.Name);

        var reactivated = await SupplierAsync(factory, (service, _) => service.SetActiveAsync(supplier.SupplierId, true, actor.Id));
        Assert.Equal(SupplierSaveStatus.Success, reactivated.Status);
        Assert.Equal(2, (await SupplierAsync(factory, (service, _) => service.GetActiveSupplierOptionsAsync())).Count);
        var logActions = await factory.InScopeAsync((db, _) => db.AuditLogs
            .Where(log => log.EntityName == "Supplier")
            .OrderBy(log => log.AuditId)
            .Select(log => log.Action)
            .ToListAsync());
        Assert.Equal(new[] { "Created", "Deactivated", "Created", "Reactivated" }, logActions);
    }

    [Fact]
    public async Task Supplier_edit_search_and_status_filter_work()
    {
        await using var factory = new SmartInventoryWebFactory();
        var actor = await CreateUserAsync(factory, AppRoleNames.Admin);

        var first = await SupplierAsync(factory, (service, _) => service.CreateAsync(new SupplierFormViewModel { Name = "Harbor Grocers" }, actor.Id));
        var second = await SupplierAsync(factory, (service, _) => service.CreateAsync(new SupplierFormViewModel { Name = "Harbor Pharmacy" }, actor.Id));
        Assert.True(first.Succeeded);
        Assert.True(second.Succeeded);
        var pharmacy = await factory.InScopeAsync((db, _) => db.Suppliers.SingleAsync(item => item.Name == "Harbor Pharmacy"));
        Assert.True((await SupplierAsync(factory, (service, _) => service.SetActiveAsync(pharmacy.SupplierId, false, actor.Id))).Succeeded);

        var searched = await SupplierAsync(factory, (service, _) => service.GetSuppliersAsync("  harbor ", "all"));
        Assert.Equal(2, searched.Suppliers.Count);
        Assert.Equal(1, (await SupplierAsync(factory, (service, _) => service.GetSuppliersAsync("pharmacy", "inactive"))).Suppliers.Count);
        Assert.Empty((await SupplierAsync(factory, (service, _) => service.GetSuppliersAsync("pharmacy", "active"))).Suppliers);

        var edited = await SupplierAsync(factory, (service, _) => service.UpdateAsync(new SupplierFormViewModel
        {
            SupplierId = pharmacy.SupplierId,
            Name = "Harbor Pharmacy South",
            Email = "  contact@harbor.example  "
        }, actor.Id));
        Assert.True(edited.Succeeded);
        var updated = await factory.InScopeAsync((db, _) => db.Suppliers.SingleAsync(item => item.SupplierId == pharmacy.SupplierId));
        Assert.False(updated.IsActive);
        Assert.Equal("contact@harbor.example", updated.Email);
        Assert.Equal(1, (await SupplierAsync(factory, (service, _) => service.GetSuppliersAsync("south", "inactive"))).Suppliers.Count);
    }

    [Theory]
    [InlineData("", null, false)]
    [InlineData("Valid supplier", "bad-email", false)]
    [InlineData("Valid supplier", "orders@example.test", true)]
    public void Supplier_form_validation_checks_required_name_and_optional_email(string name, string? email, bool valid)
    {
        var model = new SupplierFormViewModel { Name = name, Email = email };
        var results = new List<ValidationResult>();
        var isValid = Validator.TryValidateObject(model, new ValidationContext(model), results, validateAllProperties: true);
        Assert.Equal(valid, isValid);
    }

    [Theory]
    [InlineData(AppRoleNames.SuperAdmin, true)]
    [InlineData(AppRoleNames.Admin, true)]
    [InlineData(AppRoleNames.Staff, false)]
    public async Task Supplier_routes_follow_manage_catalog_role_policy(string role, bool canManage)
    {
        await using var factory = new SmartInventoryWebFactory();
        var actor = await CreateUserAsync(factory, AppRoleNames.Admin);
        Assert.True((await SupplierAsync(factory, (service, _) => service.CreateAsync(
            new SupplierFormViewModel { Name = "Page Test Supplier" }, actor.Id))).Succeeded);
        var supplier = await factory.InScopeAsync((db, _) => db.Suppliers.SingleAsync());
        using var client = await CreateSignedInClientAsync(factory, role);
        var response = await client.GetAsync("/Suppliers");

        if (canManage)
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/Suppliers/Create")).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync($"/Suppliers/Details/{supplier.SupplierId}")).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync($"/Suppliers/Edit/{supplier.SupplierId}")).StatusCode);
        }
        else
        {
            Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
            Assert.Contains("AccessDenied", response.Headers.Location?.ToString());
            var createResponse = await client.GetAsync("/Suppliers/Create");
            Assert.Equal(HttpStatusCode.Redirect, createResponse.StatusCode);
            Assert.Contains("AccessDenied", createResponse.Headers.Location?.ToString());
            var detailsResponse = await client.GetAsync($"/Suppliers/Details/{supplier.SupplierId}");
            Assert.Equal(HttpStatusCode.Redirect, detailsResponse.StatusCode);
            Assert.Contains("AccessDenied", detailsResponse.Headers.Location?.ToString());
        }
    }

    [Fact]
    public async Task Deactivation_preserves_supplier_purchase_reference()
    {
        await using var factory = new SmartInventoryWebFactory();
        var actor = await CreateUserAsync(factory, AppRoleNames.Admin);
        Assert.True((await SupplierAsync(factory, (service, _) => service.CreateAsync(new SupplierFormViewModel { Name = "Reference Supplier" }, actor.Id))).Succeeded);
        var supplier = await factory.InScopeAsync((db, _) => db.Suppliers.SingleAsync());

        await factory.InScopeAsync(async (db, _) =>
        {
            db.Purchases.Add(new Purchase
            {
                SupplierId = supplier.SupplierId,
                UserId = actor.Id,
                TotalAmount = 10m,
                Status = "Recorded"
            });
            await db.SaveChangesAsync();
            return true;
        });

        Assert.True((await SupplierAsync(factory, (service, _) => service.SetActiveAsync(supplier.SupplierId, false, actor.Id))).Succeeded);
        var purchase = await factory.InScopeAsync((db, _) => db.Purchases.Include(item => item.Supplier).SingleAsync());
        Assert.Equal(supplier.SupplierId, purchase.SupplierId);
        Assert.Equal("Reference Supplier", purchase.Supplier.Name);
        Assert.False(purchase.Supplier.IsActive);
    }

    private static Task<T> SupplierAsync<T>(
        SmartInventoryWebFactory factory,
        Func<SupplierManagementService, IServiceProvider, Task<T>> operation) =>
        factory.InScopeAsync((_, services) => operation(services.GetRequiredService<SupplierManagementService>(), services));

    private static Task<ApplicationUser> CreateUserAsync(SmartInventoryWebFactory factory, string role) =>
        factory.InScopeAsync(async (_, services) =>
        {
            var userManager = services.GetRequiredService<UserManager<ApplicationUser>>();
            var email = $"supplier-{Guid.NewGuid():N}@example.test";
            var user = new ApplicationUser
            {
                UserName = email,
                Email = email,
                FullName = "Supplier Test User",
                EmailConfirmed = true,
                IsActive = true,
                ApprovalStatus = StaffApprovalStatus.Approved
            };
            var create = await userManager.CreateAsync(user, TestPassword);
            Assert.True(create.Succeeded, string.Join("; ", create.Errors.Select(error => error.Description)));
            var addRole = await userManager.AddToRoleAsync(user, role);
            Assert.True(addRole.Succeeded, string.Join("; ", addRole.Errors.Select(error => error.Description)));
            return user;
        });

    private static async Task<HttpClient> CreateSignedInClientAsync(SmartInventoryWebFactory factory, string role)
    {
        var user = await CreateUserAsync(factory, role);
        var client = factory.CreateHttpsClient();
        var page = await client.GetStringAsync("/Account/Login");
        var token = Regex.Match(page,
            "<input[^>]*name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"", RegexOptions.IgnoreCase)
            .Groups[1].Value;
        Assert.False(string.IsNullOrWhiteSpace(token));
        var response = await client.PostAsync("/Account/Login", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["Email"] = user.Email!,
            ["Password"] = TestPassword,
            ["RememberMe"] = "false",
            ["__RequestVerificationToken"] = WebUtility.HtmlDecode(token)
        }));
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        return client;
    }
}
