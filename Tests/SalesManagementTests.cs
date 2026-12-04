using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using smart_inventory.Configuration;
using smart_inventory.Models.Entities;
using smart_inventory.Models.Identity;
using smart_inventory.Services.Sales;
using smart_inventory.ViewModels.Sales;
using Xunit;

namespace SmartInventory.Authentication.Tests;

public sealed class SalesManagementTests
{
    private const string TestPassword = "Sales-Test-Pass1!";

    [Fact]
    public async Task Sale_records_lines_deducts_only_the_selected_batches_and_audits()
    {
        await using var factory = new SmartInventoryWebFactory();
        var seeded = await SeedSalesAsync(factory, AppRoleNames.Staff);
        var model = CreateSale(
            Line(seeded.Product.ProductId, seeded.Batch.BatchId, 3m, 750m),
            Line(seeded.SecondProduct.ProductId, seeded.SecondBatch.BatchId, 2m, 125m));

        var result = await SalesAsync(factory, (service, _) => service.CreateAsync(model, seeded.User.Id));

        Assert.Equal(SaleSaveStatus.Success, result.Status);
        Assert.NotNull(result.SaleId);
        var saved = await factory.InScopeAsync(async (db, _) => new
        {
            Sale = await db.Sales.SingleAsync(),
            Details = await db.SaleDetails.OrderBy(detail => detail.SaleDetailId).ToListAsync(),
            Batches = await db.StockBatches.OrderBy(batch => batch.BatchId).ToListAsync(),
            Audit = await db.AuditLogs.SingleAsync(log => log.EntityName == "Sale"),
            PurchaseDetail = await db.PurchaseDetails.SingleAsync()
        });

        Assert.Equal(2500m, saved.Sale.TotalAmount);
        Assert.Equal("Recorded", saved.Sale.Status);
        Assert.Equal(seeded.User.Id, saved.Sale.UserId);
        Assert.Equal(2, saved.Details.Count);
        Assert.Equal(seeded.Batch.BatchId, saved.Details[0].BatchId);
        Assert.Equal(3m, saved.Details[0].Quantity);
        Assert.Equal(750m, saved.Details[0].UnitSalePrice);
        Assert.Equal(seeded.SecondBatch.BatchId, saved.Details[1].BatchId);
        Assert.Equal(7m, saved.Batches.Single(batch => batch.BatchId == seeded.Batch.BatchId).QuantityAvailable);
        Assert.Equal(2m, saved.Batches.Single(batch => batch.BatchId == seeded.SecondBatch.BatchId).QuantityAvailable);
        Assert.Equal(10m, saved.PurchaseDetail.Quantity);
        Assert.Equal("Sale", saved.Audit.EntityName);
        Assert.Equal("Created", saved.Audit.Action);
        Assert.Equal(seeded.User.Id, saved.Audit.UserId);
        Assert.Equal(result.SaleId.ToString(), saved.Audit.RecordId);

        var details = await SalesAsync(factory, (service, _) => service.GetSaleDetailsAsync(result.SaleId!.Value));
        Assert.NotNull(details);
        Assert.Equal(2, details.Lines.Count);
        Assert.Equal("Wireless Mouse", details.Lines[0].ProductName);
        Assert.Equal("BATCH-1", details.Lines[0].BatchNumber);
        Assert.Equal(2250m, details.Lines[0].LineTotal);
    }

    [Fact]
    public async Task Sale_combines_repeated_batch_quantities_before_deduction()
    {
        await using var factory = new SmartInventoryWebFactory();
        var seeded = await SeedSalesAsync(factory, AppRoleNames.Admin);
        var model = CreateSale(
            Line(seeded.Product.ProductId, seeded.Batch.BatchId, 3m, 700m),
            Line(seeded.Product.ProductId, seeded.Batch.BatchId, 2m, 800m));

        var result = await SalesAsync(factory, (service, _) => service.CreateAsync(model, seeded.User.Id));

        Assert.Equal(SaleSaveStatus.Success, result.Status);
        Assert.Equal(5m, await factory.InScopeAsync((db, _) => db.StockBatches
            .Where(batch => batch.BatchId == seeded.Batch.BatchId)
            .Select(batch => batch.QuantityAvailable)
            .SingleAsync()));
        Assert.Equal(2, await factory.InScopeAsync((db, _) => db.SaleDetails.CountAsync()));
    }

    [Fact]
    public async Task Sale_rejects_combined_repeated_batch_quantity_that_exceeds_stock_without_writes()
    {
        await using var factory = new SmartInventoryWebFactory();
        var seeded = await SeedSalesAsync(factory, AppRoleNames.Admin);
        var model = CreateSale(
            Line(seeded.Product.ProductId, seeded.Batch.BatchId, 6m, 700m),
            Line(seeded.Product.ProductId, seeded.Batch.BatchId, 5m, 800m));

        var result = await SalesAsync(factory, (service, _) => service.CreateAsync(model, seeded.User.Id));

        Assert.Equal(SaleSaveStatus.InsufficientStock, result.Status);
        Assert.Equal(10m, await QuantityAsync(factory, seeded.Batch.BatchId));
        Assert.Equal(0, await factory.InScopeAsync((db, _) => db.Sales.CountAsync()));
        Assert.Equal(0, await factory.InScopeAsync((db, _) => db.SaleDetails.CountAsync()));
        Assert.Equal(0, await factory.InScopeAsync((db, _) => db.AuditLogs.CountAsync(log => log.EntityName == "Sale")));
    }

    [Fact]
    public async Task Sale_rejects_insufficient_stock_without_negative_quantity()
    {
        await using var factory = new SmartInventoryWebFactory();
        var seeded = await SeedSalesAsync(factory, AppRoleNames.Admin);

        var result = await SalesAsync(factory, (service, _) => service.CreateAsync(
            CreateSale(Line(seeded.Product.ProductId, seeded.Batch.BatchId, 10.001m, 500m)), seeded.User.Id));

        Assert.Equal(SaleSaveStatus.InsufficientStock, result.Status);
        Assert.Equal(10m, await QuantityAsync(factory, seeded.Batch.BatchId));
        Assert.Equal(0, await factory.InScopeAsync((db, _) => db.Sales.CountAsync()));
    }

    [Fact]
    public async Task Sale_validation_and_transaction_prechecks_leave_every_batch_unchanged_on_invalid_later_line()
    {
        await using var factory = new SmartInventoryWebFactory();
        var seeded = await SeedSalesAsync(factory, AppRoleNames.Admin);
        var invalidLines = new[]
        {
            Line(seeded.Product.ProductId, seeded.Batch.BatchId, 0m, 100m),
            Line(seeded.Product.ProductId, seeded.Batch.BatchId, -1m, 100m),
            Line(seeded.Product.ProductId, seeded.Batch.BatchId, 1m, 0m),
            Line(seeded.Product.ProductId, seeded.Batch.BatchId, 1m, -1m),
            Line(seeded.Product.ProductId, seeded.Batch.BatchId, 1m, 1.239m)
        };

        foreach (var invalidLine in invalidLines)
        {
            var result = await SalesAsync(factory, (service, _) => service.CreateAsync(
                CreateSale(invalidLine), seeded.User.Id));
            Assert.Equal(SaleSaveStatus.InvalidLines, result.Status);
        }

        var wrongBatchProduct = await SalesAsync(factory, (service, _) => service.CreateAsync(
            CreateSale(
                Line(seeded.Product.ProductId, seeded.Batch.BatchId, 2m, 500m),
                Line(seeded.SecondProduct.ProductId, seeded.Batch.BatchId, 1m, 500m)),
            seeded.User.Id));
        Assert.Equal(SaleSaveStatus.ProductUnavailable, wrongBatchProduct.Status);
        Assert.Equal(10m, await QuantityAsync(factory, seeded.Batch.BatchId));
        Assert.Equal(4m, await QuantityAsync(factory, seeded.SecondBatch.BatchId));
        Assert.Equal(0, await factory.InScopeAsync((db, _) => db.Sales.CountAsync()));
        Assert.Equal(0, await factory.InScopeAsync((db, _) => db.SaleDetails.CountAsync()));
    }

    [Fact]
    public async Task Sales_list_supports_search_and_date_filtering()
    {
        await using var factory = new SmartInventoryWebFactory();
        var seeded = await SeedSalesAsync(factory, AppRoleNames.Admin);
        var model = CreateSale(Line(seeded.Product.ProductId, seeded.Batch.BatchId, 1m, 650m));
        model.SaleDate = new DateTimeOffset(2026, 12, 4, 8, 0, 0, TimeSpan.Zero);
        var created = await SalesAsync(factory, (service, _) => service.CreateAsync(model, seeded.User.Id));
        Assert.Equal(SaleSaveStatus.Success, created.Status);

        var found = await SalesAsync(factory, (service, _) => service.GetSalesAsync(
            $"{created.SaleId}", new DateOnly(2026, 12, 4), new DateOnly(2026, 12, 4)));
        Assert.Equal(created.SaleId, Assert.Single(found.Sales).SaleId);

        var excluded = await SalesAsync(factory, (service, _) => service.GetSalesAsync(
            null, new DateOnly(2026, 12, 5), null));
        Assert.Empty(excluded.Sales);
    }

    [Theory]
    [InlineData(AppRoleNames.SuperAdmin)]
    [InlineData(AppRoleNames.Admin)]
    [InlineData(AppRoleNames.Staff)]
    public async Task Sales_routes_allow_all_existing_roles(string role)
    {
        await using var factory = new SmartInventoryWebFactory();
        using var client = await CreateSignedInClientAsync(factory, role);

        Assert.Equal(HttpStatusCode.OK,
            (await client.GetAsync("/Sales", TestContext.Current.CancellationToken)).StatusCode);
        Assert.Equal(HttpStatusCode.OK,
            (await client.GetAsync("/Sales/Create", TestContext.Current.CancellationToken)).StatusCode);
    }

    private static SaleCreateViewModel CreateSale(params SaleLineFormViewModel[] lines) => new()
    {
        SaleDate = DateTimeOffset.UtcNow,
        Lines = lines.ToList()
    };

    private static SaleLineFormViewModel Line(int productId, int batchId, decimal quantity, decimal unitPrice) => new()
    {
        ProductId = productId,
        BatchId = batchId,
        Quantity = quantity,
        UnitSalePrice = unitPrice
    };

    private static Task<T> SalesAsync<T>(
        SmartInventoryWebFactory factory,
        Func<SalesManagementService, IServiceProvider, Task<T>> operation) =>
        factory.InScopeAsync((_, services) => operation(services.GetRequiredService<SalesManagementService>(), services));

    private static Task<decimal> QuantityAsync(SmartInventoryWebFactory factory, int batchId) =>
        factory.InScopeAsync((db, _) => db.StockBatches
            .Where(batch => batch.BatchId == batchId)
            .Select(batch => batch.QuantityAvailable)
            .SingleAsync());

    private static Task<SeededSalesData> SeedSalesAsync(SmartInventoryWebFactory factory, string role) =>
        factory.InScopeAsync(async (db, services) =>
        {
            var userManager = services.GetRequiredService<UserManager<ApplicationUser>>();
            var email = $"sale-{Guid.NewGuid():N}@example.test";
            var user = new ApplicationUser
            {
                UserName = email,
                Email = email,
                FullName = "Sales Test User",
                EmailConfirmed = true,
                IsActive = true,
                ApprovalStatus = StaffApprovalStatus.Approved
            };
            var created = await userManager.CreateAsync(user, TestPassword);
            Assert.True(created.Succeeded, string.Join("; ", created.Errors.Select(error => error.Description)));
            var assigned = await userManager.AddToRoleAsync(user, role);
            Assert.True(assigned.Succeeded, string.Join("; ", assigned.Errors.Select(error => error.Description)));

            var category = new Category { CategoryName = $"Sales Category {Guid.NewGuid():N}" };
            var supplier = new Supplier { Name = $"Sales Supplier {Guid.NewGuid():N}" };
            db.Categories.Add(category);
            db.Suppliers.Add(supplier);
            await db.SaveChangesAsync();

            var product = new Product { CategoryId = category.CategoryId, ProductName = "Wireless Mouse", MinimumStock = 5m };
            var secondProduct = new Product { CategoryId = category.CategoryId, ProductName = "Keyboard" };
            var inactiveProduct = new Product { CategoryId = category.CategoryId, ProductName = "Inactive Item", IsActive = false };
            db.Products.AddRange(product, secondProduct, inactiveProduct);
            await db.SaveChangesAsync();

            var batch = new StockBatch
            {
                ProductId = product.ProductId,
                BatchNumber = "BATCH-1",
                QuantityAvailable = 10m,
                UnitPurchaseCost = 500m
            };
            var secondBatch = new StockBatch
            {
                ProductId = secondProduct.ProductId,
                BatchNumber = "KEY-1",
                QuantityAvailable = 4m,
                UnitPurchaseCost = 300m
            };
            db.StockBatches.AddRange(batch, secondBatch,
                new StockBatch { ProductId = inactiveProduct.ProductId, BatchNumber = "OFF-1", QuantityAvailable = 9m });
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
                BatchId = batch.BatchId,
                Quantity = 10m,
                UnitCost = 500m
            });
            await db.SaveChangesAsync();

            return new SeededSalesData(user, product, batch, secondProduct, secondBatch);
        });

    private static async Task<HttpClient> CreateSignedInClientAsync(SmartInventoryWebFactory factory, string role)
    {
        var user = await factory.InScopeAsync(async (_, services) =>
        {
            var userManager = services.GetRequiredService<UserManager<ApplicationUser>>();
            var email = $"sales-route-{Guid.NewGuid():N}@example.test";
            var account = new ApplicationUser
            {
                UserName = email,
                Email = email,
                FullName = "Sales Route User",
                EmailConfirmed = true,
                IsActive = true,
                ApprovalStatus = StaffApprovalStatus.Approved
            };
            var create = await userManager.CreateAsync(account, TestPassword);
            Assert.True(create.Succeeded, string.Join("; ", create.Errors.Select(error => error.Description)));
            var addRole = await userManager.AddToRoleAsync(account, role);
            Assert.True(addRole.Succeeded, string.Join("; ", addRole.Errors.Select(error => error.Description)));
            return account;
        });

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

    private sealed record SeededSalesData(
        ApplicationUser User,
        Product Product,
        StockBatch Batch,
        Product SecondProduct,
        StockBatch SecondBatch);
}
