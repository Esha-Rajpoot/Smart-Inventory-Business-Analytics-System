using System.Data;
using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using smart_inventory.Data;
using smart_inventory.Models.Entities;
using smart_inventory.ViewModels.Sales;

namespace smart_inventory.Services.Sales;

public sealed class SalesManagementService(
    ApplicationDbContext db,
    ILogger<SalesManagementService> logger,
    IHostEnvironment environment)
{
    private const decimal MaxQuantity = 999999999999999.999m;
    private const decimal MaxUnitSalePrice = 9999999999999999.99m;
    private const decimal MaxSaleTotal = 9999999999999999.99m;
    private static readonly JsonSerializerOptions AuditJsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<SaleIndexViewModel> GetSalesAsync(
        string? search,
        DateOnly? fromDate,
        DateOnly? toDate,
        CancellationToken cancellationToken = default)
    {
        var query = db.Sales.AsNoTracking().AsQueryable();
        var normalizedSearch = search?.Trim();
        if (!string.IsNullOrWhiteSpace(normalizedSearch))
        {
            if (int.TryParse(normalizedSearch, NumberStyles.None, CultureInfo.InvariantCulture, out var saleId))
            {
                query = query.Where(sale => sale.SaleId == saleId ||
                    sale.User.FullName.ToUpper().Contains(normalizedSearch.ToUpper()));
            }
            else
            {
                var searchUpper = normalizedSearch.ToUpperInvariant();
                query = query.Where(sale => sale.User.FullName.ToUpper().Contains(searchUpper));
            }
        }

        if (fromDate.HasValue)
        {
            var start = new DateTimeOffset(fromDate.Value.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
            query = query.Where(sale => sale.SaleDate >= start);
        }

        if (toDate.HasValue)
        {
            var endExclusive = new DateTimeOffset(toDate.Value.AddDays(1).ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
            query = query.Where(sale => sale.SaleDate < endExclusive);
        }

        return new SaleIndexViewModel
        {
            Search = search,
            FromDate = fromDate,
            ToDate = toDate,
            Sales = await query
                .OrderByDescending(sale => sale.SaleDate)
                .ThenByDescending(sale => sale.SaleId)
                .Select(sale => new SaleListItemViewModel
                {
                    SaleId = sale.SaleId,
                    SaleDate = sale.SaleDate,
                    RecordedBy = sale.User.FullName,
                    TotalAmount = sale.TotalAmount,
                    Status = sale.Status,
                    LineCount = sale.SaleDetails.Count
                })
                .ToListAsync(cancellationToken)
        };
    }

    public async Task<SaleDetailsViewModel?> GetSaleDetailsAsync(
        int saleId,
        CancellationToken cancellationToken = default)
    {
        var header = await db.Sales.AsNoTracking()
            .Where(sale => sale.SaleId == saleId)
            .Select(sale => new
            {
                sale.SaleId,
                sale.SaleDate,
                RecordedBy = sale.User.FullName,
                sale.TotalAmount,
                sale.Status
            })
            .SingleOrDefaultAsync(cancellationToken);
        if (header is null)
        {
            return null;
        }

        var lines = await db.SaleDetails.AsNoTracking()
            .Where(detail => detail.SaleId == saleId)
            .OrderBy(detail => detail.SaleDetailId)
            .Select(detail => new SaleDetailsLineViewModel
            {
                ProductName = detail.StockBatch.Product.ProductName,
                BatchNumber = detail.StockBatch.BatchNumber,
                Quantity = detail.Quantity,
                UnitSalePrice = detail.UnitSalePrice,
                LineTotal = detail.Quantity * detail.UnitSalePrice
            })
            .ToListAsync(cancellationToken);

        return new SaleDetailsViewModel
        {
            SaleId = header.SaleId,
            SaleDate = header.SaleDate,
            RecordedBy = header.RecordedBy,
            TotalAmount = header.TotalAmount,
            Status = header.Status,
            Lines = lines
        };
    }

    public async Task<SaleCreateViewModel> PrepareCreateFormAsync(
        SaleCreateViewModel? model = null,
        CancellationToken cancellationToken = default)
    {
        model ??= new SaleCreateViewModel();
        if (model.Lines.Count == 0)
        {
            model.Lines.Add(new SaleLineFormViewModel());
        }

        var activeProducts = await db.Products.AsNoTracking()
            .Where(product => product.IsActive)
            .OrderBy(product => product.ProductName)
            .Select(product => new SaleProductOptionViewModel
            {
                ProductId = product.ProductId,
                ProductName = product.ProductName
            })
            .ToListAsync(cancellationToken);

        var availableBatches = await db.StockBatches.AsNoTracking()
            .Where(batch => batch.Product.IsActive && batch.QuantityAvailable > 0)
            .OrderBy(batch => batch.Product.ProductName)
            .ThenBy(batch => batch.BatchNumber)
            .Select(batch => new SaleBatchOptionViewModel
            {
                BatchId = batch.BatchId,
                ProductId = batch.ProductId,
                BatchNumber = batch.BatchNumber,
                QuantityAvailable = batch.QuantityAvailable,
                ExpiryDate = batch.ExpiryDate
            })
            .ToListAsync(cancellationToken);

        model.Products = activeProducts;
        model.Batches = availableBatches;
        return model;
    }

    public async Task<SaleSaveResult> CreateAsync(
        SaleCreateViewModel model,
        string actorUserId,
        CancellationToken cancellationToken = default)
    {
        var validation = ValidateLines(model.Lines);
        if (validation is not null)
        {
            return validation;
        }

        var normalizedLines = model.Lines.Select(line => new SaleLine(
            line.ProductId, line.BatchId, line.Quantity, line.UnitSalePrice)).ToList();
        decimal saleTotal;
        try
        {
            decimal unroundedTotal = 0m;
            checked
            {
                foreach (var line in normalizedLines)
                {
                    unroundedTotal += line.Quantity * line.UnitSalePrice;
                }
            }

            saleTotal = decimal.Round(unroundedTotal, 2, MidpointRounding.AwayFromZero);
            if (saleTotal > MaxSaleTotal)
            {
                return new SaleSaveResult(SaleSaveStatus.InvalidLines,
                    Message: "The sale total exceeds the supported monetary limit.");
            }
        }
        catch (OverflowException)
        {
            return new SaleSaveResult(SaleSaveStatus.InvalidLines,
                Message: "The sale total exceeds the supported monetary limit.");
        }

        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
        try
        {
            var batchIds = normalizedLines.Select(line => line.BatchId).Distinct().ToArray();
            var selectedBatches = await db.StockBatches.AsNoTracking()
                .Where(batch => batchIds.Contains(batch.BatchId))
                .Select(batch => new
                {
                    batch.BatchId,
                    batch.ProductId,
                    batch.QuantityAvailable,
                    ProductIsActive = batch.Product.IsActive
                })
                .ToDictionaryAsync(batch => batch.BatchId, cancellationToken);

            if (normalizedLines.Any(line => !selectedBatches.TryGetValue(line.BatchId, out var batch) ||
                    !batch.ProductIsActive || batch.ProductId != line.ProductId))
            {
                await transaction.RollbackAsync(cancellationToken);
                return new SaleSaveResult(SaleSaveStatus.ProductUnavailable,
                    Message: "One or more selected products or batches are unavailable. Reload the form and try again.");
            }

            var quantitiesByBatch = normalizedLines
                .GroupBy(line => line.BatchId)
                .Select(group => new { BatchId = group.Key, Quantity = group.Sum(line => line.Quantity) })
                .ToList();
            if (quantitiesByBatch.Any(group => group.Quantity > selectedBatches[group.BatchId].QuantityAvailable))
            {
                await transaction.RollbackAsync(cancellationToken);
                return new SaleSaveResult(SaleSaveStatus.InsufficientStock,
                    Message: "The requested quantity exceeds available stock in one or more selected batches.");
            }

            var sale = new Sale
            {
                UserId = actorUserId,
                SaleDate = model.SaleDate == default ? DateTimeOffset.UtcNow : model.SaleDate.ToUniversalTime(),
                TotalAmount = saleTotal,
                Status = "Recorded"
            };
            db.Sales.Add(sale);
            await db.SaveChangesAsync(cancellationToken);

            foreach (var group in quantitiesByBatch)
            {
                var affectedRows = await DeductBatchQuantityAsync(group.BatchId, group.Quantity, cancellationToken);
                if (affectedRows != 1)
                {
                    await transaction.RollbackAsync(cancellationToken);
                    return new SaleSaveResult(SaleSaveStatus.InsufficientStock,
                        Message: "Stock changed while recording the sale. Reload the form and try again.");
                }
            }

            foreach (var line in normalizedLines)
            {
                db.SaleDetails.Add(new SaleDetail
                {
                    SaleId = sale.SaleId,
                    BatchId = line.BatchId,
                    Quantity = line.Quantity,
                    UnitSalePrice = line.UnitSalePrice
                });
            }

            db.AuditLogs.Add(new AuditLog
            {
                UserId = actorUserId,
                EntityName = "Sale",
                RecordId = sale.SaleId.ToString(CultureInfo.InvariantCulture),
                Action = "Created",
                OldValues = null,
                NewValues = JsonSerializer.Serialize(new
                {
                    sale.SaleId,
                    sale.SaleDate,
                    sale.TotalAmount,
                    sale.Status,
                    LineCount = normalizedLines.Count
                }, AuditJsonOptions),
                ChangedAt = DateTimeOffset.UtcNow
            });

            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return new SaleSaveResult(SaleSaveStatus.Success, sale.SaleId);
        }
        catch (Exception exception)
        {
            await transaction.RollbackAsync(cancellationToken);
            logger.LogError(exception, "A sale and its stock deductions failed and were rolled back.");
            return new SaleSaveResult(SaleSaveStatus.Failed,
                Message: "The sale could not be recorded. No sale or stock changes were committed.");
        }
    }

    private async Task<int> DeductBatchQuantityAsync(
        int batchId,
        decimal quantity,
        CancellationToken cancellationToken)
    {
        if (!db.Database.IsRelational())
        {
            if (!environment.IsEnvironment("Testing"))
            {
                throw new InvalidOperationException("Sales stock deduction requires a relational database provider.");
            }

            // The tracked path exists only for the EF InMemory test provider; it is not the production concurrency path.
            var batch = await db.StockBatches
                .Where(item => item.BatchId == batchId && item.Product.IsActive && item.QuantityAvailable >= quantity)
                .SingleOrDefaultAsync(cancellationToken);
            if (batch is null)
            {
                return 0;
            }

            batch.QuantityAvailable -= quantity;
            await db.SaveChangesAsync(cancellationToken);
            return 1;
        }

        return await db.StockBatches
            .Where(batch => batch.BatchId == batchId && batch.Product.IsActive && batch.QuantityAvailable >= quantity)
            .ExecuteUpdateAsync(update => update.SetProperty(
                batch => batch.QuantityAvailable,
                batch => batch.QuantityAvailable - quantity), cancellationToken);
    }

    private static SaleSaveResult? ValidateLines(IReadOnlyCollection<SaleLineFormViewModel> lines)
    {
        if (lines.Count == 0 || lines.Any(line =>
                line.ProductId <= 0 || line.BatchId <= 0 ||
                line.Quantity <= 0 || line.Quantity > MaxQuantity ||
                line.UnitSalePrice <= 0 || line.UnitSalePrice > MaxUnitSalePrice ||
                line.UnitSalePrice != decimal.Round(line.UnitSalePrice, 2, MidpointRounding.AwayFromZero)))
        {
            return new SaleSaveResult(SaleSaveStatus.InvalidLines,
                Message: "Add at least one line with an active product, batch, positive quantity, and positive unit sale price to two decimal places.");
        }

        try
        {
            var quantities = lines.GroupBy(line => line.BatchId).Select(group => group.Sum(line => line.Quantity));
            if (quantities.Any(quantity => quantity > MaxQuantity))
            {
                return new SaleSaveResult(SaleSaveStatus.InvalidLines,
                    Message: "The combined quantity for a batch exceeds the supported limit.");
            }
        }
        catch (OverflowException)
        {
            return new SaleSaveResult(SaleSaveStatus.InvalidLines,
                Message: "The combined quantity for a batch exceeds the supported limit.");
        }

        return null;
    }

    private sealed record SaleLine(int ProductId, int BatchId, decimal Quantity, decimal UnitSalePrice);
}
