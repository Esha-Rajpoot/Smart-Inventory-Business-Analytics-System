using System.Net;
using System.Net.Mail;
using smart_inventory.Configuration;

namespace smart_inventory.Services.Email;

public sealed class SystemSmtpTransport : ISmtpTransport
{
    public async Task SendAsync(MailMessage message, EmailSmtpOptions options, CancellationToken cancellationToken)
    {
        using var client = new SmtpClient(options.Host, options.Port)
        {
            EnableSsl = options.UseSsl,
            UseDefaultCredentials = false,
            Credentials = new NetworkCredential(options.UserName, options.Password),
            DeliveryMethod = SmtpDeliveryMethod.Network
        };

        await client.SendMailAsync(message, cancellationToken);
    }
}
