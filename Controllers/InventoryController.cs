using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using smart_inventory.Authorization;
using smart_inventory.Services.Inventory;

namespace smart_inventory.Controllers;

[Authorize(Policy = AppPolicies.ViewInventory)]
public sealed class InventoryController(InventoryQueryService inventory) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Index(string? search, int? categoryId, CancellationToken cancellationToken)
    {
        ViewData["Title"] = "Inventory";
        ViewData["Section"] = "Inventory";
        return View(await inventory.GetInventoryAsync(search, categoryId, cancellationToken));
    }
}
