namespace Clinic.Domain;

/// <summary>The slice of an appointment the rules need. Start/Duration are minutes.</summary>
public sealed record RuleAppointment(int Id, int ClientId, string DoctorId, DateOnly Date, int Start, int Duration, AppointmentStatus Status)
{
    public int End => Start + Duration;
}

public sealed record RuleClient(int Id, string FirstName, string LastName, string Phone);

/// <summary>Current data and the clinic clock. The API loads only the rows that matter (same doctor/date, phone match).</summary>
public sealed record RuleContext(IReadOnlyList<RuleAppointment> Appointments, IReadOnlyList<RuleClient> Clients, DateOnly Today, int NowMin);

public sealed record NewClientDraft(string? FirstName, string? LastName, string? Phone);

/// <summary>Create (Id null) or edit. Date is 'YYYY-MM-DD', Start is 'HH:mm', exactly as the API receives them.</summary>
public sealed record BookingDraft(
    int? Id = null, int? ClientId = null, NewClientDraft? NewClient = null, string? ServiceId = null,
    string? DoctorId = null, string? Date = null, string? Start = null, string? Notes = null);

/// <summary>Field = DTO property name, Code = stable machine code, Message = exact text shown to the user.</summary>
public sealed record RuleError(string Field, string Code, string Message);

/// <summary>Booking validation with the exact user-facing messages. Mirror of web/src/app/domain/rules.ts.</summary>
public static class BookingRules
{
    private const int NewId = -1;

    /// <summary>Same doctor and date, both blocking, different ids, intersecting ranges (back-to-back is fine).</summary>
    public static bool Overlaps(RuleAppointment a, RuleAppointment b) =>
        a.DoctorId == b.DoctorId && a.Date == b.Date && a.Status.IsBlocking && b.Status.IsBlocking &&
        a.Id != b.Id && a.Start < b.End && b.Start < a.End;

    public static bool HasStarted(DateOnly date, int start, DateOnly today, int nowMin) =>
        date < today || (date == today && start <= nowMin);

    public static RuleAppointment? FindConflict(RuleAppointment candidate, IEnumerable<RuleAppointment> all) =>
        all.FirstOrDefault(b => Overlaps(candidate, b));

    public static IReadOnlyList<RuleError> Validate(BookingDraft draft, RuleContext ctx)
    {
        ArgumentNullException.ThrowIfNull(draft);
        ArgumentNullException.ThrowIfNull(ctx);
        var errors = new List<RuleError>();
        void Add(string field, string code, string message) => errors.Add(new RuleError(field, code, message));

        var original = draft.Id is { } id ? ctx.Appointments.FirstOrDefault(a => a.Id == id) : null;

        if (original is null || draft.ClientId is not null || draft.NewClient is not null)
        {
            if (draft.NewClient is { } nc)
            {
                var first = (nc.FirstName ?? "").Trim();
                var last = (nc.LastName ?? "").Trim();
                var phone = (nc.Phone ?? "").Trim();
                if (first.Length == 0) Add("firstName", "required", "Enter first name.");
                else if (first.Length > Catalog.NameMax) Add("firstName", "too_long", $"Keep the first name under {Catalog.NameMax} characters.");
                if (last.Length == 0) Add("lastName", "required", "Enter last name.");
                else if (last.Length > Catalog.NameMax) Add("lastName", "too_long", $"Keep the last name under {Catalog.NameMax} characters.");
                if (phone.Length == 0) Add("phone", "required", "Enter a phone number.");
                else if (ClientRules.NormalizePhone(phone) is not { } digits) Add("phone", "invalid", "Enter a valid 10-digit phone number.");
                else if (ctx.Clients.FirstOrDefault(c => ClientRules.DigitsOnly(c.Phone) == digits) is { } dup)
                {
                    Add("phone", "duplicate", $"A client with this phone already exists: {ClientRules.Name(dup.FirstName, dup.LastName)}.");
                }
            }
            else if (draft.ClientId is not { } cid || !ctx.Clients.Any(c => c.Id == cid))
            {
                Add("clientId", "required", "Choose a client.");
            }
        }

        var svc = Catalog.FindService(draft.ServiceId);
        var doc = Catalog.FindDoctor(draft.DoctorId);
        DateOnly? date = ClinicCalendar.TryParseDate(draft.Date, out var parsed) ? parsed : null;
        var startRaw = ClinicCalendar.ParseHm(draft.Start);
        int? start = startRaw is { } sr && sr % Catalog.SlotMinutes == 0 ? sr : null;
        if (svc is null) Add("serviceId", "required", "Choose a service.");
        if (doc is null) Add("doctorId", "required", "Choose a doctor.");
        if (date is null) Add("date", "required", "Choose a date.");
        if (start is null) Add("start", "required", "Choose a time.");

        if (svc is not null && doc is not null && !doc.ServiceIds.Contains(svc.Id))
        {
            Add("serviceId", "not_offered", $"{doc.Name} doesn't offer {svc.Name}.");
        }

        if (date is { } d && start is { } s)
        {
            var (open, close) = ClinicCalendar.HoursFor(d);
            var duration = svc?.DurationMin ?? Catalog.SlotMinutes;
            var timeOk = true;
            if (s < open)
            {
                Add("start", "outside_hours", $"Outside working hours ({ClinicFormat.Time(open)}–{ClinicFormat.Time(close)} on {ClinicFormat.Weekday(d)}).");
                timeOk = false;
            }
            else if (s + duration > close)
            {
                Add("start", "after_close", $"Ends after closing time ({ClinicFormat.Time(close)}).");
                timeOk = false;
            }

            var changedWhen = original is null || original.Date != d || original.Start != s;
            var moved = original is not null && (changedWhen || (doc is not null && original.DoctorId != doc.Id));
            // Checked-in, done and no-show visits stay where they happened: only confirmed (or cancelled) ones can move.
            if (original is not null && moved && original.Status is not (AppointmentStatus.Confirmed or AppointmentStatus.Cancelled))
            {
                var field = original.Date != d ? "date" : original.Start != s ? "start" : "doctorId";
                Add(field, "not_movable", "Only confirmed appointments can be moved.");
                timeOk = false;
            }
            if (timeOk && changedWhen && (d < ctx.Today || (d == ctx.Today && s < ctx.NowMin)))
            {
                Add("start", "past", "This time has already passed.");
                timeOk = false;
            }

            var status = original?.Status ?? AppointmentStatus.Confirmed;
            if (timeOk && svc is not null && doc is not null && status.IsBlocking)
            {
                var candidate = new RuleAppointment(original?.Id ?? NewId, 0, doc.Id, d, s, svc.DurationMin, status);
                if (FindConflict(candidate, ctx.Appointments) is { } hit)
                {
                    var who = ctx.Clients.FirstOrDefault(c => c.Id == hit.ClientId);
                    var name = who is null ? "Unknown client" : ClientRules.Name(who.FirstName, who.LastName);
                    Add("start", "overlap", $"{doc.Name} is already booked {ClinicFormat.Range(hit.Start, hit.End)} with {name}.");
                }
            }
        }

        if (draft.Notes is { Length: > Catalog.NotesMax })
        {
            Add("notes", "too_long", $"Keep notes under {Catalog.NotesMax} characters.");
        }
        return errors;
    }
}
