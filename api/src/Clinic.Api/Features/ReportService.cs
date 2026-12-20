using Clinic.Api.Infrastructure;
using Clinic.Domain;
using Clinic.Infrastructure;
using Microsoft.Extensions.Options;

namespace Clinic.Api.Features;

/// <summary>Weekly stats (via StatsCalculator), the audit log, and the admin demo reset.</summary>
public sealed class ReportService(IClinicStore store, DataSeeder seeder, IOptions<DemoOptions> demo)
{
    public Task<WeekStatsDto> WeekAsync(string? start, CancellationToken ct) =>
        store.ReadAsync(d =>
        {
            if (!ClinicCalendar.TryParseDate(start, out var from)) throw ApiProblemException.Field("start", "required", "Choose a week.");
            var s = StatsCalculator.Compute(d.Appointments.Select(a => new StatsAppointment(a.Date, a.StartMin, a.ServiceId, a.PriceCents, a.Status)), from, from.AddDays(6));
            return new WeekStatsDto(s.From.Iso(), s.To.Iso(), s.Bookings, s.Cancellations, s.NoShows, s.DoneCount, s.NoShowRate,
                s.RevenueDoneCents, s.RevenueProjectedCents,
                [.. s.Days.Select(x => new DayCountDto(x.Date.Iso(), x.Count))],
                [.. s.Hours.Select(x => new HourCountDto(x.Hour, x.Count))],
                [.. s.Services.Select(x => new ServiceRevenueDto(x.Id, x.Name, x.DoneCents, x.ProjectedCents))]);
        }, ct);

    public Task<Paged<AuditEntryDto>> AuditAsync(string? entityType, string? entityId, string? actor, string? action, int? page, int? pageSize, CancellationToken ct) =>
        store.ReadAsync(d =>
        {
            var who = (actor ?? "").Trim();
            var rows = d.Audit
                .Where(e => (string.IsNullOrEmpty(entityType) || e.EntityType == entityType) && (string.IsNullOrEmpty(entityId) || e.EntityId == entityId) &&
                            (string.IsNullOrEmpty(action) || e.Action.StartsWith(action, StringComparison.Ordinal)) &&
                            (who.Length == 0 || e.ActorEmail.Contains(who, StringComparison.OrdinalIgnoreCase)))
                .OrderByDescending(e => e.Id).ToList();
            return Mapping.Page(rows, page, pageSize, e => e.ToDto());
        }, ct);

    public async Task ResetAsync(CurrentUser user, CancellationToken ct)
    {
        if (!demo.Value.AllowReset) throw ApiProblemException.Forbidden();
        await store.WriteAsync(d => { seeder.Reset(d, "demo.reset", user.Actor()); return 0; }, ct).ConfigureAwait(false);
    }
}
