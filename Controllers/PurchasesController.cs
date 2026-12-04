using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using smart_inventory.Authorization;
using smart_inventory.Models.Identity;
using smart_inventory.Services.Purchases;
using smart_inventory.ViewModels.Purchases;

namespace smart_inventory.Controllers;

[Authorize(Policy = AppPolicies.ManagePurchases)]
public sealed class PurchasesController(
    PurchaseManagementService purchases,
    UserManager<ApplicationUser> userManager) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Index(
        string? search,
        int? supplierId,
        DateOnly? fromDate,
        DateOnly? toDate,
        CancellationToken cancellationToken)
    {
        ViewData["Title"] = "Purchases";
        ViewData["Section"] = "Purchases";
        return View(await purchases.GetPurchasesAsync(search, supplierId, fromDate, toDate, cancellationToken));
    }

    [HttpGet]
    public async Task<IActionResult> Create(CancellationToken cancellationToken)
    {
        ViewData["Title"] = "Record purchase";
        ViewData["Section"] = "Purchases";
        return View(await purchases.PrepareCreateFormAsync(cancellationToken: cancellationToken));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(PurchaseCreateViewModel model, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            await PrepareFormAsync(model, cancellationToken);
            return View(model);
        }

        var actorUserId = userManager.GetUserId(User);
        if (string.IsNullOrWhiteSpace(actorUserId))
        {
            return Challenge();
        }

        var result = await purchases.CreateAsync(model, actorUserId, cancellationToken);
        if (result.Status == PurchaseSaveStatus.DuplicateSubmission && result.PurchaseId.HasValue)
        {
            TempData["StatusMessage"] = "This purchase had already been recorded.";
            return RedirectToAction(nameof(Details), new { id = result.PurchaseId.Value });
        }

        if (!result.Succeeded)
        {
            ModelState.AddModelError(string.Empty, result.Message ?? "The purchase could not be recorded.");
            await PrepareFormAsync(model, cancellationToken);
            return View(model);
        }

        TempData["StatusMessage"] = "Purchase recorded and stock received.";
        return RedirectToAction(nameof(Details), new { id = result.PurchaseId!.Value });
    }

    [HttpGet]
    public async Task<IActionResult> Details(int id, CancellationToken cancellationToken)
    {
        var model = await purchases.GetPurchaseDetailsAsync(id, cancellationToken);
        if (model is null)
        {
            return NotFound();
        }

        ViewData["Title"] = $"Purchase #{model.PurchaseId}";
        ViewData["Section"] = "Purchases";
        return View(model);
    }

    private async Task PrepareFormAsync(PurchaseCreateViewModel model, CancellationToken cancellationToken)
    {
        await purchases.PrepareCreateFormAsync(model, cancellationToken);
        ViewData["Title"] = "Record purchase";
        ViewData["Section"] = "Purchases";
    }
}
