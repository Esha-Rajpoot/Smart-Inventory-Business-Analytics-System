using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using smart_inventory.Authorization;
using smart_inventory.Models.Identity;
using smart_inventory.Services.Suppliers;
using smart_inventory.ViewModels.Suppliers;

namespace smart_inventory.Controllers;

[Authorize(Policy = AppPolicies.ManageCatalog)]
public sealed class SuppliersController(
    SupplierManagementService suppliers,
    UserManager<ApplicationUser> userManager) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Index(string? search, string? status = "all", CancellationToken cancellationToken = default)
    {
        ViewData["Title"] = "Suppliers";
        ViewData["Section"] = "Suppliers";
        return View(await suppliers.GetSuppliersAsync(search, status, cancellationToken));
    }

    [HttpGet]
    public IActionResult Create()
    {
        ViewData["Title"] = "Add supplier";
        ViewData["Section"] = "Suppliers";
        return View("Form", new SupplierFormViewModel());
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(SupplierFormViewModel model, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            SetFormTitles(isEdit: false);
            return View("Form", model);
        }

        var actorId = userManager.GetUserId(User);
        if (string.IsNullOrWhiteSpace(actorId))
        {
            return Challenge();
        }

        var result = await suppliers.CreateAsync(model, actorId, cancellationToken);
        if (!result.Succeeded)
        {
            if (result.Status == SupplierSaveStatus.Failed)
            {
                TempData["ErrorMessage"] = result.Message ?? "The supplier could not be saved.";
                return RedirectToAction(nameof(Index));
            }

            ModelState.AddModelError(nameof(model.Name), result.Message ?? "The supplier could not be saved.");
            SetFormTitles(isEdit: false);
            return View("Form", model);
        }

        TempData["StatusMessage"] = "Supplier created.";
        return RedirectToAction(nameof(Index));
    }

    [HttpGet]
    public async Task<IActionResult> Details(int id, CancellationToken cancellationToken)
    {
        var model = await suppliers.GetSupplierDetailsAsync(id, cancellationToken);
        if (model is null)
        {
            return NotFound();
        }

        ViewData["Title"] = "Supplier details";
        ViewData["Section"] = "Suppliers";
        return View(model);
    }

    [HttpGet]
    public async Task<IActionResult> Edit(int id, CancellationToken cancellationToken)
    {
        var model = await suppliers.GetSupplierForEditAsync(id, cancellationToken);
        if (model is null)
        {
            return NotFound();
        }

        SetFormTitles(isEdit: true);
        return View("Form", model);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(SupplierFormViewModel model, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            SetFormTitles(isEdit: true);
            return View("Form", model);
        }

        var actorId = userManager.GetUserId(User);
        if (string.IsNullOrWhiteSpace(actorId))
        {
            return Challenge();
        }

        var result = await suppliers.UpdateAsync(model, actorId, cancellationToken);
        if (result.Status == SupplierSaveStatus.NotFound)
        {
            return NotFound();
        }
        if (!result.Succeeded)
        {
            if (result.Status == SupplierSaveStatus.Failed)
            {
                TempData["ErrorMessage"] = result.Message ?? "The supplier could not be updated.";
                return RedirectToAction(nameof(Index));
            }

            ModelState.AddModelError(nameof(model.Name), result.Message ?? "The supplier could not be updated.");
            SetFormTitles(isEdit: true);
            return View("Form", model);
        }

        TempData["StatusMessage"] = "Supplier updated.";
        return RedirectToAction(nameof(Details), new { id = model.SupplierId });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public Task<IActionResult> Deactivate(int id, CancellationToken cancellationToken) =>
        SetActiveAsync(id, isActive: false, cancellationToken);

    [HttpPost]
    [ValidateAntiForgeryToken]
    public Task<IActionResult> Reactivate(int id, CancellationToken cancellationToken) =>
        SetActiveAsync(id, isActive: true, cancellationToken);

    private async Task<IActionResult> SetActiveAsync(int supplierId, bool isActive, CancellationToken cancellationToken)
    {
        var actorId = userManager.GetUserId(User);
        if (string.IsNullOrWhiteSpace(actorId))
        {
            return Challenge();
        }

        var result = await suppliers.SetActiveAsync(supplierId, isActive, actorId, cancellationToken);
        if (result.Status == SupplierSaveStatus.NotFound)
        {
            return NotFound();
        }

        TempData[result.Succeeded ? "StatusMessage" : "ErrorMessage"] = result.Succeeded
            ? isActive ? "Supplier reactivated." : "Supplier deactivated. Purchase history remains linked."
            : result.Message ?? "The supplier status could not be changed.";
        return RedirectToAction(nameof(Details), new { id = supplierId });
    }

    private void SetFormTitles(bool isEdit)
    {
        ViewData["Title"] = isEdit ? "Edit supplier" : "Add supplier";
        ViewData["Section"] = "Suppliers";
    }
}
