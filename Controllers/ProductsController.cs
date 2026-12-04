using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using smart_inventory.Authorization;
using smart_inventory.Models.Identity;
using smart_inventory.Services.Catalog;
using smart_inventory.ViewModels.Catalog;

namespace smart_inventory.Controllers;

[Authorize]
public sealed class ProductsController(
    CatalogManagementService catalog,
    UserManager<ApplicationUser> userManager) : Controller
{
    [Authorize(Policy = AppPolicies.ViewProducts)]
    [HttpGet]
    public async Task<IActionResult> Index(string? search, int? categoryId)
    {
        ViewData["Title"] = "Products";
        ViewData["Section"] = "Products";
        return View(await catalog.GetProductsAsync(search, categoryId));
    }

    [Authorize(Policy = AppPolicies.ViewProducts)]
    [HttpGet]
    public async Task<IActionResult> Details(int id)
    {
        var product = await catalog.GetProductDetailsAsync(id);
        if (product is null)
        {
            return NotFound();
        }

        ViewData["Title"] = "Product details";
        ViewData["Section"] = "Products";
        return View(product);
    }

    [Authorize(Policy = AppPolicies.ManageCatalog)]
    [HttpGet]
    public async Task<IActionResult> Create()
    {
        ViewData["Title"] = "Add product";
        ViewData["Section"] = "Products";
        return View("Form", new ProductFormViewModel
        {
            Categories = await catalog.GetActiveCategoryOptionsAsync()
        });
    }

    [Authorize(Policy = AppPolicies.ManageCatalog)]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(ProductFormViewModel model)
    {
        if (!ModelState.IsValid)
        {
            await PopulateCategoryOptionsAsync(model, currentCategoryId: null);
            ViewData["Title"] = "Add product";
            ViewData["Section"] = "Products";
            return View("Form", model);
        }

        var actorId = userManager.GetUserId(User);
        if (string.IsNullOrWhiteSpace(actorId))
        {
            return Challenge();
        }

        var result = await catalog.CreateProductAsync(model, actorId);
        if (!result.Succeeded)
        {
            ModelState.AddModelError(string.Empty, result.Message ?? "The product could not be saved.");
            await PopulateCategoryOptionsAsync(model, currentCategoryId: null);
            ViewData["Title"] = "Add product";
            ViewData["Section"] = "Products";
            return View("Form", model);
        }

        TempData["StatusMessage"] = "Product created.";
        return RedirectToAction(nameof(Index));
    }

    [Authorize(Policy = AppPolicies.ManageCatalog)]
    [HttpGet]
    public async Task<IActionResult> Edit(int id)
    {
        var model = await catalog.GetProductAsync(id);
        if (model is null)
        {
            return NotFound();
        }

        ViewData["Title"] = "Edit product";
        ViewData["Section"] = "Products";
        return View("Form", model);
    }

    [Authorize(Policy = AppPolicies.ManageCatalog)]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(ProductFormViewModel model)
    {
        var existing = await catalog.GetProductAsync(model.ProductId);
        if (existing is null)
        {
            return NotFound();
        }

        if (!ModelState.IsValid)
        {
            await PopulateCategoryOptionsAsync(model, existing.CategoryId);
            ViewData["Title"] = "Edit product";
            ViewData["Section"] = "Products";
            return View("Form", model);
        }

        var actorId = userManager.GetUserId(User);
        if (string.IsNullOrWhiteSpace(actorId))
        {
            return Challenge();
        }

        var result = await catalog.UpdateProductAsync(model, actorId);
        if (result.Status == CatalogSaveStatus.NotFound)
        {
            return NotFound();
        }
        if (!result.Succeeded)
        {
            ModelState.AddModelError(string.Empty, result.Message ?? "The product could not be saved.");
            await PopulateCategoryOptionsAsync(model, existing.CategoryId);
            ViewData["Title"] = "Edit product";
            ViewData["Section"] = "Products";
            return View("Form", model);
        }

        TempData["StatusMessage"] = "Product updated.";
        return RedirectToAction(nameof(Details), new { id = model.ProductId });
    }

    [Authorize(Policy = AppPolicies.ManageCatalog)]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Deactivate(int id)
    {
        var actorId = userManager.GetUserId(User);
        if (string.IsNullOrWhiteSpace(actorId))
        {
            return Challenge();
        }

        var result = await catalog.DeactivateProductAsync(id, actorId);
        if (result.Status == CatalogSaveStatus.NotFound)
        {
            return NotFound();
        }
        if (!result.Succeeded)
        {
            TempData["ErrorMessage"] = result.Message ?? "Product could not be deactivated.";
            return RedirectToAction(nameof(Index));
        }

        TempData["StatusMessage"] = "Product deactivated. Its historical references are preserved.";
        return RedirectToAction(nameof(Details), new { id });
    }

    private async Task PopulateCategoryOptionsAsync(ProductFormViewModel model, int? currentCategoryId)
    {
        model.Categories = await catalog.GetProductCategoryOptionsAsync(model.CategoryId, currentCategoryId);
    }
}
