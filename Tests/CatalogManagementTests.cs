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
using smart_inventory.Services.Catalog;
using smart_inventory.ViewModels.Catalog;
using Xunit;

namespace SmartInventory.Authentication.Tests;

public sealed class CatalogManagementTests
{
    private const string TestPassword = "Catalog-Password1!";

    [Fact]
    public async Task Category_create_update_duplicate_validation_deactivation_and_audit_are_recorded()
    {
        await using var factory = new SmartInventoryWebFactory();
        var actor = await CreateUserAsync(factory, AppRoleNames.Admin);
        var category = new CategoryFormViewModel { CategoryName = " Pantry ", Description = "Dry goods" };

        var created = await CatalogAsync(factory, (service, _) => service.CreateCategoryAsync(category, actor.Id));
        Assert.Equal(CatalogSaveStatus.Success, created.Status);
        var savedCategory = await factory.InScopeAsync((db, _) => db.Categories.SingleAsync());

        var duplicate = await CatalogAsync(factory, (service, _) => service.CreateCategoryAsync(
            new CategoryFormViewModel { CategoryName = "pantry", Description = "Duplicate" }, actor.Id));
        Assert.Equal(CatalogSaveStatus.DuplicateName, duplicate.Status);

        var updated = await CatalogAsync(factory, (service, _) => service.UpdateCategoryAsync(
            new CategoryFormViewModel { CategoryId = savedCategory.CategoryId, CategoryName = "Pantry & Staples", Description = "Updated" }, actor.Id));
        Assert.Equal(CatalogSaveStatus.Success, updated.Status);

        var auditAfterUpdate = await factory.InScopeAsync((db, _) => db.AuditLogs.OrderBy(log => log.AuditId).ToListAsync());
        Assert.Equal(2, auditAfterUpdate.Count);
        Assert.Contains(auditAfterUpdate, log => log.EntityName == "Category" && log.Action == "Created" && log.UserId == actor.Id);
        var updateAudit = Assert.Single(auditAfterUpdate, log => log.Action == "Updated");
        Assert.Equal(savedCategory.CategoryId.ToString(), updateAudit.RecordId);
        Assert.NotNull(updateAudit.OldValues);
        Assert.Equal("Pantry", JsonDocument.Parse(updateAudit.OldValues!).RootElement.GetProperty("categoryName").GetString());
        Assert.Equal("Pantry & Staples", JsonDocument.Parse(updateAudit.NewValues!).RootElement.GetProperty("categoryName").GetString());
        Assert.True(updateAudit.ChangedAt > DateTimeOffset.UtcNow.AddMinutes(-1));

        var deactivated = await CatalogAsync(factory, (service, _) => service.DeactivateCategoryAsync(savedCategory.CategoryId, actor.Id));
        Assert.Equal(CatalogSaveStatus.Success, deactivated.Status);
        var reloaded = await factory.InScopeAsync((db, _) => db.Categories.SingleAsync());
        Assert.False(reloaded.IsActive);

        var finalLogs = await factory.InScopeAsync((db, _) => db.AuditLogs.OrderBy(log => log.AuditId).ToListAsync());
        Assert.Equal(new[] { "Created", "Updated", "Deactivated" }, finalLogs.Select(log => log.Action));
        Assert.All(finalLogs, log => Assert.Equal(actor.Id, log.UserId));
    }

    [Fact]
    public async Task Product_create_duplicate_validation_update_search_filter_and_deactivation_are_audited()
    {
        await using var factory = new SmartInventoryWebFactory();
        var actor = await CreateUserAsync(factory, AppRoleNames.SuperAdmin);
        var pantry = await CreateCategoryAsync(factory, actor.Id, "Pantry");
        var drinks = await CreateCategoryAsync(factory, actor.Id, "Drinks");

        var createModel = new ProductFormViewModel
        {
            CategoryId = pantry.CategoryId,
            ProductName = "  Oat Cereal  ",
            MinimumStock = 3.5m
        };
        var created = await CatalogAsync(factory, (service, _) => service.CreateProductAsync(createModel, actor.Id));
        Assert.Equal(CatalogSaveStatus.Success, created.Status);
        var product = await factory.InScopeAsync((db, _) => db.Products.SingleAsync());
        Assert.Equal("Oat Cereal", product.ProductName);

        var duplicate = await CatalogAsync(factory, (service, _) => service.CreateProductAsync(
            new ProductFormViewModel { CategoryId = pantry.CategoryId, ProductName = "oat cereal", MinimumStock = 1 }, actor.Id));
        Assert.Equal(CatalogSaveStatus.DuplicateName, duplicate.Status);

        var otherCategoryProduct = await CatalogAsync(factory, (service, _) => service.CreateProductAsync(
            new ProductFormViewModel { CategoryId = drinks.CategoryId, ProductName = "Oat Cereal", MinimumStock = 1 }, actor.Id));
        Assert.Equal(CatalogSaveStatus.Success, otherCategoryProduct.Status);

        var updated = await CatalogAsync(factory, (service, _) => service.UpdateProductAsync(
            new ProductFormViewModel
            {
                ProductId = product.ProductId,
                CategoryId = pantry.CategoryId,
                ProductName = "Oat Cereal Family Pack",
                MinimumStock = 5
            }, actor.Id));
        Assert.Equal(CatalogSaveStatus.Success, updated.Status);

        var filtered = await factory.InScopeAsync((_, services) =>
            services.GetRequiredService<CatalogManagementService>().GetProductsAsync("Family", pantry.CategoryId));
        Assert.Single(filtered.Products);
        Assert.Equal(product.ProductId, filtered.Products[0].ProductId);
        var otherFilter = await factory.InScopeAsync((_, services) =>
            services.GetRequiredService<CatalogManagementService>().GetProductsAsync(null, drinks.CategoryId));
        Assert.Single(otherFilter.Products);
        Assert.Equal("Drinks", otherFilter.Products[0].CategoryName);

        var deactivated = await CatalogAsync(factory, (service, _) => service.DeactivateProductAsync(product.ProductId, actor.Id));
        Assert.Equal(CatalogSaveStatus.Success, deactivated.Status);
        var savedProduct = await factory.InScopeAsync((db, _) => db.Products.SingleAsync(item => item.ProductId == product.ProductId));
        Assert.False(savedProduct.IsActive);

        var logs = await factory.InScopeAsync((db, _) => db.AuditLogs
            .Where(log => log.EntityName == "Product" && log.RecordId == product.ProductId.ToString())
            .OrderBy(log => log.AuditId)
            .ToListAsync());
        Assert.Equal(new[] { "Created", "Updated", "Deactivated" }, logs.Select(log => log.Action));
        Assert.All(logs, log => Assert.Equal(actor.Id, log.UserId));
        Assert.Contains("3.5", logs[0].NewValues);
        Assert.Contains("Oat Cereal", logs[1].OldValues);
        Assert.Contains("Oat Cereal Family Pack", logs[1].NewValues);

        var allLogsCount = await factory.InScopeAsync((db, _) => db.AuditLogs.CountAsync());
        Assert.Equal(6, allLogsCount); // two category creates plus four successful product changes
    }

    [Fact]
    public async Task Inactive_categories_are_not_available_for_new_products_and_failed_changes_do_not_audit()
    {
        await using var factory = new SmartInventoryWebFactory();
        var actor = await CreateUserAsync(factory, AppRoleNames.Admin);
        var category = await CreateCategoryAsync(factory, actor.Id, "Seasonal");
        var product = await CreateProductAsync(factory, actor.Id, category.CategoryId, "Seasonal Box");

        var deactivatedCategory = await CatalogAsync(factory, (service, _) => service.DeactivateCategoryAsync(category.CategoryId, actor.Id));
        Assert.Equal(CatalogSaveStatus.Success, deactivatedCategory.Status);

        var options = await factory.InScopeAsync((_, services) =>
            services.GetRequiredService<CatalogManagementService>().GetActiveCategoryOptionsAsync());
        Assert.DoesNotContain(options, option => option.Value == category.CategoryId.ToString());

        var invalidCreate = await CatalogAsync(factory, (service, _) => service.CreateProductAsync(
            new ProductFormViewModel { CategoryId = category.CategoryId, ProductName = "Not Allowed", MinimumStock = 0 }, actor.Id));
        Assert.Equal(CatalogSaveStatus.InvalidCategory, invalidCreate.Status);

        var invalidUpdate = await CatalogAsync(factory, (service, _) => service.UpdateProductAsync(
            new ProductFormViewModel
            {
                ProductId = product.ProductId,
                CategoryId = 99999,
                ProductName = "Changed Name",
                MinimumStock = 2
            }, actor.Id));
        Assert.Equal(CatalogSaveStatus.InvalidCategory, invalidUpdate.Status);

        var unchangedProduct = await factory.InScopeAsync((db, _) => db.Products.SingleAsync());
        Assert.Equal("Seasonal Box", unchangedProduct.ProductName);
        Assert.Equal(category.CategoryId, unchangedProduct.CategoryId);
        var auditActions = await factory.InScopeAsync((db, _) => db.AuditLogs.Select(log => log.Action).ToListAsync());
        Assert.Equal(3, auditActions.Count);
        Assert.Equal(2, auditActions.Count(action => action == "Created"));
        Assert.Single(auditActions, action => action == "Deactivated");

        var invalidCategoryForm = new CategoryFormViewModel { CategoryName = "", Description = new string('x', 501) };
        var categoryErrors = Validate(invalidCategoryForm);
        Assert.Contains(categoryErrors, error => error.MemberNames.Contains(nameof(CategoryFormViewModel.CategoryName)));
        Assert.Contains(categoryErrors, error => error.MemberNames.Contains(nameof(CategoryFormViewModel.Description)));

        var invalidProductForm = new ProductFormViewModel { CategoryId = 0, ProductName = new string('p', 151), MinimumStock = -0.1m };
        var productErrors = Validate(invalidProductForm);
        Assert.Contains(productErrors, error => error.MemberNames.Contains(nameof(ProductFormViewModel.CategoryId)));
        Assert.Contains(productErrors, error => error.MemberNames.Contains(nameof(ProductFormViewModel.ProductName)));
        Assert.Contains(productErrors, error => error.MemberNames.Contains(nameof(ProductFormViewModel.MinimumStock)));
    }

    [Theory]
    [InlineData(AppRoleNames.SuperAdmin, true)]
    [InlineData(AppRoleNames.Admin, true)]
    [InlineData(AppRoleNames.Staff, false)]
    public async Task Catalog_management_routes_follow_existing_role_policies(string role, bool canManage)
    {
        await using var factory = new SmartInventoryWebFactory();
        var actor = await CreateUserAsync(factory, AppRoleNames.SuperAdmin);
        var category = await CreateCategoryAsync(factory, actor.Id, "Catalog Access");
        await CreateProductAsync(factory, actor.Id, category.CategoryId, "Access Item");

        var signedIn = await CreateSignedInClientAsync(factory, role);
        using (signedIn.Client)
        {
            var client = signedIn.Client;
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/Products")).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/Products/Details/1")).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/Products?search=Access&categoryId=1")).StatusCode);

            var createProduct = await client.GetAsync("/Products/Create");
            var categoryIndex = await client.GetAsync("/Categories");
            var categoryCreate = await client.GetAsync("/Categories/Create");

            if (canManage)
            {
                Assert.Equal(HttpStatusCode.OK, createProduct.StatusCode);
                Assert.Equal(HttpStatusCode.OK, categoryIndex.StatusCode);
                Assert.Equal(HttpStatusCode.OK, categoryCreate.StatusCode);

                var productPost = await PostFormAsync(client, "/Products/Create", signedIn.Token, new Dictionary<string, string>
                {
                    ["CategoryId"] = category.CategoryId.ToString(),
                    ["ProductName"] = $"Authorized {role} Item",
                    ["MinimumStock"] = "2"
                });
                var categoryPost = await PostFormAsync(client, "/Categories/Create", signedIn.Token, new Dictionary<string, string>
                {
                    ["CategoryName"] = $"Authorized {role} Category"
                });
                Assert.Equal(HttpStatusCode.Redirect, productPost.StatusCode);
                Assert.Equal(HttpStatusCode.Redirect, categoryPost.StatusCode);

                var catalogAuditUsers = await factory.InScopeAsync((db, _) => db.AuditLogs
                    .Where(log => log.EntityName == "Product" && log.Action == "Created")
                    .Select(log => log.UserId)
                    .ToListAsync());
                Assert.Contains(signedIn.UserId, catalogAuditUsers);
            }
            else
            {
                Assert.Equal(HttpStatusCode.Redirect, createProduct.StatusCode);
                Assert.Contains("AccessDenied", createProduct.Headers.Location?.ToString());
                Assert.Equal(HttpStatusCode.Redirect, categoryIndex.StatusCode);
                Assert.Equal(HttpStatusCode.Redirect, categoryCreate.StatusCode);

                var before = await factory.InScopeAsync(async (db, _) => (
                    Products: await db.Products.CountAsync(),
                    Categories: await db.Categories.CountAsync(),
                    AuditLogs: await db.AuditLogs.CountAsync()));
                var productPost = await PostFormAsync(client, "/Products/Create", signedIn.Token, new Dictionary<string, string>
                {
                    ["CategoryId"] = category.CategoryId.ToString(),
                    ["ProductName"] = "Staff Must Not Create",
                    ["MinimumStock"] = "1"
                });
                var categoryPost = await PostFormAsync(client, "/Categories/Create", signedIn.Token, new Dictionary<string, string>
                {
                    ["CategoryName"] = "Staff Must Not Create"
                });
                Assert.Equal(HttpStatusCode.Redirect, productPost.StatusCode);
                Assert.Contains("AccessDenied", productPost.Headers.Location?.ToString());
                Assert.Equal(HttpStatusCode.Redirect, categoryPost.StatusCode);
                Assert.Contains("AccessDenied", categoryPost.Headers.Location?.ToString());
                var after = await factory.InScopeAsync(async (db, _) => (
                    Products: await db.Products.CountAsync(),
                    Categories: await db.Categories.CountAsync(),
                    AuditLogs: await db.AuditLogs.CountAsync()));
                Assert.Equal(before, after);
            }
        }
    }

    private static IReadOnlyList<ValidationResult> Validate(object model)
    {
        var results = new List<ValidationResult>();
        Validator.TryValidateObject(model, new ValidationContext(model), results, validateAllProperties: true);
        return results;
    }

    private static Task<CatalogSaveResult> CatalogAsync(
        SmartInventoryWebFactory factory,
        Func<CatalogManagementService, IServiceProvider, Task<CatalogSaveResult>> operation) =>
        factory.InScopeAsync((_, services) => operation(
            services.GetRequiredService<CatalogManagementService>(), services));

    private static Task<Category> CreateCategoryAsync(SmartInventoryWebFactory factory, string actorId, string name) =>
        factory.InScopeAsync(async (db, services) =>
        {
            var service = services.GetRequiredService<CatalogManagementService>();
            var result = await service.CreateCategoryAsync(new CategoryFormViewModel { CategoryName = name }, actorId);
            Assert.Equal(CatalogSaveStatus.Success, result.Status);
            return await db.Categories.SingleAsync(category => category.CategoryName == name);
        });

    private static Task<Product> CreateProductAsync(SmartInventoryWebFactory factory, string actorId, int categoryId, string name) =>
        factory.InScopeAsync(async (db, services) =>
        {
            var service = services.GetRequiredService<CatalogManagementService>();
            var result = await service.CreateProductAsync(
                new ProductFormViewModel { CategoryId = categoryId, ProductName = name, MinimumStock = 1 }, actorId);
            Assert.Equal(CatalogSaveStatus.Success, result.Status);
            return await db.Products.SingleAsync(product => product.ProductName == name);
        });

    private static Task<ApplicationUser> CreateUserAsync(SmartInventoryWebFactory factory, string role) =>
        factory.InScopeAsync(async (_, services) =>
        {
            var userManager = services.GetRequiredService<UserManager<ApplicationUser>>();
            var user = new ApplicationUser
            {
                UserName = $"catalog-{Guid.NewGuid():N}@example.test",
                Email = $"catalog-{Guid.NewGuid():N}@example.test",
                FullName = "Catalog Tester",
                EmailConfirmed = true,
                IsActive = true,
                ApprovalStatus = StaffApprovalStatus.Approved
            };
            user.UserName = user.Email;
            var create = await userManager.CreateAsync(user, TestPassword);
            Assert.True(create.Succeeded, string.Join("; ", create.Errors.Select(error => error.Description)));
            var addRole = await userManager.AddToRoleAsync(user, role);
            Assert.True(addRole.Succeeded, string.Join("; ", addRole.Errors.Select(error => error.Description)));
            return user;
        });

    private static async Task<(HttpClient Client, string Token, string UserId)> CreateSignedInClientAsync(
        SmartInventoryWebFactory factory,
        string role)
    {
        var user = await CreateUserAsync(factory, role);
        var client = factory.CreateHttpsClient();
        var loginPage = await client.GetStringAsync("/Account/Login");
        var token = Regex.Match(loginPage, "<input[^>]*name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"", RegexOptions.IgnoreCase)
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
        return (client, WebUtility.HtmlDecode(token), user.Id);
    }

    private static async Task<HttpResponseMessage> PostFormAsync(
        HttpClient client,
        string path,
        string fallbackToken,
        Dictionary<string, string> fields)
    {
        var pageResponse = await client.GetAsync(path);
        var token = fallbackToken;
        if (pageResponse.StatusCode == HttpStatusCode.OK)
        {
            var page = await pageResponse.Content.ReadAsStringAsync();
            token = Regex.Match(page, "<input[^>]*name=\\\"__RequestVerificationToken\\\"[^>]*value=\\\"([^\\\"]+)\\\"", RegexOptions.IgnoreCase)
                .Groups[1].Value;
        }
        Assert.False(string.IsNullOrWhiteSpace(token));
        fields["__RequestVerificationToken"] = WebUtility.HtmlDecode(token);
        return await client.PostAsync(path, new FormUrlEncodedContent(fields));
    }
}
