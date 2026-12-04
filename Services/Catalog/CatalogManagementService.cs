using System.Data;
using System.Globalization;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using smart_inventory.Data;
using smart_inventory.Models.Entities;
using smart_inventory.ViewModels.Catalog;

namespace smart_inventory.Services.Catalog;

public sealed class CatalogManagementService(
    ApplicationDbContext db,
    ILogger<CatalogManagementService> logger)
{
    private static readonly JsonSerializerOptions AuditJsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<CategoryIndexViewModel> GetCategoriesAsync(string? search)
    {
        var query = db.Categories.AsNoTracking();
        var normalizedSearch = search?.Trim();
        if (!string.IsNullOrWhiteSpace(normalizedSearch))
        {
            query = query.Where(category => category.CategoryName.Contains(normalizedSearch));
        }

        var categories = await query
            .OrderBy(category => category.CategoryName)
            .Select(category => new CategoryListItemViewModel
            {
                CategoryId = category.CategoryId,
                CategoryName = category.CategoryName,
                Description = category.Description,
                IsActive = category.IsActive,
                ProductCount = category.Products.Count
            })
            .ToListAsync();

        return new CategoryIndexViewModel { Search = search, Categories = categories };
    }

    public async Task<CategoryFormViewModel?> GetCategoryAsync(int categoryId)
    {
        return await db.Categories.AsNoTracking()
            .Where(category => category.CategoryId == categoryId)
            .Select(category => new CategoryFormViewModel
            {
                CategoryId = category.CategoryId,
                CategoryName = category.CategoryName,
                Description = category.Description
            })
            .SingleOrDefaultAsync();
    }

    public async Task<ProductIndexViewModel> GetProductsAsync(string? search, int? categoryId)
    {
        var query = db.Products.AsNoTracking().Include(product => product.Category).AsQueryable();
        var normalizedSearch = search?.Trim();
        if (!string.IsNullOrWhiteSpace(normalizedSearch))
        {
            query = query.Where(product => product.ProductName.Contains(normalizedSearch));
        }

        if (categoryId.HasValue)
        {
            query = query.Where(product => product.CategoryId == categoryId.Value);
        }

        var products = await query
            .OrderBy(product => product.ProductName)
            .Select(product => new ProductListItemViewModel
            {
                ProductId = product.ProductId,
                CategoryId = product.CategoryId,
                ProductName = product.ProductName,
                CategoryName = product.Category.CategoryName,
                MinimumStock = product.MinimumStock,
                IsActive = product.IsActive
            })
            .ToListAsync();

        return new ProductIndexViewModel
        {
            Search = search,
            CategoryId = categoryId,
            Categories = await GetCategoryOptionsAsync(categoryId, includeInactiveCurrent: true, includeAllCategories: true),
            Products = products
        };
    }

    public async Task<ProductDetailsViewModel?> GetProductDetailsAsync(int productId)
    {
        return await db.Products.AsNoTracking()
            .Where(product => product.ProductId == productId)
            .Select(product => new ProductDetailsViewModel
            {
                ProductId = product.ProductId,
                ProductName = product.ProductName,
                CategoryId = product.CategoryId,
                CategoryName = product.Category.CategoryName,
                CategoryIsActive = product.Category.IsActive,
                MinimumStock = product.MinimumStock,
                IsActive = product.IsActive
            })
            .SingleOrDefaultAsync();
    }

    public async Task<ProductFormViewModel?> GetProductAsync(int productId)
    {
        var product = await db.Products.AsNoTracking()
            .Where(item => item.ProductId == productId)
            .Select(item => new ProductFormViewModel
            {
                ProductId = item.ProductId,
                CategoryId = item.CategoryId,
                ProductName = item.ProductName,
                MinimumStock = item.MinimumStock
            })
            .SingleOrDefaultAsync();

        if (product is not null)
        {
            product.Categories = await GetCategoryOptionsAsync(product.CategoryId, includeInactiveCurrent: true);
        }

        return product;
    }

    public Task<IReadOnlyList<SelectListItem>> GetActiveCategoryOptionsAsync() =>
        GetCategoryOptionsAsync(selectedCategoryId: null, includeInactiveCurrent: false);

    public Task<IReadOnlyList<SelectListItem>> GetProductCategoryOptionsAsync(int? selectedCategoryId, int? existingCategoryId) =>
        GetCategoryOptionsAsync(
            selectedCategoryId,
            includeInactiveCurrent: existingCategoryId.HasValue,
            inactiveCategoryToInclude: existingCategoryId);

    public Task<CatalogSaveResult> CreateCategoryAsync(CategoryFormViewModel model, string actorUserId) =>
        InTransactionAsync(async () =>
        {
            var name = model.CategoryName.Trim();
            if (await CategoryNameExistsAsync(name, exceptCategoryId: null))
            {
                return new CatalogSaveResult(CatalogSaveStatus.DuplicateName, "A category with this name already exists.");
            }

            var category = new Category
            {
                CategoryName = name,
                Description = NormalizeOptionalText(model.Description),
                IsActive = true
            };
            db.Categories.Add(category);
            await db.SaveChangesAsync();

            db.AuditLogs.Add(CreateAudit(actorUserId, "Category", category.CategoryId, "Created", null, CategorySnapshot(category)));
            await db.SaveChangesAsync();
            return new CatalogSaveResult(CatalogSaveStatus.Success);
        });

    public Task<CatalogSaveResult> UpdateCategoryAsync(CategoryFormViewModel model, string actorUserId) =>
        InTransactionAsync(async () =>
        {
            var category = await db.Categories.SingleOrDefaultAsync(item => item.CategoryId == model.CategoryId);
            if (category is null)
            {
                return new CatalogSaveResult(CatalogSaveStatus.NotFound);
            }

            var name = model.CategoryName.Trim();
            if (await CategoryNameExistsAsync(name, category.CategoryId))
            {
                return new CatalogSaveResult(CatalogSaveStatus.DuplicateName, "A category with this name already exists.");
            }

            var oldValues = CategorySnapshot(category);
            category.CategoryName = name;
            category.Description = NormalizeOptionalText(model.Description);
            var newValues = CategorySnapshot(category);
            db.AuditLogs.Add(CreateAudit(actorUserId, "Category", category.CategoryId, "Updated", oldValues, newValues));
            await db.SaveChangesAsync();
            return new CatalogSaveResult(CatalogSaveStatus.Success);
        });

    public Task<CatalogSaveResult> DeactivateCategoryAsync(int categoryId, string actorUserId) =>
        InTransactionAsync(async () =>
        {
            var category = await db.Categories.SingleOrDefaultAsync(item => item.CategoryId == categoryId);
            if (category is null)
            {
                return new CatalogSaveResult(CatalogSaveStatus.NotFound);
            }

            if (!category.IsActive)
            {
                return new CatalogSaveResult(CatalogSaveStatus.Success);
            }

            var oldValues = CategorySnapshot(category);
            category.IsActive = false;
            var newValues = CategorySnapshot(category);
            db.AuditLogs.Add(CreateAudit(actorUserId, "Category", category.CategoryId, "Deactivated", oldValues, newValues));
            await db.SaveChangesAsync();
            return new CatalogSaveResult(CatalogSaveStatus.Success);
        });

    public Task<CatalogSaveResult> CreateProductAsync(ProductFormViewModel model, string actorUserId) =>
        InTransactionAsync(async () =>
        {
            var category = await db.Categories.SingleOrDefaultAsync(item => item.CategoryId == model.CategoryId);
            if (category is null || !category.IsActive)
            {
                return new CatalogSaveResult(CatalogSaveStatus.InvalidCategory, "Select an existing active category.");
            }

            var name = model.ProductName.Trim();
            if (await ProductNameExistsAsync(category.CategoryId, name, exceptProductId: null))
            {
                return new CatalogSaveResult(CatalogSaveStatus.DuplicateName, "A product with this name already exists in the selected category.");
            }

            var product = new Product
            {
                CategoryId = category.CategoryId,
                ProductName = name,
                MinimumStock = model.MinimumStock,
                IsActive = true
            };
            db.Products.Add(product);
            await db.SaveChangesAsync();

            db.AuditLogs.Add(CreateAudit(actorUserId, "Product", product.ProductId, "Created", null, ProductSnapshot(product)));
            await db.SaveChangesAsync();
            return new CatalogSaveResult(CatalogSaveStatus.Success);
        });

    public Task<CatalogSaveResult> UpdateProductAsync(ProductFormViewModel model, string actorUserId) =>
        InTransactionAsync(async () =>
        {
            var product = await db.Products.SingleOrDefaultAsync(item => item.ProductId == model.ProductId);
            if (product is null)
            {
                return new CatalogSaveResult(CatalogSaveStatus.NotFound);
            }

            var category = await db.Categories.SingleOrDefaultAsync(item => item.CategoryId == model.CategoryId);
            if (category is null || (!category.IsActive && product.CategoryId != category.CategoryId))
            {
                return new CatalogSaveResult(CatalogSaveStatus.InvalidCategory, "Choose an existing active category. An inactive category can only remain assigned to products that already use it.");
            }

            var name = model.ProductName.Trim();
            if (await ProductNameExistsAsync(category.CategoryId, name, product.ProductId))
            {
                return new CatalogSaveResult(CatalogSaveStatus.DuplicateName, "A product with this name already exists in the selected category.");
            }

            var oldValues = ProductSnapshot(product);
            product.CategoryId = category.CategoryId;
            product.ProductName = name;
            product.MinimumStock = model.MinimumStock;
            var newValues = ProductSnapshot(product);
            db.AuditLogs.Add(CreateAudit(actorUserId, "Product", product.ProductId, "Updated", oldValues, newValues));
            await db.SaveChangesAsync();
            return new CatalogSaveResult(CatalogSaveStatus.Success);
        });

    public Task<CatalogSaveResult> DeactivateProductAsync(int productId, string actorUserId) =>
        InTransactionAsync(async () =>
        {
            var product = await db.Products.SingleOrDefaultAsync(item => item.ProductId == productId);
            if (product is null)
            {
                return new CatalogSaveResult(CatalogSaveStatus.NotFound);
            }

            if (!product.IsActive)
            {
                return new CatalogSaveResult(CatalogSaveStatus.Success);
            }

            var oldValues = ProductSnapshot(product);
            product.IsActive = false;
            var newValues = ProductSnapshot(product);
            db.AuditLogs.Add(CreateAudit(actorUserId, "Product", product.ProductId, "Deactivated", oldValues, newValues));
            await db.SaveChangesAsync();
            return new CatalogSaveResult(CatalogSaveStatus.Success);
        });

    private async Task<bool> CategoryNameExistsAsync(string name, int? exceptCategoryId)
    {
        var normalizedName = NormalizeForComparison(name);
        return await db.Categories.AnyAsync(category =>
            (!exceptCategoryId.HasValue || category.CategoryId != exceptCategoryId.Value) &&
            category.CategoryName.Trim().ToUpper() == normalizedName);
    }

    private async Task<bool> ProductNameExistsAsync(int categoryId, string name, int? exceptProductId)
    {
        var normalizedName = NormalizeForComparison(name);
        return await db.Products.AnyAsync(product =>
            product.CategoryId == categoryId &&
            (!exceptProductId.HasValue || product.ProductId != exceptProductId.Value) &&
            product.ProductName.Trim().ToUpper() == normalizedName);
    }

    private async Task<IReadOnlyList<SelectListItem>> GetCategoryOptionsAsync(
        int? selectedCategoryId,
        bool includeInactiveCurrent,
        int? inactiveCategoryToInclude = null,
        bool includeAllCategories = false)
    {
        var categories = await db.Categories.AsNoTracking()
            .Where(category => includeAllCategories || category.IsActive ||
                               (includeInactiveCurrent && category.CategoryId == (inactiveCategoryToInclude ?? selectedCategoryId)))
            .OrderBy(category => category.CategoryName)
            .Select(category => new { category.CategoryId, category.CategoryName, category.IsActive })
            .ToListAsync();

        return categories.Select(category => new SelectListItem
        {
            Value = category.CategoryId.ToString(CultureInfo.InvariantCulture),
            Text = category.IsActive
                ? category.CategoryName
                : includeInactiveCurrent && category.CategoryId == (inactiveCategoryToInclude ?? selectedCategoryId)
                    ? $"{category.CategoryName} (inactive — current)"
                    : $"{category.CategoryName} (inactive)",
            Selected = category.CategoryId == selectedCategoryId
        }).ToList();
    }

    private async Task<CatalogSaveResult> InTransactionAsync(Func<Task<CatalogSaveResult>> operation)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        try
        {
            var result = await operation();
            if (result.Succeeded)
            {
                await transaction.CommitAsync();
            }
            else
            {
                await transaction.RollbackAsync();
            }

            return result;
        }
        catch (DbUpdateException exception) when (IsUniqueConstraintViolation(exception))
        {
            await transaction.RollbackAsync();
            logger.LogInformation(exception, "A catalog uniqueness constraint rejected a duplicate record.");
            return new CatalogSaveResult(CatalogSaveStatus.DuplicateName, "A record with this name already exists.");
        }
        catch (Exception exception)
        {
            await transaction.RollbackAsync();
            logger.LogError(exception, "A catalog change failed and was rolled back.");
            return new CatalogSaveResult(CatalogSaveStatus.Failed, "The change could not be saved. Please try again.");
        }
    }

    private static bool IsUniqueConstraintViolation(DbUpdateException exception)
    {
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            if (current is SqlException { Number: 2601 or 2627 })
            {
                return true;
            }
        }

        return false;
    }

    private static AuditLog CreateAudit(
        string actorUserId,
        string entityName,
        int recordId,
        string action,
        string? oldValues,
        string? newValues) =>
        new()
        {
            UserId = actorUserId,
            EntityName = entityName,
            RecordId = recordId.ToString(CultureInfo.InvariantCulture),
            Action = action,
            OldValues = oldValues,
            NewValues = newValues,
            ChangedAt = DateTimeOffset.UtcNow
        };

    private static string CategorySnapshot(Category category) =>
        JsonSerializer.Serialize(new
        {
            category.CategoryId,
            category.CategoryName,
            category.Description,
            category.IsActive
        }, AuditJsonOptions);

    private static string ProductSnapshot(Product product) =>
        JsonSerializer.Serialize(new
        {
            product.ProductId,
            product.CategoryId,
            product.ProductName,
            product.MinimumStock,
            product.IsActive
        }, AuditJsonOptions);

    private static string NormalizeForComparison(string value) => value.Trim().ToUpperInvariant();
    private static string? NormalizeOptionalText(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
