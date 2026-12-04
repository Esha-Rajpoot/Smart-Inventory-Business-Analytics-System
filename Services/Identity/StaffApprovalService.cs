using System.Data;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using smart_inventory.Configuration;
using smart_inventory.Data;
using smart_inventory.Models.Entities;
using smart_inventory.Models.Identity;
using smart_inventory.ViewModels.Users;

namespace smart_inventory.Services.Identity;

public sealed class StaffApprovalService(
    ApplicationDbContext db,
    UserManager<ApplicationUser> userManager,
    TimeProvider timeProvider,
    ILogger<StaffApprovalService> logger)
{
    public async Task<StaffApprovalsViewModel> GetApplicationsAsync(CancellationToken cancellationToken = default)
    {
        var staffUsers = await userManager.GetUsersInRoleAsync(AppRoleNames.Staff);
        return new StaffApprovalsViewModel
        {
            Applications = staffUsers
                .OrderByDescending(user => user.CreatedAt)
                .Select(user => new StaffApplicationItemViewModel
                {
                    UserId = user.Id,
                    FullName = user.FullName,
                    Email = user.Email ?? string.Empty,
                    RegisteredAt = user.CreatedAt,
                    EmailConfirmed = user.EmailConfirmed,
                    IsActive = user.IsActive,
                    ApprovalStatus = user.ApprovalStatus
                })
                .ToList()
        };
    }

    public Task<StaffApprovalResult> ApproveAsync(
        string staffUserId,
        string actorUserId,
        CancellationToken cancellationToken = default) =>
        ProcessAsync(staffUserId, actorUserId, StaffApprovalStatus.Approved, cancellationToken);

    public Task<StaffApprovalResult> RejectAsync(
        string staffUserId,
        string actorUserId,
        CancellationToken cancellationToken = default) =>
        ProcessAsync(staffUserId, actorUserId, StaffApprovalStatus.Rejected, cancellationToken);

    private async Task<StaffApprovalResult> ProcessAsync(
        string staffUserId,
        string actorUserId,
        StaffApprovalStatus newStatus,
        CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(
            IsolationLevel.Serializable, cancellationToken);

        try
        {
            var staffUser = await userManager.FindByIdAsync(staffUserId);
            if (staffUser is null)
            {
                await transaction.RollbackAsync(cancellationToken);
                return StaffApprovalResult.NotFound;
            }

            var staffRoles = await userManager.GetRolesAsync(staffUser);
            if (!staffRoles.Contains(AppRoleNames.Staff, StringComparer.Ordinal) ||
                staffRoles.Contains(AppRoleNames.Admin, StringComparer.Ordinal) ||
                staffRoles.Contains(AppRoleNames.SuperAdmin, StringComparer.Ordinal))
            {
                await transaction.RollbackAsync(cancellationToken);
                return StaffApprovalResult.NotStaff;
            }

            if (!staffUser.EmailConfirmed)
            {
                await transaction.RollbackAsync(cancellationToken);
                return StaffApprovalResult.EmailNotVerified;
            }

            if (staffUser.ApprovalStatus != StaffApprovalStatus.Pending)
            {
                await transaction.RollbackAsync(cancellationToken);
                return StaffApprovalResult.AlreadyProcessed;
            }

            var oldValues = JsonSerializer.Serialize(new
            {
                staffUser.Id,
                ApprovalStatus = staffUser.ApprovalStatus.ToString(),
                staffUser.IsActive
            });

            staffUser.ApprovalStatus = newStatus;
            staffUser.IsActive = newStatus == StaffApprovalStatus.Approved;
            var updateResult = await userManager.UpdateAsync(staffUser);
            if (!updateResult.Succeeded)
            {
                await transaction.RollbackAsync(cancellationToken);
                logger.LogWarning("Staff approval update was rejected by Identity validation.");
                return StaffApprovalResult.Failed;
            }

            var newValues = JsonSerializer.Serialize(new
            {
                staffUser.Id,
                ApprovalStatus = staffUser.ApprovalStatus.ToString(),
                staffUser.IsActive
            });
            db.AuditLogs.Add(new AuditLog
            {
                UserId = actorUserId,
                EntityName = "StaffApplication",
                RecordId = staffUser.Id,
                Action = newStatus.ToString(),
                OldValues = oldValues,
                NewValues = newValues,
                ChangedAt = timeProvider.GetUtcNow()
            });

            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return StaffApprovalResult.Succeeded;
        }
        catch (Exception exception)
        {
            await transaction.RollbackAsync(cancellationToken);
            logger.LogError(exception, "A Staff approval decision failed and was rolled back.");
            return StaffApprovalResult.Failed;
        }
    }
}
