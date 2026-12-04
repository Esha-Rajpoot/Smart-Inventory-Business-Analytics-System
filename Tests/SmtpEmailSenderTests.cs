using System.Net.Mail;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using smart_inventory.Configuration;
using smart_inventory.Services.Email;
using Xunit;

namespace SmartInventory.Authentication.Tests;

public sealed class SmtpEmailSenderTests
{
    [Fact]
    public async Task Sends_verification_email_through_configured_smtp_transport()
    {
        var transport = new RecordingSmtpTransport();
        var options = CreateValidOptions();
        var sender = new SmtpEmailSender(Options.Create(options), transport, NullLogger<SmtpEmailSender>.Instance);

        var sent = await sender.SendVerificationCodeAsync(
            "recipient@example.test", "Test Person", "012345", TestContext.Current.CancellationToken);

        Assert.True(sent);
        var email = Assert.IsType<RecordedSmtpEmail>(transport.Email);
        Assert.Equal("smtp.gmail.com", email.Host);
        Assert.Equal(587, email.Port);
        Assert.True(email.TlsEnabled);
        Assert.Equal("sender@gmail.com", email.FromAddress);
        Assert.Equal("recipient@example.test", email.Recipient);
        Assert.Contains("012345", email.Body);
        Assert.Contains("10 minutes", email.Body);
        Assert.DoesNotContain("app-password-test-only", email.Body);
    }

    [Fact]
    public async Task Reports_failure_when_smtp_transport_throws()
    {
        var transport = new RecordingSmtpTransport { Failure = new SmtpException("SMTP unavailable") };
        var sender = new SmtpEmailSender(
            Options.Create(CreateValidOptions()), transport, NullLogger<SmtpEmailSender>.Instance);

        var sent = await sender.SendVerificationCodeAsync(
            "recipient@example.test", "Test Person", "012345", TestContext.Current.CancellationToken);

        Assert.False(sent);
    }

    [Fact]
    public void Rejects_incomplete_or_insecure_smtp_configuration()
    {
        var options = new EmailSmtpOptions
        {
            Host = "smtp.gmail.com",
            Port = 587,
            UserName = "sender@gmail.com",
            FromName = "Smart Inventory",
            FromAddress = "not-an-email",
            UseSsl = false
        };

        Assert.False(options.IsConfigured);
        Assert.Contains(options.GetValidationErrors(), error => error.StartsWith("Password is required", StringComparison.Ordinal));
        Assert.Contains(options.GetValidationErrors(), error => error.StartsWith("FromAddress", StringComparison.Ordinal));
        Assert.Contains(options.GetValidationErrors(), error => error.StartsWith("TLS", StringComparison.Ordinal));
    }

    private static EmailSmtpOptions CreateValidOptions() => new()
    {
        Host = "smtp.gmail.com",
        Port = 587,
        UserName = "sender@gmail.com",
        Password = "app-password-test-only",
        FromAddress = "sender@gmail.com",
        FromName = "Smart Inventory",
        UseSsl = true
    };

    private sealed record RecordedSmtpEmail(
        string Host,
        int Port,
        bool TlsEnabled,
        string FromAddress,
        string Recipient,
        string Body);

    private sealed class RecordingSmtpTransport : ISmtpTransport
    {
        public RecordedSmtpEmail? Email { get; private set; }
        public Exception? Failure { get; init; }

        public Task SendAsync(MailMessage message, EmailSmtpOptions options, CancellationToken cancellationToken)
        {
            if (Failure is not null)
            {
                throw Failure;
            }

            Email = new RecordedSmtpEmail(
                options.Host,
                options.Port,
                options.UseSsl,
                message.From?.Address ?? string.Empty,
                message.To.Single().Address,
                message.Body);
            return Task.CompletedTask;
        }
    }
}
