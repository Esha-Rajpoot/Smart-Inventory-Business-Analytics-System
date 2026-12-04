using System.Data;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using smart_inventory.Configuration;
using smart_inventory.Data;
using smart_inventory.Models.Entities;
using smart_inventory.Models.Identity;
using smart_inventory.Services.Email;

namespace smart_inventory.Services.Identity;

public sealed class OtpService(
    ApplicationDbContext db,
    IPasswordHasher<ApplicationUser> passwordHasher,
    IEmailSender emailSender,
    IOptions<EmailSmtpOptions> emailOptions,
    TimeProvider timeProvider)
{
    private static readonly TimeSpan OtpLifetime = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan ResendCooldown = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan SendWindow = TimeSpan.FromHours(1);
    private const int MaxSendsPerWindow = 5;
    private const int MaxFailedAttempts = 5;

    public async Task<OtpSendStatus> SendAsync(
        ApplicationUser user,
        CancellationToken cancellationToken = default)
    {
        if (user.EmailConfirmed || user.IsActive || string.IsNullOrWhiteSpace(user.Email))
        {
            return OtpSendStatus.NotEligible;
        }

        if (!emailOptions.Value.IsConfigured)
        {
            return OtpSendStatus.NotConfigured;
        }

        var now = timeProvider.GetUtcNow();
        var code = RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6");
        var codeHash = passwordHasher.HashPassword(user, code);
        long otpId;

        await using (var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken))
        {
            var recentOtps = await db.EmailVerificationOtps
                .Where(otp => otp.UserId == user.Id && otp.CreatedAt >= now - SendWindow)
                .OrderByDescending(otp => otp.CreatedAt)
                .ToListAsync(cancellationToken);

            if (recentOtps.Count >= MaxSendsPerWindow ||
                recentOtps.FirstOrDefault() is { } latest && latest.CreatedAt > now - ResendCooldown)
            {
                return OtpSendStatus.RateLimited;
            }

            var previousOtps = await db.EmailVerificationOtps
                .Where(otp => otp.UserId == user.Id && !otp.IsUsed)
                .ToListAsync(cancellationToken);
            foreach (var previousOtp in previousOtps)
            {
                previousOtp.IsUsed = true;
            }

            var otp = new EmailVerificationOtp
            {
                UserId = user.Id,
                OtpHash = codeHash,
                ExpiresAt = now.Add(OtpLifetime),
                CreatedAt = now,
                IsUsed = false,
                FailedAttempts = 0
            };
            db.EmailVerificationOtps.Add(otp);
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            otpId = otp.OtpId;
        }

        var sent = await emailSender.SendVerificationCodeAsync(user.Email!, user.FullName, code, cancellationToken);
        if (sent)
        {
            return OtpSendStatus.Sent;
        }

        var failedOtp = await db.EmailVerificationOtps.SingleOrDefaultAsync(otp => otp.OtpId == otpId, cancellationToken);
        if (failedOtp is not null)
        {
            failedOtp.IsUsed = true;
            await db.SaveChangesAsync(cancellationToken);
        }

        return OtpSendStatus.NotConfigured;
    }

    public async Task<OtpVerificationStatus> VerifyAsync(
        string userId,
        string submittedCode,
        UserManager<ApplicationUser> userManager,
        CancellationToken cancellationToken = default)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);

        var user = await userManager.FindByIdAsync(userId);
        if (user is null)
        {
            return OtpVerificationStatus.NotFound;
        }

        if (user.EmailConfirmed || user.IsActive)
        {
            return OtpVerificationStatus.AlreadyVerified;
        }

        var otp = await db.EmailVerificationOtps
            .Where(item => item.UserId == userId && !item.IsUsed)
            .OrderByDescending(item => item.CreatedAt)
            .FirstOrDefaultAsync(cancellationToken);

        if (otp is null)
        {
            return OtpVerificationStatus.NotFound;
        }

        var now = timeProvider.GetUtcNow();
        if (otp.ExpiresAt <= now)
        {
            otp.IsUsed = true;
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return OtpVerificationStatus.Expired;
        }

        if (otp.FailedAttempts >= MaxFailedAttempts)
        {
            otp.IsUsed = true;
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return OtpVerificationStatus.AttemptsExceeded;
        }

        var verification = passwordHasher.VerifyHashedPassword(user, otp.OtpHash, submittedCode);
        if (verification == PasswordVerificationResult.Failed)
        {
            otp.FailedAttempts++;
            var attemptsExceeded = otp.FailedAttempts >= MaxFailedAttempts;
            if (attemptsExceeded)
            {
                otp.IsUsed = true;
            }
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return attemptsExceeded ? OtpVerificationStatus.AttemptsExceeded : OtpVerificationStatus.Invalid;
        }

        otp.IsUsed = true;
        user.EmailConfirmed = true;
        var updateResult = await userManager.UpdateAsync(user);
        if (!updateResult.Succeeded)
        {
            throw new InvalidOperationException("Could not activate the verified account.");
        }

        var remainingOtps = await db.EmailVerificationOtps
            .Where(item => item.UserId == userId && !item.IsUsed)
            .ToListAsync(cancellationToken);
        foreach (var remainingOtp in remainingOtps)
        {
            remainingOtp.IsUsed = true;
        }

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return OtpVerificationStatus.Verified;
    }
}
