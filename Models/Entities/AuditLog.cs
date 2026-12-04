using System.ComponentModel.DataAnnotations;
using smart_inventory.Models.Identity;

namespace smart_inventory.Models.Entities;

public class AuditLog
{
    public long AuditId { get; set; }

    [Required, StringLength(450)]
    public string UserId { get; set; } = string.Empty;

    [Required, StringLength(100)]
    public string EntityName { get; set; } = string.Empty;

    [Required, StringLength(100)]
    public string RecordId { get; set; } = string.Empty;

    [Required, StringLength(50)]
    public string Action { get; set; } = string.Empty;

    public string? OldValues { get; set; }
    public string? NewValues { get; set; }
    public DateTimeOffset ChangedAt { get; set; } = DateTimeOffset.UtcNow;

    public ApplicationUser User { get; set; } = null!;
}
