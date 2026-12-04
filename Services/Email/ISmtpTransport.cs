using System.Net.Mail;
using smart_inventory.Configuration;

namespace smart_inventory.Services.Email;

public interface ISmtpTransport
{
    Task SendAsync(MailMessage message, EmailSmtpOptions options, CancellationToken cancellationToken);
}
