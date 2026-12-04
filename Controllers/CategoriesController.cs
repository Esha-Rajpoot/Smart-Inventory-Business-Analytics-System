using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using smart_inventory.Authorization;
using smart_inventory.Models.Identity;
using smart_inventory.Services.Catalog;
using smart_inventory.ViewModels.Catalog;

namespace smart_inventory.Controllers;

[Authorize(Policy = AppPolicies.ManageCatalog)]
public sealed class CategoriesController(
    CatalogManagementService catalog,
    UserManager<ApplicationUser> userManager) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Index(string? search)
    {
        ViewData["Title"] = "Categories";
        ViewData["Section"] = "Categories";
        return View(await catalog.GetCategoriesAsync(search));
    }

    [HttpGet]
    public IActionResult Create()
    {
        ViewData["Title"] = "Add category";
        ViewData["Section"] = "Categories";
        return View("Form", new CategoryFormViewModel());
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(CategoryFormViewModel model)
    {
        if (!ModelState.IsValid)
        {
            ViewData["Title"] = "Add category";
            ViewData["Section"] = "Categories";
            return View("Form", model);
        }

        var actorId = userManager.GetUserId(User);
        if (string.IsNullOrWhiteSpace(actorId))
        {
            return Challenge();
        }

        var result = await catalog.CreateCategoryAsync(model, actorId);
        if (!result.Succeeded)
        {
            AddResultError(result);
            ViewData["Title"] = "Add category";
            ViewData["Section"] = "Categories";
            return View("Form", model);
        }

        TempData["StatusMessage"] = "Category created.";
        return RedirectToAction(nameof(Index));
    }

    [HttpGet]
    public async Task<IActionResult> Edit(int id)
    {
        var model = await catalog.GetCategoryAsync(id);
        if (model is null)
        {
            return NotFound();
        }

        ViewData["Title"] = "Edit category";
        ViewData["Section"] = "Categories";
        return View("Form", model);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(CategoryFormViewModel model)
    {
        if (!ModelState.IsValid)
        {
            ViewData["Title"] = "Edit category";
            ViewData["Section"] = "Categories";
            return View("Form", model);
        }

        var actorId = userManager.GetUserId(User);
        if (string.IsNullOrWhiteSpace(actorId))
        {
            return Challenge();
        }

        var result = await catalog.UpdateCategoryAsync(model, actorId);
        if (result.Status == CatalogSaveStatus.NotFound)
        {
            return NotFound();
        }
        if (!result.Succeeded)
        {
            AddResultError(result);
            ViewData["Title"] = "Edit category";
            ViewData["Section"] = "Categories";
            return View("Form", model);
        }

        TempData["StatusMessage"] = "Category updated.";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Deactivate(int id)
    {
        var actorId = userManager.GetUserId(User);
        if (string.IsNullOrWhiteSpace(actorId))
        {
            return Challenge();
        }

        var result = await catalog.DeactivateCategoryAsync(id, actorId);
        if (result.Status == CatalogSaveStatus.NotFound)
        {
            return NotFound();
        }
        if (!result.Succeeded)
        {
            TempData["ErrorMessage"] = result.Message ?? "Category could not be deactivated.";
            return RedirectToAction(nameof(Index));
        }

        TempData["StatusMessage"] = "Category deactivated. Existing products keep their category link.";
        return RedirectToAction(nameof(Index));
    }

    private void AddResultError(CatalogSaveResult result)
    {
        ModelState.AddModelError(string.Empty, result.Message ?? "The category could not be saved.");
    }
}
