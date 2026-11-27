using System.Security.Claims;
using HospitalManagementSystem.Data;
using HospitalManagementSystem.Models;

namespace HospitalManagementSystem.Services;

public class AuditService(IServiceScopeFactory scopes, IHttpContextAccessor context, TimeProvider time)
{
    public async Task RecordAsync(string action, string entityType, string entityId,
        string outcome = "Success", string? actorUserId = null)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        db.AuditEvents.Add(new AuditEvent
        {
            ActorUserId = actorUserId ?? context.HttpContext?.User.FindFirstValue(ClaimTypes.NameIdentifier),
            Action = action, EntityType = entityType, EntityId = entityId, Outcome = outcome,
            OccurredAt = time.GetUtcNow()
        });
        await db.SaveChangesAsync();
    }
}

