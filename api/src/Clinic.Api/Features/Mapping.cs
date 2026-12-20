using Clinic.Api.Infrastructure;
using Clinic.Domain;
using Clinic.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Clinic.Api.Features;

/// <summary>Record → DTO mapping, narrow rule contexts loaded from the database, paging.</summary>
internal static class Mapping
{
    public static AuditActor Actor(this CurrentUser u) => new(u.Id, u.Email, u.Role.ToString());

    public static string Iso(this DateOnly d) => ClinicCalendar.IsoDate(d);

    public static string Stamp(this DateTime t) => ClinicCalendar.LocalStamp(t);

    public static RuleClient ToRule(this ClientRecord c) => new(c.Id, c.FirstName, c.LastName, c.Phone);

    public static string Name(this ClientRecord? c) => c is null ? "Unknown client" : ClientRules.Name(c.FirstName, c.LastName);

    /// <summary>
    /// The data the booking rules need for one decision: the doctor's appointments that day (overlaps), the appointment
    /// being edited, the chosen client and any client with the same phone number (duplicates).
    /// </summary>
    public static async Task<RuleContext> RuleContextAsync(this ClinicDbContext db, ClinicClock clock, string? doctorId, string? date,
        int? clientId = null, string? phone = null, int? appointmentId = null, CancellationToken ct = default)
    {
        DateOnly? day = ClinicCalendar.TryParseDate(date, out var d) ? d : null;
        var appts = await db.Appointments.AsNoTracking()
            .Where(a => (day != null && a.Date == day && a.DoctorId == doctorId) || a.Id == appointmentId)
            .ToListAsync(ct).ConfigureAwait(false);
        var digits = ClientRules.NormalizePhone(phone);
        var ids = appts.Select(a => a.ClientId).Append(clientId ?? 0).Distinct().ToList();
        var clients = await db.Clients.AsNoTracking()
            .Where(c => ids.Contains(c.Id) || (digits != null && c.PhoneDigits == digits))
            .ToListAsync(ct).ConfigureAwait(false);
        return new RuleContext([.. appts.Select(a => a.ToRule())], [.. clients.Select(c => c.ToRule())], clock.Today, clock.NowMin);
    }

    public static AppointmentDto ToDto(this AppointmentRecord a, ClientRecord? client, ClinicClock clock, StaffRole role)
    {
        // Overlaps are not part of "allowed now" (they are checked on the actual change), so no other rows are needed.
        var ctx = new RuleContext([], [], clock.Today, clock.NowMin);
        var allowed = StatusTransitions.Allowed(a.ToRule(), ctx, role);
        var main = StatusTransitions.MainActionFor(a.Status, a.Date, ctx.Today);
        return new AppointmentDto(
            a.Id, a.Version, a.ClientId, client.Name(), client?.Phone ?? "",
            a.DoctorId, a.ServiceId, a.Date.Iso(), ClinicCalendar.Hm(a.StartMin), ClinicCalendar.Hm(a.StartMin + a.DurationMin),
            a.DurationMin, a.PriceCents, a.Status.Wire, a.Notes, a.ArrivedAtMin is { } m ? ClinicCalendar.Hm(m) : null,
            [.. allowed.Select(s => s.Wire)],
            main is not null && allowed.Contains(main.To) ? new MainActionDto(main.To.Wire, main.Label) : null);
    }

    public static AuditEntryDto ToDto(this AuditRecord e) => new(
        e.Id, e.At, e.ActorEmail, e.ActorRole, e.Action, e.EntityType, e.EntityId, e.Summary,
        e.Changes?.ToDictionary(kv => kv.Key, kv => new AuditChangeDto(kv.Value.From, kv.Value.To)));

    public static (int Page, int Size) Paging(int? page, int? pageSize) => (Math.Max(1, page ?? 1), Math.Clamp(pageSize ?? 50, 1, 200));

    public static Paged<TOut> Page<TIn, TOut>(IReadOnlyList<TIn> rows, int? page, int? pageSize, Func<TIn, TOut> map)
    {
        var (p, size) = Paging(page, pageSize);
        return new Paged<TOut>([.. rows.Skip((p - 1) * size).Take(size).Select(map)], p, size, rows.Count);
    }
}
