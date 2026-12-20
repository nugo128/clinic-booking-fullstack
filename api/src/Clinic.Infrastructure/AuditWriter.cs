using System.Diagnostics;

namespace Clinic.Infrastructure;

/// <summary>Who did it: a staff member, or null for the system (reminder job, seeding).</summary>
public sealed record AuditActor(string Id, string Email, string Role);

/// <summary>Adds audit entries to the same DbContext (and so the same SaveChanges / transaction) as the change they describe.</summary>
public static class AuditWriter
{
    public static void Append(ClinicDbContext db, ClinicClock clock, AuditActor? actor, string action, string entityType, string? entityId,
        string summary, Dictionary<string, AuditChange>? changes = null, string? ip = null)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(clock);
        db.AuditLog.Add(new AuditRecord
        {
            At = clock.UtcNow,
            ActorUserId = actor?.Id,
            ActorEmail = actor?.Email ?? "system",
            ActorRole = actor?.Role ?? "System",
            Action = action,
            EntityType = entityType,
            EntityId = entityId,
            Summary = summary,
            Changes = changes is { Count: > 0 } ? changes : null,
            Ip = ip,
            TraceId = Activity.Current?.TraceId.ToString(),
        });
    }
}
