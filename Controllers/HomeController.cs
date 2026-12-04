using System.Diagnostics;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using smart_inventory.Authorization;
using smart_inventory.Models;
using smart_inventory.Services.Dashboard;
using smart_inventory.ViewModels.Dashboard;

namespace smart_inventory.Controllers;

public class HomeController(
    DashboardQueryService dashboard,
    IAuthorizationService authorizationService) : Controller
{
    [Authorize(Policy = AppPolicies.ViewDashboard)]
    public async Task<IActionResult> Index(CancellationToken cancellationToken)
    {
        var operational = await dashboard.GetOperationalDashboardAsync(cancellationToken);
        var analyticsAccess = await authorizationService.AuthorizeAsync(User, AppPolicies.ViewAnalytics);
        var financial = analyticsAccess.Succeeded
            ? await dashboard.GetFinancialAnalyticsAsync(cancellationToken)
            : null;

        return View(new DashboardViewModel
        {
            ActiveProductCount = operational.ActiveProductCount,
            ActiveSupplierCount = operational.ActiveSupplierCount,
            ProductsWithStockCount = operational.ProductsWithStockCount,
            LowStockProductCount = operational.LowStockProductCount,
            InventoryOverview = operational.InventoryOverview,
            LowStockProducts = operational.LowStockProducts,
            FinancialAnalytics = financial
        });
    }

    public IActionResult Privacy()
    {
        return View();
    }

    [AllowAnonymous]
    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
    public IActionResult Error()
    {
        return View(new ErrorViewModel { RequestId = Activity.Current?.Id ?? HttpContext.TraceIdentifier });
    }
}
