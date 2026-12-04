using System.Data;
using System.Globalization;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using smart_inventory.Data;
using smart_inventory.Models.Entities;
using smart_inventory.ViewModels.Purchases;

namespace smart_inventory.Services.Purchases;

public sealed class PurchaseManagementService(
    ApplicationDbContext db,
    ILogger<PurchaseManagementService> logger)
{
    private const decimal MaxQuantity = 999999999999999.999m;
    private const decimal MaxUnitCost = 9999999999999999.99m;
    private const decimal MaxTotalAmount = 9999999999999999.99m;
    private static readonly JsonSerializerOptions AuditJsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<PurchaseIndexViewModel> GetPurchasesAsync(
        string? search,
        int? supplierId,
        DateOnly? fromDate,
        DateOnly? toDate,
        CancellationToken cancellationToken = default)
    {
        var query = db.Purchases.AsNoTracking().AsQueryable();
        var normalizedSearch = search?.Trim();
        if (!string.IsNullOrWhiteSpace(normalizedSearch))
        {
            if (int.TryParse(normalizedSearch, NumberStyles.None, CultureInfo.InvariantCulture, out var purchaseId))
            {
                query = query.Where(purchase => purchase.PurchaseId == purchaseId ||
                    purchase.Supplier.Name.ToUpper().Contains(normalizedSearch.ToUpper()));
            }
            else
            {
                var searchUpper = normalizedSearch.ToUpperInvariant();
                query = query.Where(purchase => purchase.Supplier.Name.ToUpper().Contains(searchUpper));
            }
        }

        if (supplierId.HasValue)
        {
            query = query.Where(purchase => purchase.SupplierId == supplierId.Value);
        }

        if (fromDate.HasValue)
        {
            var start = new DateTimeOffset(fromDate.Value.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
            query = query.Where(purchase => purchase.PurchaseDate >= start);
        }

        if (toDate.HasValue)
        {
            var endExclusive = new DateTimeOffset(toDate.Value.AddDays(1).ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
            query = query.Where(purchase => purchase.PurchaseDate < endExclusive);
        }

        var purchases = await query
            .OrderByDescending(purchase => purchase.PurchaseDate)
            .ThenByDescending(purchase => purchase.PurchaseId)
            .Select(purchase => new PurchaseListItemViewModel
            {
                PurchaseId = purchase.PurchaseId,
                SupplierName = purchase.Supplier.Name,
                RecordedBy = purchase.User.FullName,
                PurchaseDate = purchase.PurchaseDate,
                TotalAmount = purchase.TotalAmount,
                Status = purchase.Status,
                LineCount = purchase.PurchaseDetails.Count
            })
            .ToListAsync(cancellationToken);

        return new PurchaseIndexViewModel
        {
            Search = search,
            SupplierId = supplierId,
            FromDate = fromDate,
            ToDate = toDate,
            Suppliers = await GetSupplierFilterOptionsAsync(supplierId, cancellationToken),
            Purchases = purchases
        };
    }

    public async Task<PurchaseDetailsViewModel?> GetPurchaseDetailsAsync(
        int purchaseId,
        CancellationToken cancellationToken = default)
    {
        var header = await db.Purchases.AsNoTracking()
            .Where(purchase => purchase.PurchaseId == purchaseId)
            .Select(purchase => new
            {
                purchase.PurchaseId,
                SupplierName = purchase.Supplier.Name,
                RecordedBy = purchase.User.FullName,
                purchase.PurchaseDate,
                purchase.TotalAmount,
                purchase.Status
            })
            .SingleOrDefaultAsync(cancellationToken);
        if (header is null)
        {
            return null;
        }

        var lines = await db.PurchaseDetails.AsNoTracking()
            .Where(detail => detail.PurchaseId == purchaseId)
            .OrderBy(detail => detail.PurchaseDetailId)
            .Select(detail => new PurchaseDetailsLineViewModel
            {
                ProductName = detail.StockBatch.Product.ProductName,
                BatchNumber = detail.StockBatch.BatchNumber,
                Quantity = detail.Quantity,
                UnitCost = detail.UnitCost,
                ExpiryDate = detail.StockBatch.ExpiryDate
            })
            .ToListAsync(cancellationToken);

        return new PurchaseDetailsViewModel
        {
            PurchaseId = header.PurchaseId,
            SupplierName = header.SupplierName,
            RecordedBy = header.RecordedBy,
            PurchaseDate = header.PurchaseDate,
            TotalAmount = header.TotalAmount,
            Status = header.Status,
            Lines = lines
        };
    }

    public async Task<PurchaseCreateViewModel> PrepareCreateFormAsync(
        PurchaseCreateViewModel? model = null,
        CancellationToken cancellationToken = default)
    {
        model ??= new PurchaseCreateViewModel();
        if (model.SubmissionKey == Guid.Empty)
        {
            model.SubmissionKey = Guid.NewGuid();
        }

        if (model.Lines.Count == 0)
        {
            model.Lines.Add(new PurchaseLineFormViewModel());
        }

        var suppliers = await db.Suppliers.AsNoTracking()
            .Where(supplier => supplier.IsActive)
            .OrderBy(supplier => supplier.Name)
            .Select(supplier => new { supplier.SupplierId, supplier.Name })
            .ToListAsync(cancellationToken);
        model.Suppliers = suppliers.Select(supplier => new SelectListItem
        {
            Value = supplier.SupplierId.ToString(CultureInfo.InvariantCulture),
            Text = supplier.Name,
            Selected = supplier.SupplierId == model.SupplierId
        }).ToList();

        var products = await db.Products.AsNoTracking()
            .Where(product => product.IsActive)
            .OrderBy(product => product.ProductName)
            .Select(product => new { product.ProductId, product.ProductName })
            .ToListAsync(cancellationToken);
        var options = products.Select(product => new SelectListItem
        {
            Value = product.ProductId.ToString(CultureInfo.InvariantCulture),
            Text = product.ProductName
        }).ToList();

        foreach (var line in model.Lines)
        {
            line.Products = options.Select(option => new SelectListItem
            {
                Value = option.Value,
                Text = option.Text,
                Selected = option.Value == line.ProductId.ToString(CultureInfo.InvariantCulture)
            }).ToList();
        }

        return model;
    }

    public async Task<PurchaseSaveResult> CreateAsync(
        PurchaseCreateViewModel model,
        string actorUserId,
        CancellationToken cancellationToken = default)
    {
        if (model.SubmissionKey == Guid.Empty)
        {
            return new PurchaseSaveResult(PurchaseSaveStatus.InvalidLines, Message: "The purchase form key is invalid. Reload the form and try again.");
        }

        var alreadySavedId = await FindPurchaseIdBySubmissionKeyAsync(model.SubmissionKey, cancellationToken);
        if (alreadySavedId.HasValue)
        {
            return new PurchaseSaveResult(PurchaseSaveStatus.DuplicateSubmission, alreadySavedId,
                "This purchase was already submitted.");
        }

        if (model.Lines.Count == 0 || model.Lines.Any(line =>
                line.ProductId <= 0 || line.Quantity <= 0 || line.Quantity > MaxQuantity ||
                line.UnitCost < 0 || line.UnitCost > MaxUnitCost ||
                line.UnitCost != decimal.Round(line.UnitCost, 2, MidpointRounding.AwayFromZero) ||
                string.IsNullOrWhiteSpace(line.BatchNumber) || line.BatchNumber.Trim().Length > 80))
        {
            return new PurchaseSaveResult(PurchaseSaveStatus.InvalidLines,
                Message: "Add at least one valid purchase line with a product, positive quantity, a non-negative cost with no more than two decimal places, and a batch number.");
        }

        var normalizedLines = model.Lines.Select(line => new NormalizedPurchaseLine(
            line.ProductId, line.Quantity, line.UnitCost, line.BatchNumber.Trim(), line.ExpiryDate)).ToList();

        if (normalizedLines.GroupBy(line => (line.ProductId, Batch: line.BatchNumber), ProductBatchComparer.Instance)
            .Any(group => group.Count() > 1))
        {
            return new PurchaseSaveResult(PurchaseSaveStatus.InvalidLines,
                Message: "Each product and batch number combination must be unique within a purchase.");
        }

        var lineKeys = normalizedLines.Select(line => (line.ProductId, line.BatchNumber)).ToList();
        var productIds = normalizedLines.Select(line => line.ProductId).Distinct().ToArray();
        var activeProducts = await db.Products.AsNoTracking()
            .Where(product => productIds.Contains(product.ProductId) && product.IsActive)
            .Select(product => product.ProductId)
            .ToListAsync(cancellationToken);
        if (activeProducts.Count != productIds.Length)
        {
            return new PurchaseSaveResult(PurchaseSaveStatus.ProductUnavailable,
                Message: "One or more selected products do not exist or are inactive.");
        }

        var existingBatches = await db.StockBatches.AsNoTracking()
            .Where(batch => productIds.Contains(batch.ProductId))
            .Select(batch => new { batch.ProductId, batch.BatchNumber })
            .ToListAsync(cancellationToken);
        var batchConflict = lineKeys.Any(key => existingBatches.Any(existing =>
            existing.ProductId == key.ProductId &&
            string.Equals(existing.BatchNumber.Trim(), key.BatchNumber, StringComparison.OrdinalIgnoreCase)));
        if (batchConflict)
        {
            return new PurchaseSaveResult(PurchaseSaveStatus.InvalidLines,
                Message: "A batch number already exists for one of the selected products. Enter a distinct batch number.");
        }

        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
        try
        {
            var existingPurchaseId = await FindPurchaseIdBySubmissionKeyAsync(model.SubmissionKey, cancellationToken);
            if (existingPurchaseId.HasValue)
            {
                await transaction.RollbackAsync(cancellationToken);
                return new PurchaseSaveResult(PurchaseSaveStatus.DuplicateSubmission, existingPurchaseId,
                    "This purchase was already submitted.");
            }

            var supplierIsActive = await db.Suppliers.AnyAsync(
                supplier => supplier.SupplierId == model.SupplierId && supplier.IsActive, cancellationToken);
            if (!supplierIsActive)
            {
                await transaction.RollbackAsync(cancellationToken);
                return new PurchaseSaveResult(PurchaseSaveStatus.SupplierUnavailable,
                    Message: "The selected supplier does not exist or is inactive.");
            }

            var productsStillActive = await db.Products.CountAsync(
                product => productIds.Contains(product.ProductId) && product.IsActive, cancellationToken);
            if (productsStillActive != productIds.Length)
            {
                await transaction.RollbackAsync(cancellationToken);
                return new PurchaseSaveResult(PurchaseSaveStatus.ProductUnavailable,
                    Message: "One or more selected products do not exist or are inactive.");
            }

            decimal exactTotal = 0m;
            try
            {
                foreach (var line in normalizedLines)
                {
                    var lineTotal = checked(line.Quantity * line.UnitCost);
                    exactTotal = checked(exactTotal + lineTotal);
                    if (exactTotal > MaxTotalAmount)
                    {
                        return new PurchaseSaveResult(PurchaseSaveStatus.InvalidLines,
                            Message: "The purchase total exceeds the supported monetary limit.");
                    }
                }
            }
            catch (OverflowException)
            {
                return new PurchaseSaveResult(PurchaseSaveStatus.InvalidLines,
                    Message: "The purchase total exceeds the supported monetary limit.");
            }
            var totalAmount = decimal.Round(exactTotal, 2, MidpointRounding.AwayFromZero);
            if (totalAmount > MaxTotalAmount)
            {
                return new PurchaseSaveResult(PurchaseSaveStatus.InvalidLines,
                    Message: "The purchase total exceeds the supported monetary limit.");
            }

            var purchase = new Purchase
            {
                SubmissionKey = model.SubmissionKey,
                SupplierId = model.SupplierId,
                UserId = actorUserId,
                PurchaseDate = model.PurchaseDate == default ? DateTimeOffset.UtcNow : model.PurchaseDate.ToUniversalTime(),
                TotalAmount = totalAmount,
                Status = "Recorded"
            };
            db.Purchases.Add(purchase);
            await db.SaveChangesAsync(cancellationToken);

            foreach (var line in normalizedLines)
            {
                var batch = new StockBatch
                {
                    ProductId = line.ProductId,
                    BatchNumber = line.BatchNumber,
                    QuantityAvailable = line.Quantity,
                    UnitPurchaseCost = line.UnitCost,
                    ExpiryDate = line.ExpiryDate
                };
                db.StockBatches.Add(batch);
                db.PurchaseDetails.Add(new PurchaseDetail
                {
                    PurchaseId = purchase.PurchaseId,
                    StockBatch = batch,
                    Quantity = line.Quantity,
                    UnitCost = line.UnitCost
                });
            }

            db.AuditLogs.Add(new AuditLog
            {
                UserId = actorUserId,
                EntityName = "Purchase",
                RecordId = purchase.PurchaseId.ToString(CultureInfo.InvariantCulture),
                Action = "Created",
                OldValues = null,
                NewValues = JsonSerializer.Serialize(new
                {
                    purchase.PurchaseId,
                    purchase.SupplierId,
                    purchase.PurchaseDate,
                    purchase.TotalAmount,
                    purchase.Status,
                    LineCount = normalizedLines.Count
                }, AuditJsonOptions),
                ChangedAt = DateTimeOffset.UtcNow
            });

            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return new PurchaseSaveResult(PurchaseSaveStatus.Success, purchase.PurchaseId);
        }
        catch (DbUpdateException exception) when (IsUniqueConstraintViolation(exception))
        {
            await transaction.RollbackAsync(cancellationToken);
            var existingPurchaseId = await FindPurchaseIdBySubmissionKeyAsync(model.SubmissionKey, cancellationToken);
            if (existingPurchaseId.HasValue)
            {
                return new PurchaseSaveResult(PurchaseSaveStatus.DuplicateSubmission, existingPurchaseId,
                    "This purchase was already submitted.");
            }

            logger.LogInformation(exception, "A purchase batch or submission uniqueness constraint rejected a duplicate.");
            return new PurchaseSaveResult(PurchaseSaveStatus.InvalidLines,
                Message: "A batch number already exists for one of the selected products.");
        }
        catch (Exception exception)
        {
            await transaction.RollbackAsync(cancellationToken);
            logger.LogError(exception, "A purchase and its received stock failed and were rolled back.");
            return new PurchaseSaveResult(PurchaseSaveStatus.Failed,
                Message: "The purchase could not be recorded. No purchase stock was received.");
        }
    }

    private Task<IReadOnlyList<SelectListItem>> GetSupplierFilterOptionsAsync(
        int? selectedSupplierId,
        CancellationToken cancellationToken) =>
        GetSupplierFilterOptionsCoreAsync(selectedSupplierId, cancellationToken);

    private async Task<IReadOnlyList<SelectListItem>> GetSupplierFilterOptionsCoreAsync(
        int? selectedSupplierId,
        CancellationToken cancellationToken)
    {
        var suppliers = await db.Suppliers.AsNoTracking()
            .Where(supplier => supplier.IsActive || supplier.SupplierId == selectedSupplierId)
            .OrderBy(supplier => supplier.Name)
            .Select(supplier => new { supplier.SupplierId, supplier.Name, supplier.IsActive })
            .ToListAsync(cancellationToken);
        return suppliers.Select(supplier => new SelectListItem
        {
            Value = supplier.SupplierId.ToString(CultureInfo.InvariantCulture),
            Text = supplier.IsActive ? supplier.Name : $"{supplier.Name} (inactive — historical)",
            Selected = supplier.SupplierId == selectedSupplierId
        }).ToList();
    }

    private Task<int?> FindPurchaseIdBySubmissionKeyAsync(Guid submissionKey, CancellationToken cancellationToken) =>
        db.Purchases.AsNoTracking()
            .Where(purchase => purchase.SubmissionKey == submissionKey)
            .Select(purchase => (int?)purchase.PurchaseId)
            .SingleOrDefaultAsync(cancellationToken);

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

    private sealed record NormalizedPurchaseLine(
        int ProductId,
        decimal Quantity,
        decimal UnitCost,
        string BatchNumber,
        DateOnly? ExpiryDate);

    private sealed class ProductBatchComparer : IEqualityComparer<(int ProductId, string Batch)>
    {
        public static readonly ProductBatchComparer Instance = new();
        public bool Equals((int ProductId, string Batch) x, (int ProductId, string Batch) y) =>
            x.ProductId == y.ProductId && string.Equals(x.Batch, y.Batch, StringComparison.OrdinalIgnoreCase);
        public int GetHashCode((int ProductId, string Batch) value) =>
            HashCode.Combine(value.ProductId, StringComparer.OrdinalIgnoreCase.GetHashCode(value.Batch));
    }
}
