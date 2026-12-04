namespace smart_inventory.Services.Identity;

public enum OtpSendStatus
{
    Sent,
    NotConfigured,
    RateLimited,
    NotEligible
}
