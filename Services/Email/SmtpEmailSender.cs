using System.Net.Mail;
using Microsoft.Extensions.Options;
using smart_inventory.Configuration;

namespace smart_inventory.Services.Email;

public sealed class SmtpEmailSender(
    IOptions<EmailSmtpOptions> options,
    ISmtpTransport smtpTransport,
    ILogger<SmtpEmailSender> logger) : IEmailSender
{
    private readonly EmailSmtpOptions _options = options.Value;

    public async Task<bool> SendVerificationCodeAsync(
        string email,
        string fullName,
        string oneTimeCode,
        CancellationToken cancellationToken = default)
    {
        var configurationErrors = _options.GetValidationErrors();
        if (configurationErrors.Count > 0)
        {
            logger.LogWarning("SMTP delivery is unavailable. Invalid settings: {Settings}.",
                string.Join(", ", configurationErrors.Select(error => error.Split(' ')[0])));
            return false;
        }

        try
        {
            using var message = new MailMessage
            {
                From = new MailAddress(_options.FromAddress, _options.FromName),
                Subject = "Your Smart Inventory verification code",
                Body = $"Hello {fullName},\r\n\r\nYour verification code is {oneTimeCode}. " +
                       "It expires in 10 minutes and can only be used once.\r\n\r\n" +
                       "If you did not request this code, you can ignore this email.",
                IsBodyHtml = false
            };
            message.To.Add(new MailAddress(email));

            await smtpTransport.SendAsync(message, _options, cancellationToken);
            return true;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            logger.LogWarning("Verification email delivery failed ({FailureType}).", exception.GetType().Name);
            return false;
        }
    }
}
