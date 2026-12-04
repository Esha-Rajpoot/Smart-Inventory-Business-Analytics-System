using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using smart_inventory.Authorization;
using smart_inventory.Models.Identity;
using smart_inventory.Services.Sales;
using smart_inventory.ViewModels.Sales;

namespace smart_inventory.Controllers;

[Authorize(Policy = AppPolicies.RecordSales)]
public sealed class SalesController(
    SalesManagementService sales,
    UserManager<ApplicationUser> userManager) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Index(
        string? search,
        DateOnly? fromDate,
        DateOnly? toDate,
        CancellationToken cancellationToken)
    {
        ViewData["Title"] = "Sales";
        ViewData["Section"] = "Sales";
        return View(await sales.GetSalesAsync(search, fromDate, toDate, cancellationToken));
    }

    [HttpGet]
    public async Task<IActionResult> Create(CancellationToken cancellationToken)
    {
        ViewData["Title"] = "Record sale";
        ViewData["Section"] = "Sales";
        return View(await sales.PrepareCreateFormAsync(cancellationToken: cancellationToken));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(SaleCreateViewModel model, CancellationToken cancellationToken)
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

        var result = await sales.CreateAsync(model, actorUserId, cancellationToken);
        if (!result.Succeeded)
        {
            ModelState.AddModelError(string.Empty, result.Message ?? "The sale could not be recorded.");
            await PrepareFormAsync(model, cancellationToken);
            return View(model);
        }

        TempData["StatusMessage"] = "Sale recorded and selected stock batches updated.";
        return RedirectToAction(nameof(Details), new { id = result.SaleId!.Value });
    }

    [HttpGet]
    public async Task<IActionResult> Details(int id, CancellationToken cancellationToken)
    {
        var model = await sales.GetSaleDetailsAsync(id, cancellationToken);
        if (model is null)
        {
            return NotFound();
        }

        ViewData["Title"] = $"Sale #{model.SaleId}";
        ViewData["Section"] = "Sales";
        return View(model);
    }

    private async Task PrepareFormAsync(SaleCreateViewModel model, CancellationToken cancellationToken)
    {
        await sales.PrepareCreateFormAsync(model, cancellationToken);
        ViewData["Title"] = "Record sale";
        ViewData["Section"] = "Sales";
    }
}
