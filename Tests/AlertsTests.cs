using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using smart_inventory.Configuration;
using smart_inventory.Models.Entities;
using smart_inventory.Models.Identity;
using smart_inventory.Services.Alerts;
using Xunit;

namespace SmartInventory.Authentication.Tests;

public sealed class AlertsTests
{
    private const string TestPassword = "Alerts-Test-Pass1!";

    [Fact]
    public async Task Alerts_use_inventory_thresholds_include_inactive_products_and_count_attention_once()
    {
        await using var factory = new SmartInventoryWebFactory();
        await SeedAlertProductsAsync(factory);

        var alerts = await factory.InScopeAsync((_, services) =>
            services.GetRequiredService<AlertsQueryService>().GetAlertsAsync());

        Assert.Equal(3, alerts.LowStockProductCount);
        Assert.Equal(1, alerts.OutOfStockProductCount);
        Assert.Equal(3, alerts.ProductsRequiringAttentionCount);
        Assert.Contains(alerts.LowStockProducts,
            product => product.ProductName == "Threshold Product" && product.AvailableQuantity == 5m);
        Assert.Contains(alerts.LowStockProducts,
            product => product.ProductName == "Below Minimum Product" && product.AvailableQuantity == 1m);
        var inactiveOut = Assert.Single(alerts.OutOfStockProducts);
        Assert.Equal("Inactive Empty Product", inactiveOut.ProductName);
        Assert.False(inactiveOut.IsActive);
        Assert.Equal(0m, inactiveOut.AvailableQuantity);
        Assert.Contains(alerts.LowStockProducts, product => product.ProductName == "Inactive Empty Product");
    }

    [Fact]
    public async Task Alerts_page_shows_empty_states_when_no_products_need_attention()
    {
        await using var factory = new SmartInventoryWebFactory();
        using var client = await CreateSignedInClientAsync(factory, AppRoleNames.Admin);

        var response = await client.GetAsync("/Workspace/Placeholder?section=Alerts", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var html = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.Contains("No low-stock alerts", html);
        Assert.Contains("No out-of-stock alerts", html);
        Assert.Contains("Products needing attention", html);
        Assert.Contains("<div class=\"metric-value\">0</div>", html);
    }

    [Theory]
    [InlineData(AppRoleNames.SuperAdmin)]
    [InlineData(AppRoleNames.Admin)]
    [InlineData(AppRoleNames.Staff)]
    public async Task Alerts_route_allows_existing_inventory_roles(string role)
    {
        await using var factory = new SmartInventoryWebFactory();
        using var client = await CreateSignedInClientAsync(factory, role);

        var response = await client.GetAsync("/Workspace/Placeholder?section=Alerts", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var html = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.Contains("Low Stock Alerts", html);
        Assert.Contains("Out of Stock Alerts", html);
        Assert.Contains("side-link active", html);
        Assert.DoesNotContain("Sales revenue", html);
        Assert.DoesNotContain("Purchase value", html);
    }

    private static Task SeedAlertProductsAsync(SmartInventoryWebFactory factory) =>
        factory.InScopeAsync(async (db, _) =>
        {
            var category = new Category { CategoryName = $"Alerts Category {Guid.NewGuid():N}" };
            db.Categories.Add(category);
            await db.SaveChangesAsync();

            var threshold = new Product
            {
                CategoryId = category.CategoryId,
                ProductName = "Threshold Product",
                MinimumStock = 5m
            };
            var below = new Product
            {
                CategoryId = category.CategoryId,
                ProductName = "Below Minimum Product",
                MinimumStock = 5m
            };
            var inactiveEmpty = new Product
            {
                CategoryId = category.CategoryId,
                ProductName = "Inactive Empty Product",
                MinimumStock = 0m,
                IsActive = false
            };
            var healthy = new Product
            {
                CategoryId = category.CategoryId,
                ProductName = "Healthy Product",
                MinimumStock = 3m
            };
            db.Products.AddRange(threshold, below, inactiveEmpty, healthy);
            await db.SaveChangesAsync();

            db.StockBatches.AddRange(
                new StockBatch { ProductId = threshold.ProductId, BatchNumber = "ALERT-THRESHOLD", QuantityAvailable = 5m },
                new StockBatch { ProductId = below.ProductId, BatchNumber = "ALERT-BELOW", QuantityAvailable = 1m },
                new StockBatch { ProductId = healthy.ProductId, BatchNumber = "ALERT-HEALTHY", QuantityAvailable = 7m });
            await db.SaveChangesAsync();
            return true;
        });

    private static async Task<ApplicationUser> CreateUserAsync(IServiceProvider services, string role)
    {
        var userManager = services.GetRequiredService<UserManager<ApplicationUser>>();
        var email = $"alerts-{Guid.NewGuid():N}@example.test";
        var user = new ApplicationUser
        {
            UserName = email,
            Email = email,
            FullName = "Alerts Test User",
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
