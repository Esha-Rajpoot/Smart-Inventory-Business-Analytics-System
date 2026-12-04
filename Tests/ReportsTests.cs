using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using smart_inventory.Configuration;
using smart_inventory.Models.Entities;
using smart_inventory.Models.Identity;
using smart_inventory.Services.Reports;
using Xunit;

namespace SmartInventory.Authentication.Tests;

public sealed class ReportsTests
{
    private const string TestPassword = "Reports-Test-Pass1!";

    [Fact]
    public async Task Reports_apply_inclusive_date_filters_aggregate_headers_and_reuse_current_stock_rules()
    {
        await using var factory = new SmartInventoryWebFactory();
        await SeedReportDataAsync(factory);

        var reports = await factory.InScopeAsync((_, services) =>
            services.GetRequiredService<ReportsQueryService>().GetReportsAsync(
                new DateOnly(2026, 5, 10), new DateOnly(2026, 5, 10),
                new DateOnly(2026, 5, 11), new DateOnly(2026, 5, 11)));

        Assert.True(reports.IsSalesDateRangeValid);
        Assert.True(reports.IsPurchaseDateRangeValid);
        Assert.Equal(1, reports.TotalSalesCount);
        Assert.Equal(2250m, reports.TotalSalesRevenue);
        var sale = Assert.Single(reports.Sales);
        Assert.Equal("Reports Test User", sale.RecordedBy);
        Assert.Equal(2250m, sale.TotalAmount);

        Assert.Equal(1, reports.TotalPurchaseCount);
        Assert.Equal(5000m, reports.TotalPurchaseValue);
        var purchase = Assert.Single(reports.Purchases);
        Assert.Equal("Reports Supplier", purchase.SupplierName);
        Assert.Equal(5000m, purchase.TotalAmount);

        Assert.Equal(3, reports.Inventory.Count);
        Assert.Equal("Low Stock", Assert.Single(reports.Inventory, item => item.ProductName == "Reports Low Stock").StockStatus);
        Assert.Equal("Out of Stock", Assert.Single(reports.Inventory, item => item.ProductName == "Reports Out of Stock").StockStatus);
        Assert.Equal("In Stock", Assert.Single(reports.Inventory, item => item.ProductName == "Reports In Stock").StockStatus);
        Assert.Equal(5m, Assert.Single(reports.Inventory, item => item.ProductName == "Reports Low Stock").AvailableQuantity);
    }

    [Fact]
    public async Task Reports_invalid_date_ranges_return_validation_errors_without_report_rows()
    {
        await using var factory = new SmartInventoryWebFactory();
        await SeedReportDataAsync(factory);

        var reports = await factory.InScopeAsync((_, services) =>
            services.GetRequiredService<ReportsQueryService>().GetReportsAsync(
                new DateOnly(2026, 5, 12), new DateOnly(2026, 5, 10),
                new DateOnly(2026, 5, 12), new DateOnly(2026, 5, 11)));

        Assert.False(reports.IsSalesDateRangeValid);
        Assert.False(reports.IsPurchaseDateRangeValid);
        Assert.Contains("start date", reports.SalesDateRangeError, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("start date", reports.PurchaseDateRangeError, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(reports.Sales);
        Assert.Empty(reports.Purchases);
        Assert.Equal(0, reports.TotalSalesCount);
        Assert.Equal(0, reports.TotalPurchaseCount);
    }

    [Fact]
    public async Task Reports_empty_database_renders_empty_states_and_native_print_control()
    {
        await using var factory = new SmartInventoryWebFactory();
        using var client = await CreateSignedInClientAsync(factory, AppRoleNames.Admin);

        var response = await client.GetAsync("/Workspace/Placeholder?section=Reports", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var html = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.Contains("Sales report", html);
        Assert.Contains("Purchase report", html);
        Assert.Contains("Inventory report", html);
        Assert.Contains("No sales match this period", html);
        Assert.Contains("No purchases match this period", html);
        Assert.Contains("No products found", html);
        Assert.Contains("onclick=\"window.print()\"", html);
        Assert.Contains("Reports", html);

        var contentRoot = factory.Services.GetRequiredService<IWebHostEnvironment>().ContentRootPath;
        var stylesheet = await File.ReadAllTextAsync(Path.Combine(contentRoot, "wwwroot", "css", "site.css"));
        Assert.Contains("@media print", stylesheet);
        Assert.Contains(".sidebar, .sidebar-scrim, .topbar, .app-footer, .no-print", stylesheet);
    }

    [Theory]
    [InlineData(AppRoleNames.Staff, false)]
    [InlineData(AppRoleNames.Admin, true)]
    [InlineData(AppRoleNames.SuperAdmin, true)]
    public async Task Reports_route_uses_the_existing_view_analytics_policy(string role, bool canAccess)
    {
        await using var factory = new SmartInventoryWebFactory();
        using var client = await CreateSignedInClientAsync(factory, role);

        var response = await client.GetAsync("/Workspace/Placeholder?section=Reports", TestContext.Current.CancellationToken);

        if (!canAccess)
        {
            Assert.Equal(HttpStatusCode.Found, response.StatusCode);
            Assert.Contains("/Account/AccessDenied", response.Headers.Location?.ToString());
            return;
        }

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var html = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.Contains("Sales report", html);
        Assert.Contains("Purchase report", html);
        Assert.Contains("side-link active", html);
    }

    private static Task SeedReportDataAsync(SmartInventoryWebFactory factory) =>
        factory.InScopeAsync(async (db, services) =>
        {
            var user = await CreateUserAsync(services, AppRoleNames.Admin);
            var category = new Category { CategoryName = $"Reports Category {Guid.NewGuid():N}" };
            var supplier = new Supplier { Name = "Reports Supplier" };
            db.Categories.Add(category);
            db.Suppliers.Add(supplier);
            await db.SaveChangesAsync();

            var lowStock = new Product
            {
                CategoryId = category.CategoryId,
                ProductName = "Reports Low Stock",
                MinimumStock = 5m
            };
            var outOfStock = new Product
            {
                CategoryId = category.CategoryId,
                ProductName = "Reports Out of Stock",
                MinimumStock = 2m
            };
            var inStock = new Product
            {
                CategoryId = category.CategoryId,
                ProductName = "Reports In Stock",
                MinimumStock = 2m
            };
            db.Products.AddRange(lowStock, outOfStock, inStock);
            await db.SaveChangesAsync();

            var saleInPeriod = new Sale
            {
                UserId = user.Id,
                SaleDate = UtcDate(2026, 5, 10, 23, 59),
                TotalAmount = 2250m,
                Status = "Recorded"
            };
            var saleOutsidePeriod = new Sale
            {
                UserId = user.Id,
                SaleDate = UtcDate(2026, 5, 12, 0, 0),
                TotalAmount = 400m,
                Status = "Recorded"
            };
            var purchaseInPeriod = new Purchase
            {
                SupplierId = supplier.SupplierId,
                UserId = user.Id,
                PurchaseDate = UtcDate(2026, 5, 11, 12, 0),
                TotalAmount = 5000m,
                Status = "Recorded"
            };
            var purchaseOutsidePeriod = new Purchase
            {
                SupplierId = supplier.SupplierId,
                UserId = user.Id,
                PurchaseDate = UtcDate(2026, 5, 12, 12, 0),
                TotalAmount = 300m,
                Status = "Recorded"
            };
            db.Sales.AddRange(saleInPeriod, saleOutsidePeriod);
            db.Purchases.AddRange(purchaseInPeriod, purchaseOutsidePeriod);
            db.StockBatches.AddRange(
                new StockBatch { ProductId = lowStock.ProductId, BatchNumber = "REPORT-LOW", QuantityAvailable = 5m },
                new StockBatch { ProductId = inStock.ProductId, BatchNumber = "REPORT-IN", QuantityAvailable = 8m });
            await db.SaveChangesAsync();
            return true;
        });

    private static DateTimeOffset UtcDate(int year, int month, int day, int hour, int minute) =>
        new(year, month, day, hour, minute, 0, TimeSpan.Zero);

    private static async Task<ApplicationUser> CreateUserAsync(IServiceProvider services, string role)
    {
        var userManager = services.GetRequiredService<UserManager<ApplicationUser>>();
        var email = $"reports-{Guid.NewGuid():N}@example.test";
        var user = new ApplicationUser
        {
            UserName = email,
            Email = email,
            FullName = "Reports Test User",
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
