namespace smart_inventory.Services.Email;

public interface IEmailSender
{
    Task<bool> SendVerificationCodeAsync(
        string email,
        string fullName,
        string oneTimeCode,
        CancellationToken cancellationToken = default);
}
