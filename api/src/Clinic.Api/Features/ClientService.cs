using Clinic.Api.Infrastructure;
using Clinic.Domain;
using Clinic.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Clinic.Api.Features;

/// <summary>Client search (name: case/accent-insensitive; or 3+ phone digits) and client detail with visit tiles.</summary>
public sealed class ClientService(ClinicDbContext db, ClinicClock clock)
{
    /// <summary>Clients a user may see: everyone for front desk and admin; for a doctor, only people with a visit booked with them.</summary>
    private IQueryable<ClientRecord> Visible(CurrentUser user) =>
        user.Role == StaffRole.Doctor
            ? db.Clients.AsNoTracking().Where(c => db.Appointments.Any(a => a.ClientId == c.Id && a.DoctorId == user.DoctorId))
            : db.Clients.AsNoTracking();

    public async Task<Paged<ClientSummaryDto>> SearchAsync(CurrentUser user, string? q, int? page, int? pageSize, CancellationToken ct)
    {
        var key = string.Join(' ', ClientRules.SearchKey(q).Split(' ', StringSplitOptions.RemoveEmptyEntries));
        var digits = ClientRules.DigitsOnly(q);
        var query = Visible(user);
        if (key.Length > 0)
        {
            query = digits.Length >= 3
                ? query.Where(c => c.SearchKey.Contains(key) || c.PhoneDigits.Contains(digits))
                : query.Where(c => c.SearchKey.Contains(key));
        }
        var (p, size) = Mapping.Paging(page, pageSize);
        var total = await query.CountAsync(ct).ConfigureAwait(false);
        var items = await query.OrderBy(c => c.SortKey).ThenBy(c => c.Id).Skip((p - 1) * size).Take(size)
            .Select(c => new ClientSummaryDto(
                c.Id, c.FirstName, c.LastName, c.Phone, c.Email, c.BirthYear,
                db.Appointments.Count(a => a.ClientId == c.Id && a.Status == AppointmentStatus.Done),
                null))
            .ToListAsync(ct).ConfigureAwait(false);
        // Last visit per client on this page (one grouped query instead of one per row).
        var ids = items.Select(c => c.Id).ToList();
        var last = await db.Appointments.AsNoTracking()
            .Where(a => ids.Contains(a.ClientId) && a.Status == AppointmentStatus.Done)
            .GroupBy(a => a.ClientId).Select(g => new { g.Key, Last = g.Max(a => a.Date) })
            .ToDictionaryAsync(x => x.Key, x => x.Last, ct).ConfigureAwait(false);
        return new Paged<ClientSummaryDto>([.. items.Select(c => c with { LastVisit = last.TryGetValue(c.Id, out var d) ? d.Iso() : null })], p, size, total);
    }

    public async Task<ClientDetailDto> GetAsync(CurrentUser user, int id, CancellationToken ct)
    {
        var client = await Visible(user).FirstOrDefaultAsync(c => c.Id == id, ct).ConfigureAwait(false) ?? throw ApiProblemException.NotFound("Client", id);
        var today = clock.Today;
        var now = clock.NowMin;
        // A doctor sees the profile but only the visits with them (tiles included).
        var mine = await db.Appointments.AsNoTracking()
            .Where(a => a.ClientId == id && (user.Role != StaffRole.Doctor || a.DoctorId == user.DoctorId))
            .ToListAsync(ct).ConfigureAwait(false);
        bool IsUpcoming(AppointmentRecord a) => a.Status is AppointmentStatus.Confirmed or AppointmentStatus.CheckedIn &&
            (a.Date > today || (a.Date == today && (a.Status == AppointmentStatus.CheckedIn || a.StartMin + a.DurationMin > now)));
        var upcoming = mine.Where(IsUpcoming).OrderBy(a => a.Date).ThenBy(a => a.StartMin).ToList();
        var history = mine.Where(a => !IsUpcoming(a) && BookingRules.HasStarted(a.Date, a.StartMin, today, now))
            .OrderByDescending(a => a.Date).ThenByDescending(a => a.StartMin).ToList();
        var done = mine.Where(a => a.Status == AppointmentStatus.Done).ToList();
        var last = history.FirstOrDefault(a => a.Status == AppointmentStatus.Done);
        return new ClientDetailDto(
            new ClientSummaryDto(client.Id, client.FirstName, client.LastName, client.Phone, client.Email, client.BirthYear, done.Count,
                done.Count > 0 ? done.Max(a => a.Date).Iso() : null),
            mine.Count(a => a.Status == AppointmentStatus.NoShow),
            done.Sum(a => (long)a.PriceCents),
            last is null ? null : new LastVisitDto(last.Date.Iso(), Catalog.FindService(last.ServiceId)!.Name),
            upcoming.Count > 0 ? upcoming[0].ToDto(client, clock, user.Role) : null,
            [.. upcoming.Select(a => a.ToDto(client, clock, user.Role))],
            [.. history.Select(a => a.ToDto(client, clock, user.Role))]);
    }
}
