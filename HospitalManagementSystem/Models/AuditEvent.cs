using System.ComponentModel.DataAnnotations;

namespace HospitalManagementSystem.Models;

// Audit metadata only: never store passwords, reset tokens, or clinical content here.
public class AuditEvent
{
    public long Id { get; set; }
    [MaxLength(450)] public string? ActorUserId { get; set; }
    [MaxLength(80)] public string Action { get; set; } = string.Empty;
    [MaxLength(80)] public string EntityType { get; set; } = string.Empty;
    [MaxLength(450)] public string EntityId { get; set; } = string.Empty;
    [MaxLength(40)] public string Outcome { get; set; } = "Success";
    public DateTimeOffset OccurredAt { get; set; } = DateTimeOffset.UtcNow;
}
