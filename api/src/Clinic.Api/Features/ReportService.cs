using Clinic.Api.Infrastructure;
using Clinic.Domain;
using Clinic.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Clinic.Api.Features;

/// <summary>Weekly stats (via StatsCalculator), the audit log, and the admin demo reset.</summary>
public sealed class ReportService(ClinicDbContext db, DataSeeder seeder, IOptions<DemoOptions> demo)
{
    public async Task<WeekStatsDto> WeekAsync(string? start, CancellationToken ct)
    {
        if (!ClinicCalendar.TryParseDate(start, out var from)) throw ApiProblemException.Field("start", "required", "Choose a week.");
        var to = from.AddDays(6);
        var rows = await db.Appointments.AsNoTracking().Where(a => a.Date >= from && a.Date <= to)
            .Select(a => new { a.Date, a.StartMin, a.ServiceId, a.PriceCents, a.Status }).ToListAsync(ct).ConfigureAwait(false);
        var s = StatsCalculator.Compute(rows.Select(a => new StatsAppointment(a.Date, a.StartMin, a.ServiceId, a.PriceCents, a.Status)), from, to);
        return new WeekStatsDto(s.From.Iso(), s.To.Iso(), s.Bookings, s.Cancellations, s.NoShows, s.DoneCount, s.NoShowRate,
            s.RevenueDoneCents, s.RevenueProjectedCents,
            [.. s.Days.Select(x => new DayCountDto(x.Date.Iso(), x.Count))],
            [.. s.Hours.Select(x => new HourCountDto(x.Hour, x.Count))],
            [.. s.Services.Select(x => new ServiceRevenueDto(x.Id, x.Name, x.DoneCents, x.ProjectedCents))]);
    }

    public async Task<Paged<AuditEntryDto>> AuditAsync(string? entityType, string? entityId, string? actor, string? action, int? page, int? pageSize, CancellationToken ct)
    {
        var q = db.AuditLog.AsNoTracking();
        if (!string.IsNullOrEmpty(entityType)) q = q.Where(e => e.EntityType == entityType);
        if (!string.IsNullOrEmpty(entityId)) q = q.Where(e => e.EntityId == entityId);
        if (!string.IsNullOrEmpty(action)) q = q.Where(e => e.Action.StartsWith(action));
        var who = (actor ?? "").Trim().ToLowerInvariant();
        if (who.Length > 0) q = q.Where(e => e.ActorEmail.Contains(who)); // emails are stored lower-case
        var (p, size) = Mapping.Paging(page, pageSize);
        var total = await q.CountAsync(ct).ConfigureAwait(false);
        var items = await q.OrderByDescending(e => e.Id).Skip((p - 1) * size).Take(size).ToListAsync(ct).ConfigureAwait(false);
        return new Paged<AuditEntryDto>([.. items.Select(e => e.ToDto())], p, size, total);
    }

    public async Task ResetAsync(CurrentUser user, CancellationToken ct)
    {
        if (!demo.Value.AllowReset) throw ApiProblemException.Forbidden();
        await seeder.ResetAsync("demo.reset", user.Actor(), ct).ConfigureAwait(false);
    }
}
