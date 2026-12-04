using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using smart_inventory.Authorization;
using smart_inventory.Services.Identity;

namespace smart_inventory.Controllers;

[Authorize(Policy = AppPolicies.ManageStaffApprovals)]
public sealed class StaffApprovalsController(StaffApprovalService approvals) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Index(CancellationToken cancellationToken)
    {
        ViewData["Title"] = "Staff Approvals";
        ViewData["Section"] = "Staff Approvals";
        return View(await approvals.GetApplicationsAsync(cancellationToken));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Approve(string userId, CancellationToken cancellationToken)
    {
        var result = await approvals.ApproveAsync(userId, User.FindFirstValue(ClaimTypes.NameIdentifier) ?? string.Empty, cancellationToken);
        return HandleResult(result, "The Staff application was approved.");
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Reject(string userId, CancellationToken cancellationToken)
    {
        var result = await approvals.RejectAsync(userId, User.FindFirstValue(ClaimTypes.NameIdentifier) ?? string.Empty, cancellationToken);
        return HandleResult(result, "The Staff application was rejected.");
    }

    private IActionResult HandleResult(StaffApprovalResult result, string successMessage)
    {
        switch (result)
        {
            case StaffApprovalResult.Succeeded:
                TempData["StatusMessage"] = successMessage;
                break;
            case StaffApprovalResult.NotFound:
            case StaffApprovalResult.NotStaff:
                return NotFound();
            case StaffApprovalResult.EmailNotVerified:
                TempData["ErrorMessage"] = "The Staff member must verify their email before review.";
                break;
            case StaffApprovalResult.AlreadyProcessed:
                TempData["ErrorMessage"] = "This Staff application has already been processed.";
                break;
            default:
                TempData["ErrorMessage"] = "The Staff application could not be updated. No approval change was saved.";
                break;
        }

        return RedirectToAction(nameof(Index));
    }
}
