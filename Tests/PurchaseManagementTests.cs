using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using smart_inventory.Configuration;
using smart_inventory.Models.Entities;
using smart_inventory.Models.Identity;
using smart_inventory.Services.Purchases;
using smart_inventory.ViewModels.Purchases;
using Xunit;

namespace SmartInventory.Authentication.Tests;

public sealed class PurchaseManagementTests
{
    private const string TestPassword = "Purchase-Test-Pass1!";

    [Fact]
    public async Task Purchase_creation_receives_new_batches_calculates_total_and_audits_once()
    {
        await using var factory = new SmartInventoryWebFactory();
        var seeded = await SeedAsync(factory, AppRoleNames.Admin);
        var requestKey = Guid.NewGuid();
        var model = CreateModel(seeded.Supplier.SupplierId, requestKey,
            Line(seeded.Product.ProductId, 3.333m, 2.45m, "PUR-100-A", new DateOnly(2027, 6, 30)),
            Line(seeded.SecondProduct.ProductId, 1.25m, 10m, "PUR-100-B"));

        var created = await PurchaseAsync(factory, (service, _) => service.CreateAsync(model, seeded.User.Id));
        Assert.Equal(PurchaseSaveStatus.Success, created.Status);
        Assert.NotNull(created.PurchaseId);

        var saved = await factory.InScopeAsync(async (db, _) => new
        {
            Purchase = await db.Purchases.SingleAsync(),
            Details = await db.PurchaseDetails.OrderBy(item => item.PurchaseDetailId).ToListAsync(),
            Batches = await db.StockBatches.OrderBy(item => item.BatchId).ToListAsync(),
            Audit = await db.AuditLogs.SingleAsync(log => log.EntityName == "Purchase")
        });
        Assert.Equal(20.67m, saved.Purchase.TotalAmount); // 3.333 x 2.45 + 1.25 x 10, rounded to cents.
        Assert.Equal(requestKey, saved.Purchase.SubmissionKey);
        Assert.Equal("Recorded", saved.Purchase.Status);
        Assert.Equal(2, saved.Details.Count);
        Assert.Equal(2, saved.Batches.Count);
        Assert.Equal(seeded.Product.ProductId, saved.Batches[0].ProductId);
        Assert.Equal(3.333m, saved.Batches[0].QuantityAvailable);
        Assert.Equal(2.45m, saved.Batches[0].UnitPurchaseCost);
        Assert.Equal(new DateOnly(2027, 6, 30), saved.Batches[0].ExpiryDate);
        Assert.Equal(1.25m, saved.Batches[1].QuantityAvailable);
        Assert.Equal(10m, saved.Batches[1].UnitPurchaseCost);
        Assert.All(saved.Details, detail => Assert.Equal(detail.UnitCost,
            saved.Batches.Single(batch => batch.BatchId == detail.BatchId).UnitPurchaseCost));
        Assert.Equal(seeded.User.Id, saved.Audit.UserId);
        Assert.Equal(saved.Purchase.PurchaseId.ToString(), saved.Audit.RecordId);
        Assert.Equal("Created", saved.Audit.Action);
        Assert.Contains("20.67", saved.Audit.NewValues);
        Assert.True(saved.Audit.ChangedAt > DateTimeOffset.UtcNow.AddMinutes(-1));

        var replay = await PurchaseAsync(factory, (service, _) => service.CreateAsync(model, seeded.User.Id));
        Assert.Equal(PurchaseSaveStatus.DuplicateSubmission, replay.Status);
        Assert.Equal(created.PurchaseId, replay.PurchaseId);
        Assert.Equal(1, await factory.InScopeAsync((db, _) => db.Purchases.CountAsync()));
        Assert.Equal(2, await factory.InScopeAsync((db, _) => db.StockBatches.CountAsync()));
        Assert.Equal(1, await factory.InScopeAsync((db, _) => db.AuditLogs.CountAsync(log => log.EntityName == "Purchase")));
    }

    [Fact]
    public async Task Purchase_details_preserve_deactivated_supplier_and_product_history()
    {
        await using var factory = new SmartInventoryWebFactory();
        var seeded = await SeedAsync(factory, AppRoleNames.SuperAdmin);
        var model = CreateModel(seeded.Supplier.SupplierId, Guid.NewGuid(),
            Line(seeded.Product.ProductId, 2m, 4.25m, "HIST-01"));
        var created = await PurchaseAsync(factory, (service, _) => service.CreateAsync(model, seeded.User.Id));
        Assert.NotNull(created.PurchaseId);

        await factory.InScopeAsync(async (db, _) =>
        {
            (await db.Suppliers.SingleAsync(item => item.SupplierId == seeded.Supplier.SupplierId)).IsActive = false;
            (await db.Products.SingleAsync(item => item.ProductId == seeded.Product.ProductId)).IsActive = false;
            await db.SaveChangesAsync();
            return true;
        });

        var details = await PurchaseAsync(factory, (service, _) => service.GetPurchaseDetailsAsync(created.PurchaseId!.Value));
        Assert.NotNull(details);
        Assert.Equal(seeded.Supplier.Name, details.SupplierName);
        Assert.Equal(seeded.Product.ProductName, Assert.Single(details.Lines).ProductName);
        Assert.Equal("HIST-01", details.Lines[0].BatchNumber);
    }

    [Fact]
    public async Task Purchase_rejects_inactive_supplier_inactive_product_and_invalid_lines_without_writes()
    {
        await using var factory = new SmartInventoryWebFactory();
        var seeded = await SeedAsync(factory, AppRoleNames.Admin);

        var inactiveSupplierModel = CreateModel(seeded.InactiveSupplier.SupplierId, Guid.NewGuid(),
            Line(seeded.Product.ProductId, 1m, 1m, "FAIL-1"));
        Assert.Equal(PurchaseSaveStatus.SupplierUnavailable,
            (await PurchaseAsync(factory, (service, _) => service.CreateAsync(inactiveSupplierModel, seeded.User.Id))).Status);

        var inactiveProductModel = CreateModel(seeded.Supplier.SupplierId, Guid.NewGuid(),
            Line(seeded.InactiveProduct.ProductId, 1m, 1m, "FAIL-2"));
        Assert.Equal(PurchaseSaveStatus.ProductUnavailable,
            (await PurchaseAsync(factory, (service, _) => service.CreateAsync(inactiveProductModel, seeded.User.Id))).Status);

        foreach (var invalidLine in new[]
        {
            Line(seeded.Product.ProductId, 0m, 1m, "FAIL-3"),
            Line(seeded.Product.ProductId, -1m, 1m, "FAIL-4"),
            Line(seeded.Product.ProductId, 1m, -0.01m, "FAIL-5"),
            Line(seeded.Product.ProductId, 1m, 1.239m, "FAIL-7"),
            Line(seeded.Product.ProductId, 999999999999999.999m, 9999999999999999.99m, "FAIL-8"),
            Line(seeded.Product.ProductId, 1m, 1m, " ")
        })
        {
            var model = CreateModel(seeded.Supplier.SupplierId, Guid.NewGuid(), invalidLine);
            Assert.Equal(PurchaseSaveStatus.InvalidLines,
                (await PurchaseAsync(factory, (service, _) => service.CreateAsync(model, seeded.User.Id))).Status);
        }

        Assert.Equal(PurchaseSaveStatus.InvalidLines,
            (await PurchaseAsync(factory, (service, _) => service.CreateAsync(
                CreateModel(seeded.Supplier.SupplierId, Guid.NewGuid()), seeded.User.Id))).Status);
        Assert.Equal(PurchaseSaveStatus.InvalidLines,
            (await PurchaseAsync(factory, (service, _) => service.CreateAsync(
                CreateModel(seeded.Supplier.SupplierId, Guid.Empty, Line(seeded.Product.ProductId, 1m, 1m, "FAIL-6")), seeded.User.Id))).Status);

        var counts = await factory.InScopeAsync(async (db, _) => (
            Purchases: await db.Purchases.CountAsync(),
            Details: await db.PurchaseDetails.CountAsync(),
            Batches: await db.StockBatches.CountAsync(),
            Audits: await db.AuditLogs.CountAsync(log => log.EntityName == "Purchase")));
        Assert.Equal((0, 0, 0, 0), counts);
    }

    [Fact]
    public async Task Purchase_rejects_duplicate_product_batch_pairs_within_request_or_existing_inventory()
    {
        await using var factory = new SmartInventoryWebFactory();
        var seeded = await SeedAsync(factory, AppRoleNames.Admin);
        var repeatedLines = CreateModel(seeded.Supplier.SupplierId, Guid.NewGuid(),
            Line(seeded.Product.ProductId, 1m, 1m, "DUP-01"),
            Line(seeded.Product.ProductId, 2m, 1m, "dup-01"));
        Assert.Equal(PurchaseSaveStatus.InvalidLines,
            (await PurchaseAsync(factory, (service, _) => service.CreateAsync(repeatedLines, seeded.User.Id))).Status);

        var model = CreateModel(seeded.Supplier.SupplierId, Guid.NewGuid(),
            Line(seeded.Product.ProductId, 1m, 1m, "EXISTING-BATCH"));
        Assert.True((await PurchaseAsync(factory, (service, _) => service.CreateAsync(model, seeded.User.Id))).Succeeded);
        var repeatBatchModel = CreateModel(seeded.Supplier.SupplierId, Guid.NewGuid(),
            Line(seeded.Product.ProductId, 1m, 1m, " existing-batch "));
        Assert.Equal(PurchaseSaveStatus.InvalidLines,
            (await PurchaseAsync(factory, (service, _) => service.CreateAsync(repeatBatchModel, seeded.User.Id))).Status);
        Assert.Equal(1, await factory.InScopeAsync((db, _) => db.Purchases.CountAsync()));
    }

    [Theory]
    [InlineData(AppRoleNames.SuperAdmin, true)]
    [InlineData(AppRoleNames.Admin, true)]
    [InlineData(AppRoleNames.Staff, false)]
    public async Task Purchase_routes_follow_existing_manage_purchases_policy(string role, bool canManage)
    {
        await using var factory = new SmartInventoryWebFactory();
        using var client = await CreateSignedInClientAsync(factory, role);
        var listResponse = await client.GetAsync("/Purchases");
        var createResponse = await client.GetAsync("/Purchases/Create");

        if (canManage)
        {
            Assert.Equal(HttpStatusCode.OK, listResponse.StatusCode);
            Assert.Equal(HttpStatusCode.OK, createResponse.StatusCode);
        }
        else
        {
            Assert.Equal(HttpStatusCode.Redirect, listResponse.StatusCode);
            Assert.Contains("AccessDenied", listResponse.Headers.Location?.ToString());
            Assert.Equal(HttpStatusCode.Redirect, createResponse.StatusCode);
            Assert.Contains("AccessDenied", createResponse.Headers.Location?.ToString());
        }
    }

    private static PurchaseCreateViewModel CreateModel(int supplierId, Guid submissionKey, params PurchaseLineFormViewModel[] lines) => new()
    {
        SupplierId = supplierId,
        SubmissionKey = submissionKey,
        PurchaseDate = DateTimeOffset.UtcNow,
        Lines = lines.ToList()
    };

    private static PurchaseLineFormViewModel Line(int productId, decimal quantity, decimal unitCost, string batchNumber, DateOnly? expiryDate = null) => new()
    {
        ProductId = productId,
        Quantity = quantity,
        UnitCost = unitCost,
        BatchNumber = batchNumber,
        ExpiryDate = expiryDate
    };

    private static Task<T> PurchaseAsync<T>(
        SmartInventoryWebFactory factory,
        Func<PurchaseManagementService, IServiceProvider, Task<T>> operation) =>
        factory.InScopeAsync((_, services) => operation(services.GetRequiredService<PurchaseManagementService>(), services));

    private static Task<SeededPurchaseData> SeedAsync(SmartInventoryWebFactory factory, string role) =>
        factory.InScopeAsync(async (db, services) =>
        {
            var userManager = services.GetRequiredService<UserManager<ApplicationUser>>();
            var email = $"purchase-{Guid.NewGuid():N}@example.test";
            var user = new ApplicationUser
            {
                UserName = email,
                Email = email,
                FullName = "Purchase Tester",
                EmailConfirmed = true,
                IsActive = true,
                ApprovalStatus = StaffApprovalStatus.Approved
            };
            var created = await userManager.CreateAsync(user, TestPassword);
            Assert.True(created.Succeeded, string.Join("; ", created.Errors.Select(error => error.Description)));
            var assigned = await userManager.AddToRoleAsync(user, role);
            Assert.True(assigned.Succeeded, string.Join("; ", assigned.Errors.Select(error => error.Description)));

            var category = new Category { CategoryName = $"Purchase Category {Guid.NewGuid():N}" };
            var supplier = new Supplier { Name = $"Purchase Supplier {Guid.NewGuid():N}" };
            var inactiveSupplier = new Supplier { Name = $"Inactive Supplier {Guid.NewGuid():N}", IsActive = false };
            db.Categories.Add(category);
            db.Suppliers.AddRange(supplier, inactiveSupplier);
            await db.SaveChangesAsync();

            var product = new Product { CategoryId = category.CategoryId, ProductName = $"Purchase Product {Guid.NewGuid():N}" };
            var secondProduct = new Product { CategoryId = category.CategoryId, ProductName = $"Second Product {Guid.NewGuid():N}" };
            var inactiveProduct = new Product { CategoryId = category.CategoryId, ProductName = $"Inactive Product {Guid.NewGuid():N}", IsActive = false };
            db.Products.AddRange(product, secondProduct, inactiveProduct);
            await db.SaveChangesAsync();
            return new SeededPurchaseData(user, supplier, inactiveSupplier, product, secondProduct, inactiveProduct);
        });

    private static async Task<HttpClient> CreateSignedInClientAsync(SmartInventoryWebFactory factory, string role)
    {
        var seeded = await SeedAsync(factory, role);
        var client = factory.CreateHttpsClient();
        var page = await client.GetStringAsync("/Account/Login");
        var token = Regex.Match(page,
            "<input[^>]*name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"", RegexOptions.IgnoreCase)
            .Groups[1].Value;
        Assert.False(string.IsNullOrWhiteSpace(token));
        var response = await client.PostAsync("/Account/Login", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["Email"] = seeded.User.Email!,
            ["Password"] = TestPassword,
            ["RememberMe"] = "false",
            ["__RequestVerificationToken"] = WebUtility.HtmlDecode(token)
        }));
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        return client;
    }

    private sealed record SeededPurchaseData(
        ApplicationUser User,
        Supplier Supplier,
        Supplier InactiveSupplier,
        Product Product,
        Product SecondProduct,
        Product InactiveProduct);
}
