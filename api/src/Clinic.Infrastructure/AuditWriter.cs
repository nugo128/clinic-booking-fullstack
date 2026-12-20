using System.Diagnostics;

namespace Clinic.Infrastructure;

/// <summary>Who did it: a staff member, or null for the system (reminder job, seeding).</summary>
public sealed record AuditActor(string Id, string Email, string Role);

/// <summary>Appends audit entries inside the same unit of work as the change they describe.</summary>
public static class AuditWriter
{
    public static void Append(ClinicData d, ClinicClock clock, AuditActor? actor, string action, string entityType, string? entityId,
        string summary, Dictionary<string, AuditChange>? changes = null, string? ip = null)
    {
        ArgumentNullException.ThrowIfNull(d);
        ArgumentNullException.ThrowIfNull(clock);
        d.Audit.Add(new AuditRecord
        {
            Id = d.Next.Audit++,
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
