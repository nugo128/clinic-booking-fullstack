using Clinic.Api.Infrastructure;
using Clinic.Domain;
using Clinic.Infrastructure;

namespace Clinic.Api.Features;

/// <summary>Record → DTO mapping and the rule context built from current data.</summary>
internal static class Mapping
{
    public static AuditActor Actor(this CurrentUser u) => new(u.Id, u.Email, u.Role.ToString());

    public static RuleContext RuleContext(this ClinicData d, ClinicClock clock) => new(
        [.. d.Appointments.Select(a => a.ToRule())],
        [.. d.Clients.Select(c => new RuleClient(c.Id, c.FirstName, c.LastName, c.Phone))],
        clock.Today, clock.NowMin);

    public static string Iso(this DateOnly d) => ClinicCalendar.IsoDate(d);

    public static string Stamp(this DateTime t) => ClinicCalendar.LocalStamp(t);

    public static AppointmentDto ToDto(this AppointmentRecord a, ClinicData d, RuleContext ctx, StaffRole role)
    {
        var client = d.Clients.FirstOrDefault(c => c.Id == a.ClientId);
        var rule = a.ToRule();
        var allowed = StatusTransitions.Allowed(rule, ctx, role);
        var main = StatusTransitions.MainActionFor(a.Status, a.Date, ctx.Today);
        return new AppointmentDto(
            a.Id, a.Version, a.ClientId, client is null ? "Unknown client" : ClientRules.Name(client.FirstName, client.LastName), client?.Phone ?? "",
            a.DoctorId, a.ServiceId, a.Date.Iso(), ClinicCalendar.Hm(a.StartMin), ClinicCalendar.Hm(a.StartMin + a.DurationMin),
            a.DurationMin, a.PriceCents, a.Status.Wire, a.Notes, a.ArrivedAtMin is { } m ? ClinicCalendar.Hm(m) : null,
            [.. allowed.Select(s => s.Wire)],
            main is not null && allowed.Contains(main.To) ? new MainActionDto(main.To.Wire, main.Label) : null);
    }

    public static ClientSummaryDto ToSummary(this ClientRecord c, ClinicData d)
    {
        var done = d.Appointments.Where(a => a.ClientId == c.Id && a.Status == AppointmentStatus.Done).ToList();
        var last = done.OrderByDescending(a => a.Date).ThenByDescending(a => a.StartMin).FirstOrDefault();
        return new ClientSummaryDto(c.Id, c.FirstName, c.LastName, c.Phone, c.Email, c.BirthYear, done.Count, last?.Date.Iso());
    }

    public static AuditEntryDto ToDto(this AuditRecord e) => new(
        e.Id, e.At, e.ActorEmail, e.ActorRole, e.Action, e.EntityType, e.EntityId, e.Summary,
        e.Changes?.ToDictionary(kv => kv.Key, kv => new AuditChangeDto(kv.Value.From, kv.Value.To)));

    public static Paged<TOut> Page<TIn, TOut>(IReadOnlyList<TIn> rows, int? page, int? pageSize, Func<TIn, TOut> map)
    {
        var size = Math.Clamp(pageSize ?? 50, 1, 200);
        var p = Math.Max(1, page ?? 1);
        return new Paged<TOut>([.. rows.Skip((p - 1) * size).Take(size).Select(map)], p, size, rows.Count);
    }
}
