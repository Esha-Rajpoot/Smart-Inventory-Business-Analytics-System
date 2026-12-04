using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using smart_inventory.Configuration;
using smart_inventory.Models.Entities;
using smart_inventory.Models.Identity;
using smart_inventory.Services.Dashboard;
using Xunit;

namespace SmartInventory.Authentication.Tests;

public sealed class AnalyticsTests
{
    private const string TestPassword = "Analytics-Test-Pass1!";

    [Fact]
    public async Task Analytics_uses_recorded_totals_and_stock_batch_quantities()
    {
        await using var factory = new SmartInventoryWebFactory();
        await SeedAnalyticsDataAsync(factory);

        var analytics = await factory.InScopeAsync((_, services) =>
            services.GetRequiredService<DashboardQueryService>().GetAnalyticsAsync());

        Assert.Equal(2, analytics.ActiveProductCount);
        Assert.Equal(1, analytics.ActiveSupplierCount);
        Assert.Equal(2, analytics.ProductsWithStockCount);
        Assert.Equal(1, analytics.ZeroStockProductCount);
        Assert.Equal(2, analytics.LowStockProductCount);
        Assert.Equal(3, analytics.InventoryProducts.Count);
        Assert.Equal("Analytics In Stock", Assert.Single(analytics.InStockProducts, item => item.ProductName == "Analytics In Stock").ProductName);
        Assert.Equal("Analytics Zero Stock", Assert.Single(analytics.ZeroStockProducts).ProductName);
        Assert.Equal(3m, Assert.Single(analytics.LowStockProducts, item => item.ProductName == "Analytics In Stock").AvailableQuantity);

        Assert.Equal(2250m, analytics.Financial.TotalSalesRevenue);
        Assert.Equal(1, analytics.Financial.TotalRecordedSales);
        Assert.Equal(5000m, analytics.Financial.TotalPurchaseValue);
        Assert.Equal(1, analytics.Financial.TotalRecordedPurchases);
        Assert.Equal(2250m, analytics.SalesRevenueLastSevenDays);
        Assert.Equal(7, analytics.Financial.SalesByDay.Count);
        Assert.Equal("Analytics Supplier", Assert.Single(analytics.Financial.RecentPurchases).SupplierName);
    }

    [Fact]
    public async Task Analytics_empty_database_has_zero_values_and_renders_empty_states()
    {
        await using var factory = new SmartInventoryWebFactory();
        using var client = await CreateSignedInClientAsync(factory, AppRoleNames.Admin);

        var response = await client.GetAsync("/Workspace/Placeholder?section=Analytics", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var html = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.Contains("Business analytics", html);
        Assert.Contains("No sales in this period", html);
        Assert.Contains("No recorded purchases", html);
        Assert.Contains("No products found", html);
        Assert.Contains("Rs 0.00", html);
    }

    [Theory]
    [InlineData(AppRoleNames.Staff, false)]
    [InlineData(AppRoleNames.Admin, true)]
    [InlineData(AppRoleNames.SuperAdmin, true)]
    public async Task Analytics_route_enforces_existing_view_analytics_policy(string role, bool canAccess)
    {
        await using var factory = new SmartInventoryWebFactory();
        await SeedAnalyticsDataAsync(factory);
        using var client = await CreateSignedInClientAsync(factory, role);

        var response = await client.GetAsync("/Workspace/Placeholder?section=Analytics", TestContext.Current.CancellationToken);

        if (!canAccess)
        {
            Assert.Equal(HttpStatusCode.Found, response.StatusCode);
            Assert.Contains("/Account/AccessDenied", response.Headers.Location?.ToString());
            return;
        }

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        if (canAccess)
        {
            var html = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
            Assert.Contains("Sales revenue", html);
            Assert.Contains("2,250.00", html);
            Assert.Contains("Analytics Supplier", html);
            Assert.Contains("side-link active", html);
        }
    }

    private static Task SeedAnalyticsDataAsync(SmartInventoryWebFactory factory) =>
        factory.InScopeAsync(async (db, services) =>
        {
            var user = await CreateUserAsync(services, AppRoleNames.Admin);
            var category = new Category { CategoryName = $"Analytics Category {Guid.NewGuid():N}" };
            var supplier = new Supplier { Name = "Analytics Supplier" };
            db.Categories.Add(category);
            db.Suppliers.Add(supplier);
            await db.SaveChangesAsync();

            var inStock = new Product
            {
                CategoryId = category.CategoryId,
                ProductName = "Analytics In Stock",
                MinimumStock = 3m,
                IsActive = true
            };
            var zeroStock = new Product
            {
                CategoryId = category.CategoryId,
                ProductName = "Analytics Zero Stock",
                MinimumStock = 0m,
                IsActive = true
            };
            var comfortableStock = new Product
            {
                CategoryId = category.CategoryId,
                ProductName = "Analytics Comfortable Stock",
                MinimumStock = 1m,
                IsActive = false
            };
            db.Products.AddRange(inStock, zeroStock, comfortableStock);
            await db.SaveChangesAsync();

            var batch = new StockBatch
            {
                ProductId = inStock.ProductId,
                BatchNumber = "ANALYTICS-1",
                QuantityAvailable = 3m,
                UnitPurchaseCost = 500m
            };
            var comfortableBatch = new StockBatch
            {
                ProductId = comfortableStock.ProductId,
                BatchNumber = "ANALYTICS-2",
                QuantityAvailable = 8m,
                UnitPurchaseCost = 500m
            };
            var purchase = new Purchase
            {
                SupplierId = supplier.SupplierId,
                UserId = user.Id,
                PurchaseDate = DateTimeOffset.UtcNow,
                TotalAmount = 5000m,
                Status = "Recorded"
            };
            var sale = new Sale
            {
                UserId = user.Id,
                SaleDate = DateTimeOffset.UtcNow,
                TotalAmount = 2250m,
                Status = "Recorded"
            };
            db.StockBatches.AddRange(batch, comfortableBatch);
            db.Purchases.Add(purchase);
            db.Sales.Add(sale);
            await db.SaveChangesAsync();
            return true;
        });

    private static async Task<ApplicationUser> CreateUserAsync(IServiceProvider services, string role)
    {
        var userManager = services.GetRequiredService<UserManager<ApplicationUser>>();
        var email = $"analytics-{Guid.NewGuid():N}@example.test";
        var user = new ApplicationUser
        {
            UserName = email,
            Email = email,
            FullName = "Analytics Test User",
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
}
