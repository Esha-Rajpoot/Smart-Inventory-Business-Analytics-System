using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using smart_inventory.Authorization;
using smart_inventory.Configuration;
using smart_inventory.Data;
using smart_inventory.Models.Identity;
using smart_inventory.Services.Catalog;
using smart_inventory.Services.Email;
using smart_inventory.Services.Inventory;
using smart_inventory.Services.Identity;
using smart_inventory.Services.Suppliers;
using smart_inventory.Services.Purchases;
using smart_inventory.Services.Sales;
using smart_inventory.Services.Dashboard;
using smart_inventory.Services.Alerts;
using smart_inventory.Services.Reports;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllersWithViews(options =>
    options.Filters.Add(new AutoValidateAntiforgeryTokenAttribute()));

var connectionString = builder.Configuration.GetConnectionString("DefaultConnection");
builder.Services.AddDbContext<ApplicationDbContext>(options =>
    options.UseSqlServer(string.IsNullOrWhiteSpace(connectionString)
        ? throw new InvalidOperationException("ConnectionStrings:DefaultConnection must be configured for the active environment.")
        : connectionString));

builder.Services
    .AddIdentity<ApplicationUser, IdentityRole>(options =>
    {
        options.User.RequireUniqueEmail = true;
        options.SignIn.RequireConfirmedEmail = true;
        options.Lockout.AllowedForNewUsers = true;
        options.Lockout.MaxFailedAccessAttempts = 5;
        options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
        options.Password.RequiredLength = 12;
        options.Password.RequireDigit = true;
        options.Password.RequireLowercase = true;
        options.Password.RequireUppercase = true;
        options.Password.RequireNonAlphanumeric = true;
    })
    .AddEntityFrameworkStores<ApplicationDbContext>()
    .AddDefaultTokenProviders();

builder.Services.AddScoped<IUserClaimsPrincipalFactory<ApplicationUser>, ApplicationUserClaimsPrincipalFactory>();
builder.Services.AddScoped<IAuthorizationHandler, ApprovedStaffAuthorizationHandler>();
builder.Services.ConfigureApplicationCookie(options =>
{
    options.Cookie.Name = ".SmartInventory.Auth";
    options.Cookie.HttpOnly = true;
    options.Cookie.SameSite = SameSiteMode.Lax;
    options.Cookie.SecurePolicy = builder.Environment.IsDevelopment()
        ? CookieSecurePolicy.SameAsRequest
        : CookieSecurePolicy.Always;
    options.LoginPath = "/Account/Login";
    options.AccessDeniedPath = "/Account/AccessDenied";
    options.ExpireTimeSpan = TimeSpan.FromHours(8);
    options.SlidingExpiration = true;
});
builder.Services.Configure<SecurityStampValidatorOptions>(options =>
    options.ValidationInterval = TimeSpan.Zero);

builder.Services.AddAuthorization(options =>
{
    var allRoles = new[] { AppRoleNames.SuperAdmin, AppRoleNames.Admin, AppRoleNames.Staff };
    var administrators = new[] { AppRoleNames.SuperAdmin, AppRoleNames.Admin };
    var approvedStaffRequirement = new ApprovedStaffRequirement();

    options.DefaultPolicy = new AuthorizationPolicyBuilder()
        .RequireAuthenticatedUser()
        .AddRequirements(approvedStaffRequirement)
        .Build();

    options.FallbackPolicy = new AuthorizationPolicyBuilder()
        .RequireAuthenticatedUser()
        .AddRequirements(approvedStaffRequirement)
        .Build();

    options.AddPolicy(AppPolicies.ViewDashboard, policy => policy.RequireRole(allRoles).AddRequirements(approvedStaffRequirement));
    options.AddPolicy(AppPolicies.ViewProducts, policy => policy.RequireRole(allRoles).AddRequirements(approvedStaffRequirement));
    options.AddPolicy(AppPolicies.ManageCatalog, policy => policy.RequireRole(administrators).AddRequirements(approvedStaffRequirement));
    options.AddPolicy(AppPolicies.ManagePurchases, policy => policy.RequireRole(administrators).AddRequirements(approvedStaffRequirement));
    options.AddPolicy(AppPolicies.ViewInventory, policy => policy.RequireRole(allRoles).AddRequirements(approvedStaffRequirement));
    options.AddPolicy(AppPolicies.RecordSales, policy => policy.RequireRole(allRoles).AddRequirements(approvedStaffRequirement));
    options.AddPolicy(AppPolicies.ViewAlerts, policy => policy.RequireRole(allRoles).AddRequirements(approvedStaffRequirement));
    options.AddPolicy(AppPolicies.ViewAnalytics, policy => policy.RequireRole(administrators).AddRequirements(approvedStaffRequirement));
    options.AddPolicy(AppPolicies.ManageUsers, policy => policy.RequireRole(AppRoleNames.SuperAdmin).AddRequirements(approvedStaffRequirement));
    options.AddPolicy(AppPolicies.ManageApplication, policy => policy.RequireRole(AppRoleNames.SuperAdmin).AddRequirements(approvedStaffRequirement));
    options.AddPolicy(AppPolicies.ManageStaffApprovals, policy =>
        policy.RequireRole(administrators).AddRequirements(approvedStaffRequirement));
});

builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy("AuthenticationPosts", context =>
        RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: context.Connection.RemoteIpAddress?.ToString() ?? "unknown-client",
            factory: _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 20,
                Window = TimeSpan.FromMinutes(5),
                QueueLimit = 0,
                AutoReplenishment = true
            }));
});

builder.Services.Configure<EmailSmtpOptions>(builder.Configuration.GetSection(EmailSmtpOptions.SectionName));
builder.Services.AddSingleton<TimeProvider>(TimeProvider.System);
builder.Services.AddSingleton<ISmtpTransport, SystemSmtpTransport>();
builder.Services.AddScoped<IEmailSender, SmtpEmailSender>();
builder.Services.AddScoped<OtpService>();
builder.Services.AddScoped<StaffApprovalService>();
builder.Services.AddScoped<IdentityBootstrapper>();
builder.Services.AddScoped<CatalogManagementService>();
builder.Services.AddScoped<SupplierManagementService>();
builder.Services.AddScoped<PurchaseManagementService>();
builder.Services.AddScoped<InventoryQueryService>();
builder.Services.AddScoped<SalesManagementService>();
builder.Services.AddScoped<DashboardQueryService>();
builder.Services.AddScoped<ReportsQueryService>();
builder.Services.AddScoped<AlertsQueryService>();
if (!builder.Environment.IsEnvironment("Testing"))
{
    builder.Services.AddHostedService<IdentityRoleSeederHostedService>();
}

var app = builder.Build();

if (args.Contains("--initialize-super-admin", StringComparer.Ordinal))
{
    await using var startupScope = app.Services.CreateAsyncScope();
    var identityBootstrapper = startupScope.ServiceProvider.GetRequiredService<IdentityBootstrapper>();
    var setup = await identityBootstrapper.InitializeFirstSuperAdminAsync(app.Configuration);
    Console.WriteLine(setup.Message);
    if (!setup.Succeeded)
    {
        Environment.ExitCode = 1;
    }
    return;
}

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Home/Error");
    app.UseHsts();
}

app.UseHttpsRedirection();
app.UseRouting();
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();

app.MapStaticAssets().AllowAnonymous();
app.MapControllerRoute(
        name: "default",
        pattern: "{controller=Home}/{action=Index}/{id?}")
    .WithStaticAssets();

app.Run();

public partial class Program;
