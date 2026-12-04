using System.Globalization;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;
using smart_inventory.Data;
using smart_inventory.ViewModels.Inventory;

namespace smart_inventory.Services.Inventory;

public sealed class InventoryQueryService(ApplicationDbContext db)
{
    public async Task<InventoryIndexViewModel> GetInventoryAsync(
        string? search,
        int? categoryId,
        CancellationToken cancellationToken = default)
    {
        var query = db.Products.AsNoTracking().AsQueryable();
        var normalizedSearch = search?.Trim();
        if (!string.IsNullOrWhiteSpace(normalizedSearch))
        {
            var searchUpper = normalizedSearch.ToUpperInvariant();
            query = query.Where(product => product.ProductName.ToUpper().Contains(searchUpper));
        }

        if (categoryId.HasValue)
        {
            query = query.Where(product => product.CategoryId == categoryId.Value);
        }

        var productRows = await query
            .OrderBy(product => product.ProductName)
            .Select(product => new
            {
                product.ProductId,
                product.ProductName,
                CategoryName = product.Category.CategoryName,
                product.IsActive,
                product.MinimumStock,
                AvailableQuantity = product.StockBatches
                    .Select(batch => (decimal?)batch.QuantityAvailable)
                    .Sum() ?? 0m
            })
            .ToListAsync(cancellationToken);

        var productIds = productRows.Select(product => product.ProductId).ToArray();
        var batches = await db.StockBatches.AsNoTracking()
            .Where(batch => productIds.Contains(batch.ProductId))
            .OrderBy(batch => batch.ProductId)
            .ThenBy(batch => batch.BatchNumber)
            .Select(batch => new
            {
                batch.ProductId,
                Batch = new InventoryBatchViewModel
                {
                    BatchNumber = batch.BatchNumber,
                    QuantityAvailable = batch.QuantityAvailable,
                    ExpiryDate = batch.ExpiryDate
                }
            })
            .ToListAsync(cancellationToken);

        var batchesByProduct = batches
            .GroupBy(item => item.ProductId)
            .ToDictionary(group => group.Key, group => (IReadOnlyList<InventoryBatchViewModel>)group.Select(item => item.Batch).ToList());

        var categories = await db.Categories.AsNoTracking()
            .OrderBy(category => category.CategoryName)
            .Select(category => new { category.CategoryId, category.CategoryName })
            .ToListAsync(cancellationToken);

        return new InventoryIndexViewModel
        {
            Search = search,
            CategoryId = categoryId,
            Categories = categories.Select(category => new SelectListItem
            {
                Value = category.CategoryId.ToString(CultureInfo.InvariantCulture),
                Text = category.CategoryName,
                Selected = category.CategoryId == categoryId
            }).ToList(),
            Products = productRows.Select(product => new InventoryProductViewModel
            {
                ProductId = product.ProductId,
                ProductName = product.ProductName,
                CategoryName = product.CategoryName,
                IsActive = product.IsActive,
                AvailableQuantity = product.AvailableQuantity,
                MinimumStock = product.MinimumStock,
                Batches = batchesByProduct.GetValueOrDefault(product.ProductId, [])
            }).ToList()
        };
    }
}
