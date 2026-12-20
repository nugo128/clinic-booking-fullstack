using Clinic.Domain;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Clinic.Infrastructure;

public sealed class DemoOptions
{
    /// <summary>Seed demo users and sample data built around today (off by default; on in Development and Docker).</summary>
    public bool Seed { get; set; }

    /// <summary>Allow POST /api/admin/demo-reset (Admin only; off by default).</summary>
    public bool AllowReset { get; set; }
}

/// <summary>Builds the sample clinic (same generator and seed as the browser demo) for the clinic's today.</summary>
public sealed class DataSeeder(IClinicStore store, ClinicClock clock, IPasswordHasher<UserRecord> hasher, IOptions<DemoOptions> demo, ILogger<DataSeeder> log)
{
    /// <summary>Seeds when the store is empty, or the sample data was built for another day.</summary>
    public async Task EnsureSeededAsync(CancellationToken ct = default)
    {
        if (!demo.Value.Seed) return;
        var today = clock.Today;
        var stale = await store.ReadAsync(d => d.SeededFor != today, ct).ConfigureAwait(false);
        if (!stale) return;
        await store.WriteAsync(d => { Reset(d, "demo.seeded", null); return 0; }, ct).ConfigureAwait(false);
        Log.Seeded(log, today);
    }

    /// <summary>Rebuilds everything. The audit log restarts with one entry saying why.</summary>
    public void Reset(ClinicData d, string action, AuditActor? actor)
    {
        ArgumentNullException.ThrowIfNull(d);
        var today = clock.Today;
        var sample = SampleDataGenerator.Generate(today, clock.NowMin);
        d.SeededFor = today;
        d.Users = DemoAccounts.Create(hasher);
        d.Clients = [.. sample.Clients.Select(c => new ClientRecord
        {
            Id = c.Id, FirstName = c.FirstName, LastName = c.LastName, Phone = c.Phone, PhoneDigits = ClientRules.DigitsOnly(c.Phone),
            Email = c.Email, BirthYear = c.BirthYear, SearchKey = ClientRules.SearchKey($"{c.FirstName} {c.LastName}"), CreatedAt = c.CreatedAt,
        })];
        d.Appointments = [.. sample.Appointments.Select(a => new AppointmentRecord
        {
            Id = a.Id, ClientId = a.ClientId, DoctorId = a.DoctorId, ServiceId = a.ServiceId, Date = a.Date, StartMin = a.Start,
            DurationMin = a.Duration, PriceCents = a.PriceCents, Status = a.Status, Notes = a.Notes, ArrivedAtMin = a.ArrivedAt,
            CreatedAt = a.CreatedAt, UpdatedAt = a.CreatedAt, CreatedBy = "frontdesk@linden.demo", UpdatedBy = "frontdesk@linden.demo",
        })];
        d.Reminders = [.. sample.Reminders.Select(r => new ReminderRecord
        {
            Id = r.Id, AppointmentId = r.AppointmentId, ScheduledAt = r.ScheduledAt, Attempts = r.Attempts, SentAt = r.SentAt,
            AttemptedAt = r.AttemptedAt, Error = r.Error, MessageText = r.MessageText,
            Status = r.Status switch { SampleReminderStatus.Sent => ReminderState.Sent, SampleReminderStatus.Failed => ReminderState.Failed, _ => ReminderState.Pending },
        })];
        d.Next = new IdCounters { Client = d.Clients.Count + 1, Appointment = d.Appointments.Count + 1, Reminder = d.Reminders.Count + 1, Audit = 1 };
        d.Audit = [];
        AuditWriter.Append(d, clock, actor, action, "demo", null,
            action == "demo.reset" ? "Demo data reset" : $"Sample data generated: {d.Clients.Count} clients, {d.Appointments.Count} appointments, {d.Reminders.Count} reminders");
    }
}
