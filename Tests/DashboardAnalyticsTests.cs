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

public sealed class DashboardAnalyticsTests
{
    private const string TestPassword = "Dashboard-Test-Pass1!";

    [Fact]
    public async Task Dashboard_aggregates_stock_per_product_and_uses_recorded_transaction_headers()
    {
        await using var factory = new SmartInventoryWebFactory();
        await SeedDashboardDataAsync(factory);

        var result = await factory.InScopeAsync(async (_, services) =>
        {
            var query = services.GetRequiredService<DashboardQueryService>();
            return (Operational: await query.GetOperationalDashboardAsync(), Financial: await query.GetFinancialAnalyticsAsync());
        });

        Assert.Equal(1, result.Operational.ActiveProductCount);
        Assert.Equal(1, result.Operational.ActiveSupplierCount);
        Assert.Equal(1, result.Operational.ProductsWithStockCount);
        Assert.Equal(2, result.Operational.LowStockProductCount);
        Assert.Equal(2, result.Operational.InventoryOverview.Count);
        var product = Assert.Single(result.Operational.InventoryOverview, item => item.ProductName == "Dashboard Test Product");
        Assert.Equal(7m, product.AvailableQuantity);
        Assert.True(product.IsLowStock); // Equality with the minimum is low stock.
        var inactive = Assert.Single(result.Operational.InventoryOverview, item => item.ProductName == "Inactive Zero Stock Product");
        Assert.False(inactive.IsActive);
        Assert.Equal(0m, inactive.AvailableQuantity);
        Assert.True(inactive.IsLowStock);
        Assert.Equal(2, result.Operational.LowStockProducts.Count);

        Assert.Equal(1, result.Financial.TotalRecordedPurchases);
        Assert.Equal(5000m, result.Financial.TotalPurchaseValue);
        Assert.Equal(1, result.Financial.TotalRecordedSales);
        Assert.Equal(2250m, result.Financial.TotalSalesRevenue);
        Assert.Equal(7, result.Financial.SalesByDay.Count);
        Assert.Equal(2250m, result.Financial.MaximumDailySales);
        Assert.Equal(2250m, Assert.Single(result.Financial.RecentSales).TotalAmount);
        Assert.Equal(5000m, Assert.Single(result.Financial.RecentPurchases).TotalAmount);
    }

    [Fact]
    public async Task Dashboard_empty_database_returns_zero_totals_and_seven_zero_chart_days()
    {
        await using var factory = new SmartInventoryWebFactory();

        var result = await factory.InScopeAsync(async (_, services) =>
        {
            var query = services.GetRequiredService<DashboardQueryService>();
            return (Operational: await query.GetOperationalDashboardAsync(), Financial: await query.GetFinancialAnalyticsAsync());
        });

        Assert.Equal(0, result.Operational.ActiveProductCount);
        Assert.Equal(0, result.Operational.ActiveSupplierCount);
        Assert.Equal(0, result.Operational.ProductsWithStockCount);
        Assert.Equal(0, result.Operational.LowStockProductCount);
        Assert.Empty(result.Operational.InventoryOverview);
        Assert.Empty(result.Operational.LowStockProducts);
        Assert.Equal(0, result.Financial.TotalRecordedPurchases);
        Assert.Equal(0m, result.Financial.TotalPurchaseValue);
        Assert.Equal(0, result.Financial.TotalRecordedSales);
        Assert.Equal(0m, result.Financial.TotalSalesRevenue);
        Assert.Equal(7, result.Financial.SalesByDay.Count);
        Assert.All(result.Financial.SalesByDay, day => Assert.Equal(0m, day.TotalAmount));
        Assert.Empty(result.Financial.RecentSales);
        Assert.Empty(result.Financial.RecentPurchases);
    }

    [Theory]
    [InlineData(AppRoleNames.Staff, false)]
    [InlineData(AppRoleNames.Admin, true)]
    [InlineData(AppRoleNames.SuperAdmin, true)]
    public async Task Dashboard_only_analytics_roles_receive_financial_data(string role, bool canViewAnalytics)
    {
        await using var factory = new SmartInventoryWebFactory();
        await SeedDashboardDataAsync(factory);
        using var client = await CreateSignedInClientAsync(factory, role);

        var response = await client.GetAsync("/", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var html = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.Contains("Active products", html);
        Assert.Contains("Product inventory", html);

        if (canViewAnalytics)
        {
            Assert.Contains("Recorded purchases", html);
            Assert.Contains("Sales revenue: Rs 2,250.00", html);
            Assert.Contains("Recent sales", html);
        }
        else
        {
            Assert.DoesNotContain("Financial analytics", html);
            Assert.DoesNotContain("Recorded purchases", html);
            Assert.DoesNotContain("Sales revenue", html);
            Assert.DoesNotContain("Recent sales", html);
            Assert.DoesNotContain("2,250.00", html);
            Assert.DoesNotContain("5,000.00", html);
        }
    }

    private static Task SeedDashboardDataAsync(SmartInventoryWebFactory factory) =>
        factory.InScopeAsync(async (db, services) =>
        {
            var user = await CreateUserAsync(services, AppRoleNames.Admin);
            var category = new Category { CategoryName = $"Dashboard {Guid.NewGuid():N}" };
            var supplier = new Supplier { Name = $"Dashboard Supplier {Guid.NewGuid():N}" };
            db.Categories.Add(category);
            db.Suppliers.Add(supplier);
            await db.SaveChangesAsync();

            var product = new Product
            {
                CategoryId = category.CategoryId,
                ProductName = "Dashboard Test Product",
                MinimumStock = 7m,
                IsActive = true
            };
            var inactiveProduct = new Product
            {
                CategoryId = category.CategoryId,
                ProductName = "Inactive Zero Stock Product",
                MinimumStock = 0m,
                IsActive = false
            };
            db.Products.AddRange(product, inactiveProduct);
            await db.SaveChangesAsync();

            var batch = new StockBatch
            {
                ProductId = product.ProductId,
                BatchNumber = "DASH-BATCH-1",
                QuantityAvailable = 7m,
                UnitPurchaseCost = 500m
            };
            var purchase = new Purchase
            {
                SupplierId = supplier.SupplierId,
                UserId = user.Id,
                TotalAmount = 5000m,
                Status = "Recorded",
                PurchaseDate = DateTimeOffset.UtcNow
            };
            var sale = new Sale
            {
                UserId = user.Id,
                TotalAmount = 2250m,
                Status = "Recorded",
                SaleDate = DateTimeOffset.UtcNow
            };
            db.StockBatches.Add(batch);
            db.Purchases.Add(purchase);
            db.Sales.Add(sale);
            await db.SaveChangesAsync();

            // A matching purchase detail must not be counted as stock a second time.
            db.PurchaseDetails.Add(new PurchaseDetail
            {
                PurchaseId = purchase.PurchaseId,
                BatchId = batch.BatchId,
                Quantity = 10m,
                UnitCost = 500m
            });
            await db.SaveChangesAsync();
            return true;
        });

    private static async Task<ApplicationUser> CreateUserAsync(IServiceProvider services, string role)
    {
        var userManager = services.GetRequiredService<UserManager<ApplicationUser>>();
        var email = $"dashboard-{Guid.NewGuid():N}@example.test";
        var user = new ApplicationUser
        {
            UserName = email,
            Email = email,
            FullName = "Dashboard Test User",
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
