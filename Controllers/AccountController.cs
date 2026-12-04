using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using smart_inventory.Configuration;
using smart_inventory.Data;
using smart_inventory.Models.Identity;
using smart_inventory.Services.Identity;
using smart_inventory.ViewModels.Account;

namespace smart_inventory.Controllers;

public class AccountController(
    UserManager<ApplicationUser> userManager,
    SignInManager<ApplicationUser> signInManager,
    ApplicationDbContext db,
    OtpService otpService) : Controller
{
    [AllowAnonymous]
    [HttpGet]
    public IActionResult Login(string? returnUrl = null)
    {
        if (User.Identity?.IsAuthenticated == true)
        {
            return RedirectToAction("Index", "Home");
        }

        return View(new LoginViewModel { ReturnUrl = returnUrl });
    }

    [AllowAnonymous]
    [HttpPost]
    [ValidateAntiForgeryToken]
    [EnableRateLimiting("AuthenticationPosts")]
    public async Task<IActionResult> Login(LoginViewModel model)
    {
        if (!ModelState.IsValid)
        {
            return View(model);
        }

        var user = await userManager.FindByEmailAsync(model.Email.Trim());
        if (user is null)
        {
            ModelState.AddModelError(string.Empty, "The email or password is incorrect.");
            return View(model);
        }

        if (!user.EmailConfirmed)
        {
            ModelState.AddModelError(string.Empty, "Verify your email before signing in.");
            return View(model);
        }

        var roles = await userManager.GetRolesAsync(user);
        var isStaffOnly = roles.Contains(AppRoleNames.Staff, StringComparer.Ordinal) &&
                          !roles.Contains(AppRoleNames.Admin, StringComparer.Ordinal) &&
                          !roles.Contains(AppRoleNames.SuperAdmin, StringComparer.Ordinal);
        if (isStaffOnly && user.ApprovalStatus != StaffApprovalStatus.Approved)
        {
            ModelState.AddModelError(string.Empty, user.ApprovalStatus switch
            {
                StaffApprovalStatus.Rejected => "This Staff application was not approved. Contact an administrator for help.",
                _ => "Your email is verified. Your Staff account is waiting for administrator approval."
            });
            return View(model);
        }

        if (!user.IsActive)
        {
            ModelState.AddModelError(string.Empty, "This account is inactive. Contact a Super Admin for help.");
            return View(model);
        }

        var result = await signInManager.PasswordSignInAsync(
            user,
            model.Password,
            model.RememberMe,
            lockoutOnFailure: true);

        if (result.Succeeded)
        {
            if (!string.IsNullOrWhiteSpace(model.ReturnUrl) && Url.IsLocalUrl(model.ReturnUrl))
            {
                return LocalRedirect(model.ReturnUrl);
            }

            return RedirectToAction("Index", "Home");
        }

        ModelState.AddModelError(
            string.Empty,
            result.IsLockedOut
                ? "Too many unsuccessful attempts. Try again in 15 minutes."
                : "The email or password is incorrect.");
        return View(model);
    }

    [AllowAnonymous]
    [HttpGet]
    public IActionResult Register()
    {
        if (User.Identity?.IsAuthenticated == true)
        {
            return RedirectToAction("Index", "Home");
        }

        return View(new RegisterViewModel());
    }

    [AllowAnonymous]
    [HttpPost]
    [ValidateAntiForgeryToken]
    [EnableRateLimiting("AuthenticationPosts")]
    public async Task<IActionResult> Register(RegisterViewModel model, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            return View(model);
        }

        var email = model.Email.Trim();
        if (await userManager.FindByEmailAsync(email) is not null)
        {
            ModelState.AddModelError(nameof(model.Email), "An account with this email already exists.");
            return View(model);
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var user = new ApplicationUser
        {
            UserName = email,
            Email = email,
            FullName = model.FullName.Trim(),
            EmailConfirmed = false,
            IsActive = false,
            ApprovalStatus = StaffApprovalStatus.Pending,
            CreatedAt = DateTimeOffset.UtcNow
        };

        var createResult = await userManager.CreateAsync(user, model.Password);
        if (!createResult.Succeeded)
        {
            await transaction.RollbackAsync(cancellationToken);
            AddIdentityErrors(createResult);
            return View(model);
        }

        var roleResult = await userManager.AddToRoleAsync(user, AppRoleNames.Staff);
        if (!roleResult.Succeeded)
        {
            await transaction.RollbackAsync(cancellationToken);
            ModelState.AddModelError(string.Empty, "Registration is temporarily unavailable. Please try again later.");
            return View(model);
        }

        await transaction.CommitAsync(cancellationToken);
        var sendStatus = await otpService.SendAsync(user, cancellationToken);
        TempData[sendStatus == OtpSendStatus.Sent ? "StatusMessage" : "ErrorMessage"] =
            SendStatusMessage(sendStatus);
        return RedirectToAction(nameof(VerifyEmail), new { userId = user.Id });
    }

    [AllowAnonymous]
    [HttpGet]
    public async Task<IActionResult> VerifyEmail(string userId)
    {
        var user = await userManager.FindByIdAsync(userId);
        if (user is null || user.EmailConfirmed)
        {
            return RedirectToAction(nameof(Login));
        }

        return View(new VerifyEmailViewModel { UserId = user.Id });
    }

    [AllowAnonymous]
    [HttpPost]
    [ValidateAntiForgeryToken]
    [EnableRateLimiting("AuthenticationPosts")]
    public async Task<IActionResult> VerifyEmail(VerifyEmailViewModel model, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            return View(model);
        }

        var result = await otpService.VerifyAsync(model.UserId, model.Code, userManager, cancellationToken);
        switch (result)
        {
            case OtpVerificationStatus.Verified:
                TempData["StatusMessage"] = "Email verification was successful. Your Staff account is pending Admin or Super Admin approval. You cannot access the protected application until it is approved.";
                return RedirectToAction(nameof(Login));
            case OtpVerificationStatus.Expired:
                ModelState.AddModelError(string.Empty, "That code has expired. Request a new code and try again.");
                break;
            case OtpVerificationStatus.AttemptsExceeded:
                ModelState.AddModelError(string.Empty, "That code has reached its attempt limit. Request a new code.");
                break;
            case OtpVerificationStatus.AlreadyVerified:
                TempData["StatusMessage"] = "This email is already verified. Your Staff account must still be approved by an Admin or Super Admin before you can access the protected application.";
                return RedirectToAction(nameof(Login));
            default:
                ModelState.AddModelError(string.Empty, "That code is invalid or no longer available.");
                break;
        }

        return View(model);
    }

    [AllowAnonymous]
    [HttpPost]
    [ValidateAntiForgeryToken]
    [EnableRateLimiting("AuthenticationPosts")]
    public async Task<IActionResult> ResendVerification(string userId, CancellationToken cancellationToken)
    {
        var user = await userManager.FindByIdAsync(userId);
        var status = user is null
            ? OtpSendStatus.NotEligible
            : await otpService.SendAsync(user, cancellationToken);

        TempData[status == OtpSendStatus.Sent ? "StatusMessage" : "ErrorMessage"] = SendStatusMessage(status);
        return RedirectToAction(nameof(VerifyEmail), new { userId });
    }

    [Authorize]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Logout()
    {
        await signInManager.SignOutAsync();
        return RedirectToAction(nameof(Login));
    }

    [AllowAnonymous]
    [HttpGet]
    public IActionResult AccessDenied() => View();

    private void AddIdentityErrors(IdentityResult result)
    {
        foreach (var error in result.Errors)
        {
            if (error.Code is "DuplicateEmail" or "DuplicateUserName")
            {
                ModelState.AddModelError(nameof(RegisterViewModel.Email), "An account with this email already exists.");
            }
            else if (error.Code.StartsWith("Password", StringComparison.Ordinal))
            {
                ModelState.AddModelError(nameof(RegisterViewModel.Password), error.Description);
            }
            else
            {
                ModelState.AddModelError(string.Empty, "Registration could not be completed. Check the entries and try again.");
            }
        }
    }

    private static string SendStatusMessage(OtpSendStatus status) => status switch
    {
        OtpSendStatus.Sent => "A six-digit verification code was sent to your email. It expires in 10 minutes.",
        OtpSendStatus.NotConfigured => "Email delivery is not configured or failed. No email was sent. Ask the administrator to configure SMTP, then request a new code.",
        OtpSendStatus.RateLimited => "A code was sent recently or the resend limit was reached. Wait before requesting another code.",
        _ => "This verification request is not available. If the account exists, it may already be active."
    };
}
