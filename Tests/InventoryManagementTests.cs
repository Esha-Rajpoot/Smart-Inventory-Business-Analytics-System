using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using smart_inventory.Configuration;
using smart_inventory.Models.Entities;
using smart_inventory.Models.Identity;
using smart_inventory.Services.Inventory;
using Xunit;

namespace SmartInventory.Authentication.Tests;

public sealed class InventoryManagementTests
{
    private const string TestPassword = "Inventory-Test-Pass1!";

    [Fact]
    public async Task Inventory_sums_batch_quantities_and_marks_low_stock_without_counting_purchase_details_again()
    {
        await using var factory = new SmartInventoryWebFactory();
        var seeded = await SeedInventoryAsync(factory);

        var inventory = await InventoryAsync(factory, (service, _) => service.GetInventoryAsync(null, null));

        var mouse = Assert.Single(inventory.Products, product => product.ProductName == "Wireless Mouse");
        Assert.Equal(12m, mouse.AvailableQuantity);
        Assert.Equal(10m, mouse.MinimumStock);
        Assert.False(mouse.IsLowStock);
        Assert.Equal(2, mouse.Batches.Count);
        Assert.Equal("BATCH-1", mouse.Batches[0].BatchNumber);
        Assert.Equal(10m, mouse.Batches[0].QuantityAvailable);
        Assert.Equal(new DateOnly(2027, 12, 31), mouse.Batches[0].ExpiryDate);

        var low = Assert.Single(inventory.Products, product => product.ProductName == "Low Stock Mouse");
        Assert.Equal(2m, low.AvailableQuantity);
        Assert.True(low.IsLowStock);

        var noStock = Assert.Single(inventory.Products, product => product.ProductName == "Zero Minimum Mouse");
        Assert.Equal(0m, noStock.AvailableQuantity);
        Assert.True(noStock.IsLowStock);
        Assert.Empty(noStock.Batches);

        var inactive = Assert.Single(inventory.Products, product => product.ProductName == "Inactive Mouse");
        Assert.False(inactive.IsActive);
        Assert.Equal(5m, inactive.AvailableQuantity);
        Assert.True(inactive.IsLowStock);

        Assert.Equal(3, inventory.LowStockCount);
        Assert.Equal(seeded.Category.CategoryName, mouse.CategoryName);
    }

    [Fact]
    public async Task Inventory_search_and_category_filter_return_matching_products()
    {
        await using var factory = new SmartInventoryWebFactory();
        var seeded = await SeedInventoryAsync(factory);

        var searched = await InventoryAsync(factory, (service, _) => service.GetInventoryAsync("  wireless ", null));
        Assert.Equal(new[] { "Wireless Mouse" }, searched.Products.Select(product => product.ProductName));

        var categoryFiltered = await InventoryAsync(factory,
            (service, _) => service.GetInventoryAsync(null, seeded.OtherCategory.CategoryId));
        Assert.Equal(new[] { "Inactive Mouse", "Low Stock Mouse", "Zero Minimum Mouse" },
            categoryFiltered.Products.Select(product => product.ProductName));
        Assert.Equal(seeded.OtherCategory.CategoryId, categoryFiltered.CategoryId);
    }

    [Theory]
    [InlineData(AppRoleNames.SuperAdmin)]
    [InlineData(AppRoleNames.Admin)]
    [InlineData(AppRoleNames.Staff)]
    public async Task Inventory_route_allows_each_existing_role(string role)
    {
        await using var factory = new SmartInventoryWebFactory();
        using var client = await CreateSignedInClientAsync(factory, role);

        var response = await client.GetAsync("/Inventory", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var html = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.Contains("Inventory", html);
    }

    private static Task<T> InventoryAsync<T>(
        SmartInventoryWebFactory factory,
        Func<InventoryQueryService, IServiceProvider, Task<T>> operation) =>
        factory.InScopeAsync((_, services) => operation(services.GetRequiredService<InventoryQueryService>(), services));

    private static Task<SeededInventoryData> SeedInventoryAsync(SmartInventoryWebFactory factory) =>
        factory.InScopeAsync(async (db, services) =>
        {
            var user = await CreateUserAsync(services, AppRoleNames.Admin);
            var category = new Category { CategoryName = $"Inventory {Guid.NewGuid():N}" };
            var otherCategory = new Category { CategoryName = $"Other Inventory {Guid.NewGuid():N}" };
            var supplier = new Supplier { Name = $"Inventory Supplier {Guid.NewGuid():N}" };
            db.Categories.AddRange(category, otherCategory);
            db.Suppliers.Add(supplier);
            await db.SaveChangesAsync();

            var mouse = new Product
            {
                CategoryId = category.CategoryId,
                ProductName = "Wireless Mouse",
                MinimumStock = 10m
            };
            var lowStock = new Product
            {
                CategoryId = otherCategory.CategoryId,
                ProductName = "Low Stock Mouse",
                MinimumStock = 3m
            };
            var zeroMinimum = new Product
            {
                CategoryId = otherCategory.CategoryId,
                ProductName = "Zero Minimum Mouse",
                MinimumStock = 0m
            };
            var inactive = new Product
            {
                CategoryId = otherCategory.CategoryId,
                ProductName = "Inactive Mouse",
                MinimumStock = 5m,
                IsActive = false
            };
            db.Products.AddRange(mouse, lowStock, zeroMinimum, inactive);
            await db.SaveChangesAsync();

            var mouseBatch = new StockBatch
            {
                ProductId = mouse.ProductId,
                BatchNumber = "BATCH-1",
                QuantityAvailable = 10m,
                UnitPurchaseCost = 500m,
                ExpiryDate = new DateOnly(2027, 12, 31)
            };
            var secondMouseBatch = new StockBatch
            {
                ProductId = mouse.ProductId,
                BatchNumber = "BATCH-2",
                QuantityAvailable = 2m,
                UnitPurchaseCost = 500m
            };
            db.StockBatches.AddRange(
                mouseBatch,
                secondMouseBatch,
                new StockBatch { ProductId = lowStock.ProductId, BatchNumber = "LOW-1", QuantityAvailable = 2m },
                new StockBatch { ProductId = inactive.ProductId, BatchNumber = "INACTIVE-1", QuantityAvailable = 5m });
            await db.SaveChangesAsync();

            var purchase = new Purchase
            {
                SupplierId = supplier.SupplierId,
                UserId = user.Id,
                TotalAmount = 5000m,
                Status = "Recorded"
            };
            db.Purchases.Add(purchase);
            await db.SaveChangesAsync();
            db.PurchaseDetails.Add(new PurchaseDetail
            {
                PurchaseId = purchase.PurchaseId,
                BatchId = mouseBatch.BatchId,
                Quantity = 10m,
                UnitCost = 500m
            });
            await db.SaveChangesAsync();

            return new SeededInventoryData(category, otherCategory);
        });

    private static async Task<ApplicationUser> CreateUserAsync(IServiceProvider services, string role)
    {
        var userManager = services.GetRequiredService<UserManager<ApplicationUser>>();
        var email = $"inventory-{Guid.NewGuid():N}@example.test";
        var user = new ApplicationUser
        {
            UserName = email,
            Email = email,
            FullName = "Inventory Test User",
            EmailConfirmed = true,
            IsActive = true,
            ApprovalStatus = StaffApprovalStatus.Approved
        };
        var created = await userManager.CreateAsync(user, TestPassword);
        Assert.True(created.Succeeded, string.Join("; ", created.Errors.Select(error => error.Description)));
        var assigned = await userManager.AddToRoleAsync(user, role);
        Assert.True(assigned.Succeeded, string.Join("; ", assigned.Errors.Select(error => error.Description)));
        return user;
    }

    private static async Task<HttpClient> CreateSignedInClientAsync(SmartInventoryWebFactory factory, string role)
    {
        var user = await factory.InScopeAsync((_, services) => CreateUserAsync(services, role));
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

    private sealed record SeededInventoryData(Category Category, Category OtherCategory);
}
