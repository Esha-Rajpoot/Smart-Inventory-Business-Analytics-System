using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using smart_inventory.Authorization;
using smart_inventory.Configuration;
using smart_inventory.Services.Dashboard;
using smart_inventory.Services.Reports;
using smart_inventory.Services.Alerts;
using smart_inventory.ViewModels.Analytics;

namespace smart_inventory.Controllers;

[Authorize]
public class WorkspaceController : Controller
{
    private static readonly HashSet<string> AvailableSections = new(StringComparer.OrdinalIgnoreCase)
    {
        "Products", "Categories", "Suppliers", "Purchases", "Sales", "Inventory",
        "Alerts", "Analytics", "Reports", "User Management", "Settings"
    };

    private static readonly IReadOnlyDictionary<string, string> SectionPolicies =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["Products"] = AppPolicies.ViewProducts,
            ["Categories"] = AppPolicies.ManageCatalog,
            ["Suppliers"] = AppPolicies.ManageCatalog,
            ["Purchases"] = AppPolicies.ManagePurchases,
            ["Sales"] = AppPolicies.RecordSales,
            ["Inventory"] = AppPolicies.ViewInventory,
            ["Alerts"] = AppPolicies.ViewInventory,
            ["Analytics"] = AppPolicies.ViewAnalytics,
            ["Reports"] = AppPolicies.ViewAnalytics,
            ["User Management"] = AppPolicies.ManageUsers,
            ["Settings"] = AppPolicies.ManageApplication
        };

    private readonly IAuthorizationService _authorizationService;
    private readonly DashboardQueryService _dashboardQueryService;
    private readonly ReportsQueryService _reportsQueryService;
    private readonly AlertsQueryService _alertsQueryService;

    public WorkspaceController(
        IAuthorizationService authorizationService,
        DashboardQueryService dashboardQueryService,
        ReportsQueryService reportsQueryService,
        AlertsQueryService alertsQueryService)
    {
        _authorizationService = authorizationService;
        _dashboardQueryService = dashboardQueryService;
        _reportsQueryService = reportsQueryService;
        _alertsQueryService = alertsQueryService;
    }

    [HttpGet]
    public async Task<IActionResult> Placeholder(
        string section,
        DateOnly? salesFromDate,
        DateOnly? salesToDate,
        DateOnly? purchaseFromDate,
        DateOnly? purchaseToDate)
    {
        if (string.IsNullOrWhiteSpace(section) || !AvailableSections.Contains(section) ||
            !SectionPolicies.TryGetValue(section, out var requiredPolicy))
        {
            return NotFound();
        }

        var authorization = await _authorizationService.AuthorizeAsync(User, requiredPolicy);
        if (!authorization.Succeeded)
        {
            return Forbid();
        }

        var title = AvailableSections.First(item => item.Equals(section, StringComparison.OrdinalIgnoreCase));
        ViewData["Title"] = title;
        ViewData["Section"] = title;

        if (title.Equals("Analytics", StringComparison.OrdinalIgnoreCase))
        {
            var analytics = await _dashboardQueryService.GetAnalyticsAsync(HttpContext.RequestAborted);
            return View("Analytics", analytics);
        }

        if (title.Equals("Alerts", StringComparison.OrdinalIgnoreCase))
        {
            var alerts = await _alertsQueryService.GetAlertsAsync(HttpContext.RequestAborted);
            return View("Alerts", alerts);
        }

        if (title.Equals("Reports", StringComparison.OrdinalIgnoreCase))
        {
            var reports = await _reportsQueryService.GetReportsAsync(
                salesFromDate,
                salesToDate,
                purchaseFromDate,
                purchaseToDate,
                HttpContext.RequestAborted);
            return View("Reports", reports);
        }

        return View("Placeholder", title);
    }
}
