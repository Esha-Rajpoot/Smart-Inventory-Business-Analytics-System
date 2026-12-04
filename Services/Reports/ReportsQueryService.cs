using Microsoft.EntityFrameworkCore;
using smart_inventory.Data;
using smart_inventory.Services.Inventory;
using smart_inventory.ViewModels.Reports;

namespace smart_inventory.Services.Reports;

public sealed class ReportsQueryService(ApplicationDbContext db, InventoryQueryService inventoryQuery)
{
    public async Task<ReportsViewModel> GetReportsAsync(
        DateOnly? salesFromDate,
        DateOnly? salesToDate,
        DateOnly? purchaseFromDate,
        DateOnly? purchaseToDate,
        CancellationToken cancellationToken = default)
    {
        var salesError = GetDateRangeError(salesFromDate, salesToDate);
        var purchaseError = GetDateRangeError(purchaseFromDate, purchaseToDate);

        var salesQuery = db.Sales.AsNoTracking()
            .Where(sale => sale.Status == "Recorded");
        var purchaseQuery = db.Purchases.AsNoTracking()
            .Where(purchase => purchase.Status == "Recorded");

        if (salesError is null)
        {
            if (salesFromDate.HasValue)
            {
                var start = new DateTimeOffset(salesFromDate.Value.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
                salesQuery = salesQuery.Where(sale => sale.SaleDate >= start);
            }

            if (salesToDate.HasValue)
            {
                var endExclusive = new DateTimeOffset(salesToDate.Value.AddDays(1).ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
                salesQuery = salesQuery.Where(sale => sale.SaleDate < endExclusive);
            }
        }
        else
        {
            salesQuery = salesQuery.Where(_ => false);
        }

        if (purchaseError is null)
        {
            if (purchaseFromDate.HasValue)
            {
                var start = new DateTimeOffset(purchaseFromDate.Value.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
                purchaseQuery = purchaseQuery.Where(purchase => purchase.PurchaseDate >= start);
            }

            if (purchaseToDate.HasValue)
            {
                var endExclusive = new DateTimeOffset(purchaseToDate.Value.AddDays(1).ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
                purchaseQuery = purchaseQuery.Where(purchase => purchase.PurchaseDate < endExclusive);
            }
        }
        else
        {
            purchaseQuery = purchaseQuery.Where(_ => false);
        }

        var salesSummary = await salesQuery
            .GroupBy(_ => 1)
            .Select(group => new
            {
                Count = group.Count(),
                Total = group.Sum(sale => sale.TotalAmount)
            })
            .SingleOrDefaultAsync(cancellationToken);

        var purchaseSummary = await purchaseQuery
            .GroupBy(_ => 1)
            .Select(group => new
            {
                Count = group.Count(),
                Total = group.Sum(purchase => purchase.TotalAmount)
            })
            .SingleOrDefaultAsync(cancellationToken);

        var sales = salesError is null
            ? await salesQuery
                .OrderByDescending(sale => sale.SaleDate)
                .ThenByDescending(sale => sale.SaleId)
                .Select(sale => new ReportSaleRowViewModel
                {
                    SaleId = sale.SaleId,
                    SaleDate = sale.SaleDate,
                    RecordedBy = sale.User.FullName,
                    TotalAmount = sale.TotalAmount
                })
                .ToListAsync(cancellationToken)
            : [];

        var purchases = purchaseError is null
            ? await purchaseQuery
                .OrderByDescending(purchase => purchase.PurchaseDate)
                .ThenByDescending(purchase => purchase.PurchaseId)
                .Select(purchase => new ReportPurchaseRowViewModel
                {
                    PurchaseId = purchase.PurchaseId,
                    PurchaseDate = purchase.PurchaseDate,
                    SupplierName = purchase.Supplier.Name,
                    TotalAmount = purchase.TotalAmount
                })
                .ToListAsync(cancellationToken)
            : [];

        var inventory = await inventoryQuery.GetInventoryAsync(null, null, cancellationToken);
        var inventoryRows = inventory.Products.Select(product => new ReportInventoryRowViewModel
        {
            ProductName = product.ProductName,
            CategoryName = product.CategoryName,
            IsActive = product.IsActive,
            AvailableQuantity = product.AvailableQuantity,
            MinimumStock = product.MinimumStock,
            StockStatus = product.AvailableQuantity <= 0m
                ? "Out of Stock"
                : product.AvailableQuantity <= product.MinimumStock
                    ? "Low Stock"
                    : "In Stock"
        }).ToList();

        return new ReportsViewModel
        {
            SalesFromDate = salesFromDate,
            SalesToDate = salesToDate,
            PurchaseFromDate = purchaseFromDate,
            PurchaseToDate = purchaseToDate,
            IsSalesDateRangeValid = salesError is null,
            IsPurchaseDateRangeValid = purchaseError is null,
            SalesDateRangeError = salesError,
            PurchaseDateRangeError = purchaseError,
            TotalSalesCount = salesSummary?.Count ?? 0,
            TotalSalesRevenue = salesSummary?.Total ?? 0m,
            TotalPurchaseCount = purchaseSummary?.Count ?? 0,
            TotalPurchaseValue = purchaseSummary?.Total ?? 0m,
            Sales = sales,
            Purchases = purchases,
            Inventory = inventoryRows
        };
    }

    private static string? GetDateRangeError(DateOnly? fromDate, DateOnly? toDate) =>
        fromDate.HasValue && toDate.HasValue && fromDate.Value > toDate.Value
            ? "The start date must be on or before the end date."
            : null;
}
