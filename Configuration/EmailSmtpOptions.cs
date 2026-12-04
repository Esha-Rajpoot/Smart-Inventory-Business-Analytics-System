namespace smart_inventory.Configuration;

public sealed class EmailSmtpOptions
{
    public const string SectionName = "EmailSmtp";

    public string Host { get; set; } = string.Empty;
    public int Port { get; set; } = 587;
    public string UserName { get; set; } = string.Empty;
    public string Password { get; set; } = string.Empty;
    public string FromAddress { get; set; } = string.Empty;
    public string FromName { get; set; } = "Smart Inventory";
    public bool UseSsl { get; set; } = true;

    public bool IsConfigured => GetValidationErrors().Count == 0;

    public IReadOnlyList<string> GetValidationErrors()
    {
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(Host)) errors.Add("Host is required.");
        if (Port is <= 0 or > 65535) errors.Add("Port must be between 1 and 65535.");
        if (string.IsNullOrWhiteSpace(UserName)) errors.Add("UserName is required.");
        if (string.IsNullOrWhiteSpace(Password)) errors.Add("Password is required.");
        if (string.IsNullOrWhiteSpace(FromName)) errors.Add("FromName is required.");
        if (!IsValidEmail(FromAddress)) errors.Add("FromAddress must be a valid email address.");
        if (!UseSsl) errors.Add("TLS must be enabled for SMTP delivery.");
        return errors;
    }

    private static bool IsValidEmail(string address)
    {
        if (string.IsNullOrWhiteSpace(address)) return false;

        try
        {
            return new System.Net.Mail.MailAddress(address).Address.Equals(address, StringComparison.OrdinalIgnoreCase);
        }
        catch (FormatException)
        {
            return false;
        }
    }
}
