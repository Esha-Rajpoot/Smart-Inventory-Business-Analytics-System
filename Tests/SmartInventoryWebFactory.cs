using System.Collections.Concurrent;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using smart_inventory.Configuration;
using smart_inventory.Data;
using smart_inventory.Models.Identity;
using smart_inventory.Services.Email;

namespace SmartInventory.Authentication.Tests;

public sealed record SentVerificationCode(string Email, string Code);

public sealed class RecordingEmailSender : IEmailSender
{
    private readonly ConcurrentQueue<SentVerificationCode> _messages = new();

    public IReadOnlyCollection<SentVerificationCode> Messages => _messages.ToArray();
    public bool ShouldSucceed { get; set; } = true;

    public Task<bool> SendVerificationCodeAsync(
        string email,
        string fullName,
        string oneTimeCode,
        CancellationToken cancellationToken = default)
    {
        if (!ShouldSucceed)
        {
            return Task.FromResult(false);
        }

        _messages.Enqueue(new SentVerificationCode(email, oneTimeCode));
        return Task.FromResult(true);
    }
}

public sealed class SmartInventoryWebFactory : WebApplicationFactory<Program>
{
    private readonly string _databaseName = $"SmartInventoryAuthTests_{Guid.NewGuid():N}";

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.ConfigureTestServices(services =>
        {
            services.AddDataProtection().UseEphemeralDataProtectionProvider();
            services.RemoveAll<IDbContextOptionsConfiguration<ApplicationDbContext>>();
            services.RemoveAll<DbContextOptions<ApplicationDbContext>>();
            services.RemoveAll<ApplicationDbContext>();
            services.AddDbContext<ApplicationDbContext>(options =>
                options.UseInMemoryDatabase(_databaseName)
                    .ConfigureWarnings(warnings => warnings.Ignore(InMemoryEventId.TransactionIgnoredWarning)));

            services.RemoveAll<IEmailSender>();
            services.AddSingleton<RecordingEmailSender>();
            services.AddSingleton<IEmailSender>(provider => provider.GetRequiredService<RecordingEmailSender>());
            services.Configure<EmailSmtpOptions>(options =>
            {
                options.Host = "smtp.test.invalid";
                options.Port = 587;
                options.UserName = "test-only";
                options.Password = "fake-test-value";
                options.FromAddress = "noreply@example.test";
                options.FromName = "Test Sender";
                options.UseSsl = true;
            });
            services.AddSingleton<IHostedService, TestRoleSeederHostedService>();
        });
    }

    public HttpClient CreateHttpsClient() => CreateClient(new WebApplicationFactoryClientOptions
    {
        BaseAddress = new Uri("https://localhost"),
        HandleCookies = true,
        AllowAutoRedirect = false
    });

    public RecordingEmailSender EmailSender => Services.GetRequiredService<RecordingEmailSender>();

    public async Task<ApplicationUser?> FindUserAsync(string email)
    {
        await using var scope = Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        return await db.Users.SingleOrDefaultAsync(user => user.Email == email);
    }

    public async Task<T> InScopeAsync<T>(Func<ApplicationDbContext, IServiceProvider, Task<T>> operation)
    {
        await using var scope = Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        return await operation(db, scope.ServiceProvider);
    }
}

public sealed class TestRoleSeederHostedService(IServiceScopeFactory scopeFactory) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();
        foreach (var roleName in new[] { AppRoleNames.SuperAdmin, AppRoleNames.Admin, AppRoleNames.Staff })
        {
            if (!await roleManager.RoleExistsAsync(roleName))
            {
                var result = await roleManager.CreateAsync(new IdentityRole(roleName));
                if (!result.Succeeded)
                {
                    throw new InvalidOperationException($"Could not seed test role {roleName}.");
                }
            }
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
