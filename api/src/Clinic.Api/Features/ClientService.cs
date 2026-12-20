using Clinic.Api.Infrastructure;
using Clinic.Domain;
using Clinic.Infrastructure;

namespace Clinic.Api.Features;

/// <summary>Client search (name: case/accent-insensitive; or 3+ phone digits) and client detail with visit tiles.</summary>
public sealed class ClientService(IClinicStore store, ClinicClock clock)
{
    /// <summary>Clients a user may see: everyone for front desk and admin; for a doctor, only people with a visit booked with them.</summary>
    private static HashSet<int>? Visible(ClinicData d, CurrentUser user) =>
        user.Role == StaffRole.Doctor ? [.. d.Appointments.Where(a => a.DoctorId == user.DoctorId).Select(a => a.ClientId)] : null;

    public Task<Paged<ClientSummaryDto>> SearchAsync(CurrentUser user, string? q, int? page, int? pageSize, CancellationToken ct) =>
        store.ReadAsync(d =>
        {
            var visible = Visible(d, user);
            var key = string.Join(' ', ClientRules.SearchKey(q).Split(' ', StringSplitOptions.RemoveEmptyEntries));
            var digits = ClientRules.DigitsOnly(q);
            var rows = d.Clients
                .Where(c => visible is null || visible.Contains(c.Id))
                .Where(c => key.Length == 0 || c.SearchKey.Contains(key, StringComparison.Ordinal) ||
                            (digits.Length >= 3 && c.PhoneDigits.Contains(digits, StringComparison.Ordinal)))
                .OrderBy(c => ClientRules.SearchKey(c.LastName), StringComparer.Ordinal)
                .ThenBy(c => ClientRules.SearchKey(c.FirstName), StringComparer.Ordinal)
                .ToList();
            return Mapping.Page(rows, page, pageSize, c => c.ToSummary(d));
        }, ct);

    public Task<ClientDetailDto> GetAsync(CurrentUser user, int id, CancellationToken ct) =>
        store.ReadAsync(d =>
        {
            var client = d.Clients.FirstOrDefault(c => c.Id == id && (Visible(d, user)?.Contains(c.Id) ?? true))
                ?? throw ApiProblemException.NotFound("Client", id);
            var today = clock.Today;
            var now = clock.NowMin;
            var ctx = d.RuleContext(clock);
            // A doctor sees the profile but only the visits with them.
            var mine = d.Appointments.Where(a => a.ClientId == id && (user.Role != StaffRole.Doctor || a.DoctorId == user.DoctorId)).ToList();
            bool IsUpcoming(AppointmentRecord a) => a.Status is AppointmentStatus.Confirmed or AppointmentStatus.CheckedIn &&
                (a.Date > today || (a.Date == today && (a.Status == AppointmentStatus.CheckedIn || a.StartMin + a.DurationMin > now)));
            var upcoming = mine.Where(IsUpcoming).OrderBy(a => a.Date).ThenBy(a => a.StartMin).ToList();
            var history = mine.Where(a => !IsUpcoming(a) && BookingRules.HasStarted(a.Date, a.StartMin, today, now))
                .OrderByDescending(a => a.Date).ThenByDescending(a => a.StartMin).ToList();
            var last = history.FirstOrDefault(a => a.Status == AppointmentStatus.Done);
            return new ClientDetailDto(
                client.ToSummary(d),
                mine.Count(a => a.Status == AppointmentStatus.NoShow),
                mine.Where(a => a.Status == AppointmentStatus.Done).Sum(a => (long)a.PriceCents),
                last is null ? null : new LastVisitDto(last.Date.Iso(), Catalog.FindService(last.ServiceId)!.Name),
                upcoming.Count > 0 ? upcoming[0].ToDto(d, ctx, user.Role) : null,
                [.. upcoming.Select(a => a.ToDto(d, ctx, user.Role))],
                [.. history.Select(a => a.ToDto(d, ctx, user.Role))]);
        }, ct);
}
