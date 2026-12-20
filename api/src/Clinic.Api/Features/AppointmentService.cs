using Clinic.Api.Infrastructure;
using Clinic.Domain;
using Clinic.Infrastructure;

namespace Clinic.Api.Features;

/// <summary>
/// Bookings: every create/edit/status change re-runs the shared domain rules inside one exclusive unit of work,
/// writes the audit entry in the same unit, and keeps the appointment's reminder in step.
/// </summary>
public sealed class AppointmentService(IClinicStore store, ClinicClock clock)
{
    private static AppointmentRecord Find(ClinicData d, CurrentUser user, int id)
    {
        var a = d.Appointments.FirstOrDefault(x => x.Id == id);
        // A doctor can't even learn that another doctor's appointment exists.
        if (a is null || (user.Role == StaffRole.Doctor && a.DoctorId != user.DoctorId)) throw ApiProblemException.NotFound("Appointment", id);
        return a;
    }

    private static string ClientName(ClinicData d, int clientId) =>
        d.Clients.FirstOrDefault(c => c.Id == clientId) is { } c ? ClientRules.Name(c.FirstName, c.LastName) : "Unknown client";

    public Task<IReadOnlyList<AppointmentDto>> ListAsync(CurrentUser user, string? date, string? doctorId, CancellationToken ct) =>
        store.ReadAsync<IReadOnlyList<AppointmentDto>>(d =>
        {
            if (string.IsNullOrEmpty(date)) throw ApiProblemException.Field("date", "required", "Choose a date.");
            if (!ClinicCalendar.TryParseDate(date, out var day)) throw ApiProblemException.Field("date", "invalid", "Use the format YYYY-MM-DD.");
            var doc = user.Role == StaffRole.Doctor ? user.DoctorId : string.IsNullOrEmpty(doctorId) ? null : doctorId;
            var ctx = d.RuleContext(clock);
            return [.. d.Appointments.Where(a => a.Date == day && (doc is null || a.DoctorId == doc))
                .OrderBy(a => a.StartMin).ThenBy(a => a.DoctorId, StringComparer.Ordinal)
                .Select(a => a.ToDto(d, ctx, user.Role))];
        }, ct);

    public Task<AppointmentDto> GetAsync(CurrentUser user, int id, CancellationToken ct) =>
        store.ReadAsync(d => Find(d, user, id).ToDto(d, d.RuleContext(clock), user.Role), ct);

    public Task<AppointmentDto> CreateAsync(CurrentUser user, CreateAppointmentRequest req, CancellationToken ct) =>
        store.WriteAsync(d =>
        {
            ArgumentNullException.ThrowIfNull(req);
            var nc = req.NewClient is { } n ? new NewClientDraft(n.FirstName, n.LastName, n.Phone) : null;
            var draft = new BookingDraft(null, nc is null ? req.ClientId : null, nc, req.ServiceId, req.DoctorId, req.Date, req.Start, req.Notes ?? "");
            var errors = BookingRules.Validate(draft, d.RuleContext(clock));
            if (errors.Count > 0) throw ApiProblemException.Validation(errors);

            var now = clock.NowMinute;
            var clientId = req.ClientId ?? 0;
            if (nc is not null)
            {
                var digits = ClientRules.NormalizePhone(nc.Phone)!;
                var client = new ClientRecord
                {
                    Id = d.Next.Client++, FirstName = nc.FirstName!.Trim(), LastName = nc.LastName!.Trim(), Phone = ClientRules.FormatPhone(digits),
                    PhoneDigits = digits, SearchKey = ClientRules.SearchKey($"{nc.FirstName} {nc.LastName}"), CreatedAt = clock.Today,
                };
                d.Clients.Add(client);
                clientId = client.Id;
                AuditWriter.Append(d, clock, user.Actor(), "client.created", "client", client.Id.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    $"Added client {ClientRules.Name(client.FirstName, client.LastName)}");
            }
            var svc = Catalog.FindService(req.ServiceId)!;
            var start = ClinicCalendar.ParseHm(req.Start)!.Value;
            if (!ClinicCalendar.TryParseDate(req.Date, out var date)) throw new System.Diagnostics.UnreachableException("Validated above.");
            var a = new AppointmentRecord
            {
                Id = d.Next.Appointment++, ClientId = clientId, DoctorId = req.DoctorId!, ServiceId = svc.Id, Date = date, StartMin = start,
                DurationMin = svc.DurationMin, PriceCents = svc.PriceCents, Status = AppointmentStatus.Confirmed, Notes = (req.Notes ?? "").Trim(),
                CreatedAt = now, UpdatedAt = now, CreatedBy = user.Email, UpdatedBy = user.Email,
            };
            d.Appointments.Add(a);
            d.Reminders.Add(new ReminderRecord
            {
                Id = d.Next.Reminder++, AppointmentId = a.Id, Status = ReminderState.Pending, ScheduledAt = ReminderPolicy.ScheduledAt(a.Date, a.StartMin, now),
            });
            AuditWriter.Append(d, clock, user.Actor(), "appointment.created", "appointment", a.Id.ToString(System.Globalization.CultureInfo.InvariantCulture),
                $"Booked {ClientName(d, clientId)} · {ClinicFormat.DateShort(a.Date)}, {ClinicFormat.Time(a.StartMin)} with {Catalog.FindDoctor(a.DoctorId)!.ShortName}");
            return a.ToDto(d, d.RuleContext(clock), user.Role);
        }, ct);

    public Task<AppointmentDto> UpdateAsync(CurrentUser user, int id, UpdateAppointmentRequest req, CancellationToken ct) =>
        store.WriteAsync(d =>
        {
            ArgumentNullException.ThrowIfNull(req);
            var a = Find(d, user, id);
            if (req.Version != a.Version) throw ApiProblemException.Concurrency();
            var errors = BookingRules.Validate(new BookingDraft(id, null, null, req.ServiceId, req.DoctorId, req.Date, req.Start, req.Notes ?? ""), d.RuleContext(clock));
            if (errors.Count > 0) throw ApiProblemException.Validation(errors);

            var svc = Catalog.FindService(req.ServiceId)!;
            var start = ClinicCalendar.ParseHm(req.Start)!.Value;
            if (!ClinicCalendar.TryParseDate(req.Date, out var date)) throw new System.Diagnostics.UnreachableException("Validated above.");
            var notes = (req.Notes ?? "").Trim();
            var changes = new Dictionary<string, AuditChange>();
            void Diff(string key, string from, string to) { if (from != to) changes[key] = new AuditChange(from, to); }
            Diff("doctor", Catalog.FindDoctor(a.DoctorId)!.ShortName, Catalog.FindDoctor(req.DoctorId)!.ShortName);
            Diff("service", Catalog.FindService(a.ServiceId)!.Name, svc.Name);
            Diff("date", a.Date.Iso(), date.Iso());
            Diff("start", ClinicCalendar.Hm(a.StartMin), ClinicCalendar.Hm(start));
            Diff("notes", a.Notes, notes);
            var moved = a.Date != date || a.StartMin != start;

            var now = clock.NowMinute;
            a.DoctorId = req.DoctorId!; a.ServiceId = svc.Id; a.DurationMin = svc.DurationMin; a.PriceCents = svc.PriceCents;
            a.Date = date; a.StartMin = start; a.Notes = notes; a.Version++; a.UpdatedAt = now; a.UpdatedBy = user.Email;
            if (moved)
            {
                foreach (var r in d.Reminders.Where(r => r.AppointmentId == a.Id && r.Status == ReminderState.Pending))
                {
                    r.ScheduledAt = ReminderPolicy.ScheduledAt(a.Date, a.StartMin, now);
                    r.Attempts = 0;
                    r.Error = null;
                }
            }
            if (changes.Count > 0)
            {
                var who = ClientName(d, a.ClientId);
                AuditWriter.Append(d, clock, user.Actor(), "appointment.updated", "appointment", a.Id.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    moved ? $"Moved {who} to {ClinicFormat.DateShort(a.Date)}, {ClinicFormat.Time(a.StartMin)}" : $"Updated {who}'s appointment", changes);
            }
            return a.ToDto(d, d.RuleContext(clock), user.Role);
        }, ct);

    public Task<AppointmentDto> ChangeStatusAsync(CurrentUser user, int id, ChangeStatusRequest req, CancellationToken ct) =>
        store.WriteAsync(d =>
        {
            ArgumentNullException.ThrowIfNull(req);
            var a = Find(d, user, id);
            if (!AppointmentStatusNames.TryParse(req.Status, out var to)) throw ApiProblemException.Field("status", "required", "Choose a status.");
            if (user.Role == StaffRole.Doctor && !StatusTransitions.DoctorTargets.Contains(to)) throw ApiProblemException.Forbidden();
            if (req.Version != a.Version) throw ApiProblemException.Concurrency();
            var r = StatusTransitions.CanTransition(a.ToRule(), to, d.RuleContext(clock));
            if (!r.Ok) throw ApiProblemException.Field("status", r.Code!, r.Message!);

            var from = a.Status;
            a.Status = to;
            if (to == AppointmentStatus.CheckedIn && from != AppointmentStatus.Done) a.ArrivedAtMin = clock.NowMin;
            if (to is AppointmentStatus.Confirmed or AppointmentStatus.NoShow or AppointmentStatus.Cancelled) a.ArrivedAtMin = null;
            a.Version++; a.UpdatedAt = clock.NowMinute; a.UpdatedBy = user.Email;
            AuditWriter.Append(d, clock, user.Actor(), "appointment.status_changed", "appointment", a.Id.ToString(System.Globalization.CultureInfo.InvariantCulture),
                $"{ClientName(d, a.ClientId)}: {from.Label} → {to.Label}", new() { ["status"] = new AuditChange(from.Label, to.Label) });
            return a.ToDto(d, d.RuleContext(clock), user.Role);
        }, ct);

    public Task<AvailabilityDto> AvailabilityAsync(string? doctorId, string? date, string? serviceId, int? excludeId, CancellationToken ct) =>
        store.ReadAsync(d =>
        {
            var errors = new List<RuleError>();
            var doc = Catalog.FindDoctor(doctorId);
            var svc = Catalog.FindService(serviceId);
            if (doc is null) errors.Add(new("doctorId", "required", "Choose a doctor."));
            if (!ClinicCalendar.TryParseDate(date, out var day)) errors.Add(new("date", "required", "Choose a date."));
            if (svc is null) errors.Add(new("serviceId", "required", "Choose a service."));
            if (errors.Count > 0) throw ApiProblemException.Validation(errors);
            var (open, close) = ClinicCalendar.HoursFor(day);
            var rules = d.Appointments.Select(a => a.ToRule()).ToList();
            var slots = new List<SlotDto>();
            for (var m = open; m + svc!.DurationMin <= close; m += Catalog.SlotMinutes)
            {
                var cand = new RuleAppointment(excludeId ?? -1, 0, doc!.Id, day, m, svc.DurationMin, AppointmentStatus.Confirmed);
                slots.Add(new SlotDto(ClinicCalendar.Hm(m), BookingRules.FindConflict(cand, rules) is not null,
                    day < clock.Today || (day == clock.Today && m < clock.NowMin)));
            }
            return new AvailabilityDto(day.Iso(), doc!.Id, svc.Id, ClinicCalendar.Hm(open), ClinicCalendar.Hm(close), slots);
        }, ct);
}
