using System.Globalization;
using Clinic.Api.Infrastructure;
using Clinic.Domain;
using Clinic.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Clinic.Api.Features;

/// <summary>
/// Bookings. Every create/edit/status change re-runs the shared domain rules against fresh data, then saves the change,
/// its reminder and its audit entry in one transaction. On PostgreSQL an exclusion constraint makes double booking
/// impossible even under concurrent requests; a violation is reported exactly like the rule's own overlap error.
/// </summary>
public sealed class AppointmentService(ClinicDbContext db, ClinicClock clock, WriteGate gate)
{
    private static string Id(int id) => id.ToString(CultureInfo.InvariantCulture);

    private async Task<AppointmentRecord> FindAsync(CurrentUser user, int id, CancellationToken ct)
    {
        var a = await db.Appointments.FirstOrDefaultAsync(x => x.Id == id, ct).ConfigureAwait(false);
        // A doctor can't even learn that another doctor's appointment exists.
        if (a is null || (user.Role == StaffRole.Doctor && a.DoctorId != user.DoctorId)) throw ApiProblemException.NotFound("Appointment", id);
        return a;
    }

    private Task<ClientRecord?> ClientAsync(int id, CancellationToken ct) => db.Clients.AsNoTracking().FirstOrDefaultAsync(c => c.Id == id, ct);

    public async Task<IReadOnlyList<AppointmentDto>> ListAsync(CurrentUser user, string? date, string? doctorId, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(date)) throw ApiProblemException.Field("date", "required", "Choose a date.");
        if (!ClinicCalendar.TryParseDate(date, out var day)) throw ApiProblemException.Field("date", "invalid", "Use the format YYYY-MM-DD.");
        var doc = user.Role == StaffRole.Doctor ? user.DoctorId : string.IsNullOrEmpty(doctorId) ? null : doctorId;
        var rows = await (from a in db.Appointments.AsNoTracking()
                          where a.Date == day && (doc == null || a.DoctorId == doc)
                          join c in db.Clients.AsNoTracking() on a.ClientId equals c.Id
                          orderby a.StartMin, a.DoctorId
                          select new { a, c }).ToListAsync(ct).ConfigureAwait(false);
        return [.. rows.Select(x => x.a.ToDto(x.c, clock, user.Role))];
    }

    public async Task<AppointmentDto> GetAsync(CurrentUser user, int id, CancellationToken ct)
    {
        var a = await FindAsync(user, id, ct).ConfigureAwait(false);
        return a.ToDto(await ClientAsync(a.ClientId, ct).ConfigureAwait(false), clock, user.Role);
    }

    public async Task<AppointmentDto> CreateAsync(CurrentUser user, CreateAppointmentRequest req, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(req);
        var nc = req.NewClient is { } n ? new NewClientDraft(n.FirstName, n.LastName, n.Phone) : null;
        var draft = new BookingDraft(null, nc is null ? req.ClientId : null, nc, req.ServiceId, req.DoctorId, req.Date, req.Start, req.Notes ?? "");
        Task<RuleContext> Context() => db.RuleContextAsync(clock, req.DoctorId, req.Date, draft.ClientId, nc?.Phone, ct: ct);

        await using var lease = await gate.EnterAsync(db, ct).ConfigureAwait(false);
        var errors = BookingRules.Validate(draft, await Context().ConfigureAwait(false));
        if (errors.Count > 0) throw ApiProblemException.Validation(errors);

        var now = clock.NowMinute;
        var svc = Catalog.FindService(req.ServiceId)!;
        var start = ClinicCalendar.ParseHm(req.Start)!.Value;
        if (!ClinicCalendar.TryParseDate(req.Date, out var date)) throw new System.Diagnostics.UnreachableException("Validated above.");
        AppointmentRecord a = null!;
        ClientRecord? client = null;
        await SaveAsync(async () =>
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct).ConfigureAwait(false);
            var clientId = req.ClientId ?? 0;
            if (nc is not null)
            {
                var digits = ClientRules.NormalizePhone(nc.Phone)!;
                client = new ClientRecord
                {
                    FirstName = nc.FirstName!.Trim(), LastName = nc.LastName!.Trim(), Phone = ClientRules.FormatPhone(digits), PhoneDigits = digits,
                    SearchKey = ClientRules.SearchKey($"{nc.FirstName} {nc.LastName}"), SortKey = ClientRules.SortKey(nc.FirstName!, nc.LastName!), CreatedAt = clock.Today,
                };
                db.Clients.Add(client);
                await db.SaveChangesAsync(ct).ConfigureAwait(false);
                clientId = client.Id;
                AuditWriter.Append(db, clock, user.Actor(), "client.created", "client", Id(client.Id), $"Added client {client.Name()}");
            }
            else
            {
                client = await ClientAsync(clientId, ct).ConfigureAwait(false);
            }
            a = new AppointmentRecord
            {
                ClientId = clientId, DoctorId = req.DoctorId!, ServiceId = svc.Id, Date = date, StartMin = start, DurationMin = svc.DurationMin,
                PriceCents = svc.PriceCents, Status = AppointmentStatus.Confirmed, Notes = (req.Notes ?? "").Trim(),
                CreatedAt = now, UpdatedAt = now, CreatedBy = user.Email, UpdatedBy = user.Email,
            };
            db.Appointments.Add(a);
            await db.SaveChangesAsync(ct).ConfigureAwait(false);
            db.Reminders.Add(new ReminderRecord { AppointmentId = a.Id, Status = ReminderState.Pending, ScheduledAt = ReminderPolicy.ScheduledAt(a.Date, a.StartMin, now) });
            AuditWriter.Append(db, clock, user.Actor(), "appointment.created", "appointment", Id(a.Id),
                $"Booked {client.Name()} · {ClinicFormat.DateShort(a.Date)}, {ClinicFormat.Time(a.StartMin)} with {Catalog.FindDoctor(a.DoctorId)!.ShortName}");
            await db.SaveChangesAsync(ct).ConfigureAwait(false);
            await tx.CommitAsync(ct).ConfigureAwait(false);
        }, async () => BookingRules.Validate(draft, await Context().ConfigureAwait(false))).ConfigureAwait(false);
        return a.ToDto(client, clock, user.Role);
    }

    public async Task<AppointmentDto> UpdateAsync(CurrentUser user, int id, UpdateAppointmentRequest req, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(req);
        await using var lease = await gate.EnterAsync(db, ct).ConfigureAwait(false);
        var a = await FindAsync(user, id, ct).ConfigureAwait(false);
        if (req.Version != a.Version) throw ApiProblemException.Concurrency();
        var draft = new BookingDraft(id, null, null, req.ServiceId, req.DoctorId, req.Date, req.Start, req.Notes ?? "");
        Task<RuleContext> Context() => db.RuleContextAsync(clock, req.DoctorId, req.Date, appointmentId: id, ct: ct);
        var errors = BookingRules.Validate(draft, await Context().ConfigureAwait(false));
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
            foreach (var r in await db.Reminders.Where(r => r.AppointmentId == a.Id && r.Status == ReminderState.Pending).ToListAsync(ct).ConfigureAwait(false))
            {
                r.ScheduledAt = ReminderPolicy.ScheduledAt(a.Date, a.StartMin, now);
                r.Attempts = 0;
                r.Error = null;
            }
        }
        var client = await ClientAsync(a.ClientId, ct).ConfigureAwait(false);
        if (changes.Count > 0)
        {
            AuditWriter.Append(db, clock, user.Actor(), "appointment.updated", "appointment", Id(a.Id),
                moved ? $"Moved {client.Name()} to {ClinicFormat.DateShort(a.Date)}, {ClinicFormat.Time(a.StartMin)}" : $"Updated {client.Name()}'s appointment", changes);
        }
        await SaveAsync(() => db.SaveChangesAsync(ct), async () => BookingRules.Validate(draft, await Context().ConfigureAwait(false))).ConfigureAwait(false);
        return a.ToDto(client, clock, user.Role);
    }

    public async Task<AppointmentDto> ChangeStatusAsync(CurrentUser user, int id, ChangeStatusRequest req, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(req);
        await using var lease = await gate.EnterAsync(db, ct).ConfigureAwait(false);
        var a = await FindAsync(user, id, ct).ConfigureAwait(false);
        if (!AppointmentStatusNames.TryParse(req.Status, out var to)) throw ApiProblemException.Field("status", "required", "Choose a status.");
        if (user.Role == StaffRole.Doctor && !StatusTransitions.DoctorTargets.Contains(to)) throw ApiProblemException.Forbidden();
        if (req.Version != a.Version) throw ApiProblemException.Concurrency();
        var from = a.Status;
        async Task<IReadOnlyList<RuleError>> Check()
        {
            var ctx = await db.RuleContextAsync(clock, a.DoctorId, a.Date.Iso(), appointmentId: a.Id, ct: ct).ConfigureAwait(false);
            var r = StatusTransitions.CanTransition(a.ToRule() with { Status = from }, to, ctx);
            return r.Ok ? [] : [new RuleError("status", r.Code!, r.Message!)];
        }
        var errors = await Check().ConfigureAwait(false);
        if (errors.Count > 0) throw ApiProblemException.Validation(errors);

        a.Status = to;
        if (to == AppointmentStatus.CheckedIn && from != AppointmentStatus.Done) a.ArrivedAtMin = clock.NowMin;
        if (to is AppointmentStatus.Confirmed or AppointmentStatus.NoShow or AppointmentStatus.Cancelled) a.ArrivedAtMin = null;
        a.Version++; a.UpdatedAt = clock.NowMinute; a.UpdatedBy = user.Email;
        var client = await ClientAsync(a.ClientId, ct).ConfigureAwait(false);
        AuditWriter.Append(db, clock, user.Actor(), "appointment.status_changed", "appointment", Id(a.Id),
            $"{client.Name()}: {from.Label} → {to.Label}", new() { ["status"] = new AuditChange(from.Label, to.Label) });
        await SaveAsync(() => db.SaveChangesAsync(ct), Check).ConfigureAwait(false);
        return a.ToDto(client, clock, user.Role);
    }

    /// <summary>
    /// Runs a write. A stale version → 409. A database-level overlap (another request won the slot between our check and
    /// our insert) → the same 400 the rules give, by re-running them against the committed data.
    /// </summary>
    private async Task SaveAsync(Func<Task> write, Func<Task<IReadOnlyList<RuleError>>> recheck)
    {
        try
        {
            await write().ConfigureAwait(false);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw ApiProblemException.Concurrency();
        }
        catch (DbUpdateException ex) when (ClinicDatabase.IsOverlapViolation(ex) || ClinicDatabase.IsUniqueViolation(ex))
        {
            db.ChangeTracker.Clear();
            var errors = await recheck().ConfigureAwait(false);
            throw errors.Count > 0
                ? ApiProblemException.Validation(errors)
                : ApiProblemException.Field("start", "overlap", "This time was just booked by someone else. Choose another time.");
        }
    }

    public async Task<AvailabilityDto> AvailabilityAsync(string? doctorId, string? date, string? serviceId, int? excludeId, CancellationToken ct)
    {
        var errors = new List<RuleError>();
        var doc = Catalog.FindDoctor(doctorId);
        var svc = Catalog.FindService(serviceId);
        if (doc is null) errors.Add(new("doctorId", "required", "Choose a doctor."));
        if (!ClinicCalendar.TryParseDate(date, out var day)) errors.Add(new("date", "required", "Choose a date."));
        if (svc is null) errors.Add(new("serviceId", "required", "Choose a service."));
        if (errors.Count > 0) throw ApiProblemException.Validation(errors);
        var (open, close) = ClinicCalendar.HoursFor(day);
        var rules = (await db.Appointments.AsNoTracking().Where(a => a.Date == day && a.DoctorId == doc!.Id).ToListAsync(ct).ConfigureAwait(false))
            .Select(a => a.ToRule()).ToList();
        var slots = new List<SlotDto>();
        for (var m = open; m + svc!.DurationMin <= close; m += Catalog.SlotMinutes)
        {
            var cand = new RuleAppointment(excludeId ?? -1, 0, doc!.Id, day, m, svc.DurationMin, AppointmentStatus.Confirmed);
            slots.Add(new SlotDto(ClinicCalendar.Hm(m), BookingRules.FindConflict(cand, rules) is not null,
                day < clock.Today || (day == clock.Today && m < clock.NowMin)));
        }
        return new AvailabilityDto(day.Iso(), doc!.Id, svc.Id, ClinicCalendar.Hm(open), ClinicCalendar.Hm(close), slots);
    }
}
