using System.ComponentModel.DataAnnotations;

namespace smart_inventory.ViewModels.Account;

public sealed class VerifyEmailViewModel
{
    [Required]
    public string UserId { get; set; } = string.Empty;

    [Required, RegularExpression("^\\d{6}$", ErrorMessage = "Enter the six-digit code from your email.")]
    [Display(Name = "Verification code")]
    public string Code { get; set; } = string.Empty;
}
