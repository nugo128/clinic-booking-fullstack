using Clinic.Domain;

namespace Clinic.Infrastructure;

// Persistence model; times are clinic-local.

public sealed class UserRecord
{
    public required string Id { get; init; }
    public required string Email { get; init; }
    public required string DisplayName { get; init; }
    public required StaffRole Role { get; init; }
    public string? DoctorId { get; init; }
    public required string PasswordHash { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime? LastLoginAt { get; set; }
}

public sealed class ClientRecord
{
    public int Id { get; set; }
    public required string FirstName { get; set; }
    public required string LastName { get; set; }
    /// <summary>Display form, e.g. "(415) 555-0123".</summary>
    public required string Phone { get; set; }
    public required string PhoneDigits { get; set; }
    public string Email { get; set; } = "";
    public int? BirthYear { get; set; }
    /// <summary>Lower-case, accent-free "first last" for search.</summary>
    public required string SearchKey { get; set; }
    public DateOnly CreatedAt { get; set; }
}

public sealed class AppointmentRecord
{
    public int Id { get; set; }
    public int ClientId { get; set; }
    public required string DoctorId { get; set; }
    public required string ServiceId { get; set; }
    public DateOnly Date { get; set; }
    public int StartMin { get; set; }
    public int DurationMin { get; set; }
    public int PriceCents { get; set; }
    public AppointmentStatus Status { get; set; }
    public string Notes { get; set; } = "";
    public int? ArrivedAtMin { get; set; }
    /// <summary>Optimistic-concurrency token; every change increments it.</summary>
    public int Version { get; set; } = 1;
    public DateTime CreatedAt { get; set; }
    public string CreatedBy { get; set; } = "system";
    public DateTime UpdatedAt { get; set; }
    public string UpdatedBy { get; set; } = "system";

    public RuleAppointment ToRule() => new(Id, ClientId, DoctorId, Date, StartMin, DurationMin, Status);
}

public enum ReminderState { Pending, Sending, Sent, Failed }

public sealed class ReminderRecord
{
    public int Id { get; set; }
    public int AppointmentId { get; set; }
    public string Channel { get; set; } = "sms";
    public ReminderState Status { get; set; }
    /// <summary>Next try, clinic-local; moves forward after a transient failure.</summary>
    public DateTime ScheduledAt { get; set; }
    public int Attempts { get; set; }
    /// <summary>Claim lease: a dispatcher owns the row until then (safe with several API instances).</summary>
    public DateTime? LockedUntil { get; set; }
    public DateTime? SentAt { get; set; }
    public DateTime? AttemptedAt { get; set; }
    public string? Error { get; set; }
    public string? ProviderMessageId { get; set; }
    /// <summary>Frozen when sent, so later edits don't rewrite history.</summary>
    public string? MessageText { get; set; }
}

public sealed class AuditRecord
{
    public long Id { get; set; }
    public DateTimeOffset At { get; set; }
    public string? ActorUserId { get; set; }
    public required string ActorEmail { get; set; }
    public required string ActorRole { get; set; }
    public required string Action { get; set; }
    public required string EntityType { get; set; }
    public string? EntityId { get; set; }
    public required string Summary { get; set; }
    public Dictionary<string, AuditChange>? Changes { get; set; }
    public string? Ip { get; set; }
    public string? TraceId { get; set; }
}

public sealed record AuditChange(string? From, string? To);

public sealed class IdCounters
{
    public int Client { get; set; } = 1;
    public int Appointment { get; set; } = 1;
    public int Reminder { get; set; } = 1;
    public long Audit { get; set; } = 1;
}

/// <summary>The whole clinic database for the JSON-file store.</summary>
public sealed class ClinicData
{
    public int SchemaVersion { get; set; } = 1;
    public DateOnly? SeededFor { get; set; }
    public List<UserRecord> Users { get; set; } = [];
    public List<ClientRecord> Clients { get; set; } = [];
    public List<AppointmentRecord> Appointments { get; set; } = [];
    public List<ReminderRecord> Reminders { get; set; } = [];
    /// <summary>Append-only: the store exposes no way to change or remove entries (demo reset rebuilds the whole database).</summary>
    public List<AuditRecord> Audit { get; set; } = [];
    public IdCounters Next { get; set; } = new();
}
