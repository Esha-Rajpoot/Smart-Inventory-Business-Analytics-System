namespace smart_inventory.Services.Identity;

public enum OtpVerificationStatus
{
    Verified,
    Invalid,
    Expired,
    AttemptsExceeded,
    NotFound,
    AlreadyVerified
}
