using Microsoft.EntityFrameworkCore;
using smart_inventory.Data;
using smart_inventory.ViewModels.Analytics;
using smart_inventory.ViewModels.Dashboard;

namespace smart_inventory.Services.Dashboard;

public sealed class DashboardQueryService(ApplicationDbContext db)
{
    private const int RecentTransactionCount = 5;
    private const int DashboardProductCount = 8;
    private const int LowStockListCount = 6;
    private const int SalesChartDays = 7;

    public async Task<DashboardViewModel> GetOperationalDashboardAsync(CancellationToken cancellationToken = default)
    {
        var stockRows = ProductStockRows();
        var activeProductCount = await db.Products.AsNoTracking()
            .CountAsync(product => product.IsActive, cancellationToken);
        var activeSupplierCount = await db.Suppliers.AsNoTracking()
            .CountAsync(supplier => supplier.IsActive, cancellationToken);
        var productsWithStockCount = await stockRows
            .CountAsync(product => product.AvailableQuantity > 0, cancellationToken);
        var lowStockProductCount = await stockRows
            .CountAsync(product => product.IsLowStock, cancellationToken);

        var lowStockProducts = await stockRows
            .Where(product => product.IsLowStock)
            .OrderByDescending(product => product.IsActive)
            .ThenBy(product => product.AvailableQuantity)
            .ThenBy(product => product.ProductName)
            .Take(LowStockListCount)
            .ToListAsync(cancellationToken);

        var inventoryOverview = await stockRows
            .OrderByDescending(product => product.IsLowStock)
            .ThenBy(product => product.AvailableQuantity)
            .ThenBy(product => product.ProductName)
            .Take(DashboardProductCount)
            .ToListAsync(cancellationToken);

        return new DashboardViewModel
        {
            ActiveProductCount = activeProductCount,
            ActiveSupplierCount = activeSupplierCount,
            ProductsWithStockCount = productsWithStockCount,
            LowStockProductCount = lowStockProductCount,
            InventoryOverview = inventoryOverview,
            LowStockProducts = lowStockProducts
        };
    }

    public async Task<DashboardFinancialViewModel> GetFinancialAnalyticsAsync(CancellationToken cancellationToken = default)
    {
        var purchases = await db.Purchases.AsNoTracking()
            .Where(purchase => purchase.Status == "Recorded")
            .GroupBy(_ => 1)
            .Select(group => new
            {
                Count = group.Count(),
                Value = group.Sum(purchase => purchase.TotalAmount)
            })
            .SingleOrDefaultAsync(cancellationToken);

        var sales = await db.Sales.AsNoTracking()
            .Where(sale => sale.Status == "Recorded")
            .GroupBy(_ => 1)
            .Select(group => new
            {
                Count = group.Count(),
                Value = group.Sum(sale => sale.TotalAmount)
            })
            .SingleOrDefaultAsync(cancellationToken);

        var recentSales = await db.Sales.AsNoTracking()
            .Where(sale => sale.Status == "Recorded")
            .OrderByDescending(sale => sale.SaleDate)
            .ThenByDescending(sale => sale.SaleId)
            .Take(RecentTransactionCount)
            .Select(sale => new DashboardRecentSaleViewModel
            {
                SaleId = sale.SaleId,
                SaleDate = sale.SaleDate,
                RecordedBy = sale.User.FullName,
                TotalAmount = sale.TotalAmount
            })
            .ToListAsync(cancellationToken);

        var recentPurchases = await db.Purchases.AsNoTracking()
            .Where(purchase => purchase.Status == "Recorded")
            .OrderByDescending(purchase => purchase.PurchaseDate)
            .ThenByDescending(purchase => purchase.PurchaseId)
            .Take(RecentTransactionCount)
            .Select(purchase => new DashboardRecentPurchaseViewModel
            {
                PurchaseId = purchase.PurchaseId,
                PurchaseDate = purchase.PurchaseDate,
                SupplierName = purchase.Supplier.Name,
                TotalAmount = purchase.TotalAmount
            })
            .ToListAsync(cancellationToken);

        var utcToday = DateTime.UtcNow.Date;
        var startUtc = new DateTimeOffset(utcToday.AddDays(-(SalesChartDays - 1)), TimeSpan.Zero);
        var endUtc = new DateTimeOffset(utcToday.AddDays(1), TimeSpan.Zero);
        var dailyTotals = await db.Sales.AsNoTracking()
            .Where(sale => sale.Status == "Recorded" && sale.SaleDate >= startUtc && sale.SaleDate < endUtc)
            .GroupBy(sale => sale.SaleDate.Date)
            .Select(group => new { Date = group.Key, Total = group.Sum(sale => sale.TotalAmount) })
            .ToListAsync(cancellationToken);

        var totalsByDate = dailyTotals.ToDictionary(
            item => DateOnly.FromDateTime(item.Date), item => item.Total);
        var salesByDay = Enumerable.Range(0, SalesChartDays)
            .Select(offset => DateOnly.FromDateTime(utcToday.AddDays(-(SalesChartDays - 1) + offset)))
            .Select(date => new DashboardDailySalesViewModel
            {
                Date = date,
                TotalAmount = totalsByDate.GetValueOrDefault(date)
            })
            .ToList();

        return new DashboardFinancialViewModel
        {
            TotalRecordedPurchases = purchases?.Count ?? 0,
            TotalPurchaseValue = purchases?.Value ?? 0m,
            TotalRecordedSales = sales?.Count ?? 0,
            TotalSalesRevenue = sales?.Value ?? 0m,
            MaximumDailySales = salesByDay.Count == 0 ? 0m : salesByDay.Max(item => item.TotalAmount),
            RecentSales = recentSales,
            RecentPurchases = recentPurchases,
            SalesByDay = salesByDay
        };
    }

    public async Task<AnalyticsViewModel> GetAnalyticsAsync(CancellationToken cancellationToken = default)
    {
        var financial = await GetFinancialAnalyticsAsync(cancellationToken);
        var activeProductCount = await db.Products.AsNoTracking()
            .CountAsync(product => product.IsActive, cancellationToken);
        var activeSupplierCount = await db.Suppliers.AsNoTracking()
            .CountAsync(supplier => supplier.IsActive, cancellationToken);
        var stockRows = ProductStockRows();
        var productsWithStockCount = await stockRows
            .CountAsync(product => product.AvailableQuantity > 0, cancellationToken);
        var zeroStockProductCount = await stockRows
            .CountAsync(product => product.AvailableQuantity == 0, cancellationToken);
        var lowStockProductCount = await stockRows
            .CountAsync(product => product.IsLowStock, cancellationToken);
        var inventoryProducts = await stockRows
            .OrderBy(product => product.ProductName)
            .ToListAsync(cancellationToken);

        var inStockProducts = inventoryProducts.Where(product => product.AvailableQuantity > 0).ToList();
        var zeroStockProducts = inventoryProducts.Where(product => product.AvailableQuantity == 0).ToList();
        var lowStockProducts = inventoryProducts.Where(product => product.IsLowStock).ToList();

        return new AnalyticsViewModel
        {
            ActiveProductCount = activeProductCount,
            ActiveSupplierCount = activeSupplierCount,
            ProductsWithStockCount = productsWithStockCount,
            ZeroStockProductCount = zeroStockProductCount,
            LowStockProductCount = lowStockProductCount,
            SalesRevenueLastSevenDays = financial.SalesByDay.Sum(day => day.TotalAmount),
            Financial = financial,
            InventoryProducts = inventoryProducts,
            InStockProducts = inStockProducts,
            ZeroStockProducts = zeroStockProducts,
            LowStockProducts = lowStockProducts
        };
    }

    private IQueryable<DashboardProductViewModel> ProductStockRows() => db.Products.AsNoTracking()
        .Select(product => new DashboardProductViewModel
        {
            ProductId = product.ProductId,
            ProductName = product.ProductName,
            CategoryName = product.Category.CategoryName,
            IsActive = product.IsActive,
            MinimumStock = product.MinimumStock,
            AvailableQuantity = product.StockBatches
                .Select(batch => (decimal?)batch.QuantityAvailable)
                .Sum() ?? 0m,
            IsLowStock = (product.StockBatches
                .Select(batch => (decimal?)batch.QuantityAvailable)
                .Sum() ?? 0m) <= product.MinimumStock
        });
}
