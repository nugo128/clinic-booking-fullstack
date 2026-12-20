using Clinic.Domain;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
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
public sealed class DataSeeder(ClinicDbContext db, ClinicClock clock, IPasswordHasher<UserRecord> hasher, IOptions<DemoOptions> demo, ILogger<DataSeeder> log)
{
    private const string SeededForKey = "seeded_for";
    private static readonly string[] SqliteTables = ["audit_log", "reminders", "appointments", "clients", "users", "app_settings"];
    private static readonly string[] IdentityTables = ["clients", "appointments", "reminders"];

    /// <summary>Seeds when the database is empty, or the sample data was built for another day.</summary>
    public async Task EnsureSeededAsync(CancellationToken ct = default)
    {
        if (!demo.Value.Seed) return;
        var today = ClinicCalendar.IsoDate(clock.Today);
        var seededFor = await db.Settings.Where(s => s.Key == SeededForKey).Select(s => s.Value).FirstOrDefaultAsync(ct).ConfigureAwait(false);
        if (seededFor == today) return;
        await ResetAsync("demo.seeded", null, ct).ConfigureAwait(false);
        Log.Seeded(log, clock.Today);
    }

    /// <summary>Rebuilds everything in one transaction. The audit log restarts with one entry saying why.</summary>
    public async Task ResetAsync(string action, AuditActor? actor, CancellationToken ct = default)
    {
        var strategy = db.Database.CreateExecutionStrategy();
        await strategy.ExecuteAsync(async () =>
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct).ConfigureAwait(false);
            await ClearAsync(ct).ConfigureAwait(false);
            db.ChangeTracker.Clear();

            var today = clock.Today;
            var sample = SampleDataGenerator.Generate(today, clock.NowMin);
            db.Users.AddRange(DemoAccounts.Create(hasher));
            db.Clients.AddRange(sample.Clients.Select(c => new ClientRecord
            {
                Id = c.Id, FirstName = c.FirstName, LastName = c.LastName, Phone = c.Phone, PhoneDigits = ClientRules.DigitsOnly(c.Phone),
                Email = c.Email, BirthYear = c.BirthYear, SearchKey = ClientRules.SearchKey($"{c.FirstName} {c.LastName}"), SortKey = ClientRules.SortKey(c.FirstName, c.LastName), CreatedAt = c.CreatedAt,
            }));
            db.Appointments.AddRange(sample.Appointments.Select(a => new AppointmentRecord
            {
                Id = a.Id, ClientId = a.ClientId, DoctorId = a.DoctorId, ServiceId = a.ServiceId, Date = a.Date, StartMin = a.Start,
                DurationMin = a.Duration, PriceCents = a.PriceCents, Status = a.Status, Notes = a.Notes, ArrivedAtMin = a.ArrivedAt,
                CreatedAt = a.CreatedAt, UpdatedAt = a.CreatedAt, CreatedBy = "frontdesk@linden.demo", UpdatedBy = "frontdesk@linden.demo",
            }));
            db.Reminders.AddRange(sample.Reminders.Select(r => new ReminderRecord
            {
                Id = r.Id, AppointmentId = r.AppointmentId, ScheduledAt = r.ScheduledAt, Attempts = r.Attempts, SentAt = r.SentAt,
                AttemptedAt = r.AttemptedAt, Error = r.Error, MessageText = r.MessageText,
                Status = r.Status switch { SampleReminderStatus.Sent => ReminderState.Sent, SampleReminderStatus.Failed => ReminderState.Failed, _ => ReminderState.Pending },
            }));
            db.Settings.Add(new AppSetting { Key = SeededForKey, Value = ClinicCalendar.IsoDate(today) });
            AuditWriter.Append(db, clock, actor, action, "demo", null,
                action == "demo.reset" ? "Demo data reset" : $"Sample data generated: {sample.Clients.Count} clients, {sample.Appointments.Count} appointments, {sample.Reminders.Count} reminders");
            await db.SaveChangesAsync(ct).ConfigureAwait(false);
            if (db.IsPostgres())
            {
                // Rows were inserted with explicit ids; move the identity sequences past them.
                foreach (var table in IdentityTables)
                {
#pragma warning disable EF1002 // table names are constants above, not input
                    await db.Database.ExecuteSqlRawAsync($"SELECT setval(pg_get_serial_sequence('{table}', 'id'), (SELECT COALESCE(MAX(id), 1) FROM {table}))", ct).ConfigureAwait(false);
#pragma warning restore EF1002
                }
            }
            await tx.CommitAsync(ct).ConfigureAwait(false);
            db.ChangeTracker.Clear();
        }).ConfigureAwait(false);
    }

    private async Task ClearAsync(CancellationToken ct)
    {
        if (db.IsPostgres())
        {
            // TRUNCATE is allowed on the append-only audit table (its trigger blocks UPDATE and DELETE only).
            await db.Database.ExecuteSqlRawAsync("TRUNCATE audit_log, reminders, appointments, clients, users, app_settings RESTART IDENTITY CASCADE", ct).ConfigureAwait(false);
            return;
        }
        foreach (var table in SqliteTables)
        {
#pragma warning disable EF1002 // constant table names
            await db.Database.ExecuteSqlRawAsync($"DELETE FROM {table}", ct).ConfigureAwait(false);
#pragma warning restore EF1002
        }
    }
}
