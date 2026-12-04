using System.Data;
using System.Globalization;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Mvc.Rendering;
using smart_inventory.Data;
using smart_inventory.Models.Entities;
using smart_inventory.ViewModels.Suppliers;

namespace smart_inventory.Services.Suppliers;

public sealed class SupplierManagementService(
    ApplicationDbContext db,
    ILogger<SupplierManagementService> logger)
{
    private static readonly JsonSerializerOptions AuditJsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<SupplierIndexViewModel> GetSuppliersAsync(
        string? search,
        string? statusFilter,
        CancellationToken cancellationToken = default)
    {
        var query = db.Suppliers.AsNoTracking().AsQueryable();
        var normalizedSearch = search?.Trim();
        var filter = statusFilter?.Trim().ToLowerInvariant() switch
        {
            "active" => "active",
            "inactive" => "inactive",
            _ => "all"
        };

        if (!string.IsNullOrWhiteSpace(normalizedSearch))
        {
            var upperSearch = normalizedSearch.ToUpperInvariant();
            query = query.Where(supplier => supplier.Name.ToUpper().Contains(upperSearch) ||
                (supplier.Email != null && supplier.Email.ToUpper().Contains(upperSearch)) ||
                (supplier.Contact != null && supplier.Contact.ToUpper().Contains(upperSearch)));
        }

        if (filter == "active")
        {
            query = query.Where(supplier => supplier.IsActive);
        }
        else if (filter == "inactive")
        {
            query = query.Where(supplier => !supplier.IsActive);
        }

        var suppliers = await query.OrderBy(supplier => supplier.Name)
            .Select(supplier => new SupplierListItemViewModel
            {
                SupplierId = supplier.SupplierId,
                Name = supplier.Name,
                Contact = supplier.Contact,
                Email = supplier.Email,
                IsActive = supplier.IsActive,
                PurchaseCount = supplier.Purchases.Count
            })
            .ToListAsync(cancellationToken);

        return new SupplierIndexViewModel
        {
            Search = search,
            StatusFilter = filter,
            Suppliers = suppliers
        };
    }

    public Task<SupplierFormViewModel?> GetSupplierForEditAsync(
        int supplierId,
        CancellationToken cancellationToken = default) =>
        db.Suppliers.AsNoTracking()
            .Where(supplier => supplier.SupplierId == supplierId)
            .Select(supplier => new SupplierFormViewModel
            {
                SupplierId = supplier.SupplierId,
                Name = supplier.Name,
                Contact = supplier.Contact,
                Email = supplier.Email,
                Address = supplier.Address
            })
            .SingleOrDefaultAsync(cancellationToken);

    public Task<SupplierDetailsViewModel?> GetSupplierDetailsAsync(
        int supplierId,
        CancellationToken cancellationToken = default) =>
        db.Suppliers.AsNoTracking()
            .Where(supplier => supplier.SupplierId == supplierId)
            .Select(supplier => new SupplierDetailsViewModel
            {
                SupplierId = supplier.SupplierId,
                Name = supplier.Name,
                Contact = supplier.Contact,
                Email = supplier.Email,
                Address = supplier.Address,
                IsActive = supplier.IsActive,
                PurchaseCount = supplier.Purchases.Count
            })
            .SingleOrDefaultAsync(cancellationToken);

    public async Task<IReadOnlyList<SelectListItem>> GetActiveSupplierOptionsAsync(CancellationToken cancellationToken = default)
    {
        var suppliers = await db.Suppliers.AsNoTracking()
            .Where(supplier => supplier.IsActive)
            .OrderBy(supplier => supplier.Name)
            .Select(supplier => new { supplier.SupplierId, supplier.Name })
            .ToListAsync(cancellationToken);

        return suppliers.Select(supplier => new SelectListItem
        {
            Value = supplier.SupplierId.ToString(CultureInfo.InvariantCulture),
            Text = supplier.Name
        }).ToList();
    }

    public Task<SupplierSaveResult> CreateAsync(
        SupplierFormViewModel model,
        string actorUserId,
        CancellationToken cancellationToken = default) =>
        InTransactionAsync(async () =>
        {
            var name = NormalizeSupplierName(model.Name);
            if (await NameExistsAsync(name, exceptSupplierId: null, cancellationToken))
            {
                return new SupplierSaveResult(SupplierSaveStatus.DuplicateName, "A supplier with this name already exists.");
            }

            var supplier = new Supplier
            {
                Name = name,
                Contact = NormalizeOptionalText(model.Contact),
                Email = NormalizeOptionalText(model.Email),
                Address = NormalizeOptionalText(model.Address),
                IsActive = true
            };
            db.Suppliers.Add(supplier);
            await db.SaveChangesAsync(cancellationToken);

            db.AuditLogs.Add(CreateAudit(actorUserId, supplier, "Created", null, Snapshot(supplier)));
            await db.SaveChangesAsync(cancellationToken);
            return new SupplierSaveResult(SupplierSaveStatus.Success);
        }, cancellationToken);

    public Task<SupplierSaveResult> UpdateAsync(
        SupplierFormViewModel model,
        string actorUserId,
        CancellationToken cancellationToken = default) =>
        InTransactionAsync(async () =>
        {
            var supplier = await db.Suppliers.SingleOrDefaultAsync(
                item => item.SupplierId == model.SupplierId, cancellationToken);
            if (supplier is null)
            {
                return new SupplierSaveResult(SupplierSaveStatus.NotFound);
            }

            var name = NormalizeSupplierName(model.Name);
            if (await NameExistsAsync(name, supplier.SupplierId, cancellationToken))
            {
                return new SupplierSaveResult(SupplierSaveStatus.DuplicateName, "A supplier with this name already exists.");
            }

            var oldValues = Snapshot(supplier);
            supplier.Name = name;
            supplier.Contact = NormalizeOptionalText(model.Contact);
            supplier.Email = NormalizeOptionalText(model.Email);
            supplier.Address = NormalizeOptionalText(model.Address);
            db.AuditLogs.Add(CreateAudit(actorUserId, supplier, "Updated", oldValues, Snapshot(supplier)));
            await db.SaveChangesAsync(cancellationToken);
            return new SupplierSaveResult(SupplierSaveStatus.Success);
        }, cancellationToken);

    public Task<SupplierSaveResult> SetActiveAsync(
        int supplierId,
        bool isActive,
        string actorUserId,
        CancellationToken cancellationToken = default) =>
        InTransactionAsync(async () =>
        {
            var supplier = await db.Suppliers.SingleOrDefaultAsync(
                item => item.SupplierId == supplierId, cancellationToken);
            if (supplier is null)
            {
                return new SupplierSaveResult(SupplierSaveStatus.NotFound);
            }

            if (supplier.IsActive == isActive)
            {
                return new SupplierSaveResult(SupplierSaveStatus.Success);
            }

            var oldValues = Snapshot(supplier);
            supplier.IsActive = isActive;
            db.AuditLogs.Add(CreateAudit(actorUserId, supplier,
                isActive ? "Reactivated" : "Deactivated", oldValues, Snapshot(supplier)));
            await db.SaveChangesAsync(cancellationToken);
            return new SupplierSaveResult(SupplierSaveStatus.Success);
        }, cancellationToken);

    private Task<bool> NameExistsAsync(string name, int? exceptSupplierId, CancellationToken cancellationToken)
    {
        var normalizedName = NormalizeForComparison(name);
        return db.Suppliers.AnyAsync(supplier =>
            (!exceptSupplierId.HasValue || supplier.SupplierId != exceptSupplierId.Value) &&
            EF.Property<string>(supplier, "NormalizedName") == normalizedName, cancellationToken);
    }

    private async Task<SupplierSaveResult> InTransactionAsync(
        Func<Task<SupplierSaveResult>> operation,
        CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
        try
        {
            var result = await operation();
            if (result.Succeeded)
            {
                await transaction.CommitAsync(cancellationToken);
            }
            else
            {
                await transaction.RollbackAsync(cancellationToken);
            }

            return result;
        }
        catch (DbUpdateException exception) when (IsUniqueConstraintViolation(exception))
        {
            await transaction.RollbackAsync(cancellationToken);
            logger.LogInformation(exception, "A database uniqueness constraint rejected a duplicate supplier name.");
            return new SupplierSaveResult(SupplierSaveStatus.DuplicateName, "A supplier with this name already exists.");
        }
        catch (Exception exception)
        {
            await transaction.RollbackAsync(cancellationToken);
            logger.LogError(exception, "A supplier change failed and was rolled back.");
            return new SupplierSaveResult(SupplierSaveStatus.Failed, "The supplier could not be saved. Please try again.");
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
        Supplier supplier,
        string action,
        string? oldValues,
        string? newValues) => new()
    {
        UserId = actorUserId,
        EntityName = "Supplier",
        RecordId = supplier.SupplierId.ToString(CultureInfo.InvariantCulture),
        Action = action,
        OldValues = oldValues,
        NewValues = newValues,
        ChangedAt = DateTimeOffset.UtcNow
    };

    private static string Snapshot(Supplier supplier) => JsonSerializer.Serialize(new
    {
        supplier.SupplierId,
        supplier.Name,
        supplier.IsActive,
        HasContact = !string.IsNullOrWhiteSpace(supplier.Contact),
        HasEmail = !string.IsNullOrWhiteSpace(supplier.Email),
        HasAddress = !string.IsNullOrWhiteSpace(supplier.Address)
    }, AuditJsonOptions);

    // SQL Server's default LTRIM/RTRIM remove U+0020 only; keep application normalization identical.
    private static string NormalizeSupplierName(string value) => value.Trim(' ');
    private static string NormalizeForComparison(string value) => value.Trim(' ').ToLowerInvariant();
    private static string? NormalizeOptionalText(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
