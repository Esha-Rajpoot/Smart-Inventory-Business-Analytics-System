using smart_inventory.Services.Inventory;
using smart_inventory.ViewModels.Alerts;

namespace smart_inventory.Services.Alerts;

public sealed class AlertsQueryService(InventoryQueryService inventoryQuery)
{
    public async Task<AlertsViewModel> GetAlertsAsync(CancellationToken cancellationToken = default)
    {
        var inventory = await inventoryQuery.GetInventoryAsync(null, null, cancellationToken);
        var lowStockProducts = inventory.Products
            .Where(product => product.IsLowStock)
            .ToList();
        var outOfStockProducts = inventory.Products
            .Where(product => product.AvailableQuantity == 0m)
            .ToList();
        var requiringAttentionIds = lowStockProducts.Select(product => product.ProductId)
            .Concat(outOfStockProducts.Select(product => product.ProductId))
            .Distinct();

        return new AlertsViewModel
        {
            LowStockProductCount = lowStockProducts.Count,
            OutOfStockProductCount = outOfStockProducts.Count,
            ProductsRequiringAttentionCount = requiringAttentionIds.Count(),
            LowStockProducts = lowStockProducts,
            OutOfStockProducts = outOfStockProducts
        };
    }
}
