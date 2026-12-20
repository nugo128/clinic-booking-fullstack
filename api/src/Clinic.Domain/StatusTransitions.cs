namespace Clinic.Domain;

public sealed record TransitionResult(bool Ok, string? Code, string? Message)
{
    public static TransitionResult Allowed { get; } = new(true, null, null);
}

public sealed record MainAction(AppointmentStatus To, string Label);

/// <summary>Status graph plus date conditions. Mirror of canTransition in web/src/app/domain/rules.ts.</summary>
public static class StatusTransitions
{
    private static readonly Dictionary<AppointmentStatus, AppointmentStatus[]> Table = new()
    {
        [AppointmentStatus.Confirmed] = [AppointmentStatus.CheckedIn, AppointmentStatus.Done, AppointmentStatus.NoShow, AppointmentStatus.Cancelled],
        [AppointmentStatus.CheckedIn] = [AppointmentStatus.Done, AppointmentStatus.Confirmed],
        [AppointmentStatus.Done] = [AppointmentStatus.CheckedIn],
        [AppointmentStatus.NoShow] = [AppointmentStatus.Confirmed, AppointmentStatus.CheckedIn],
        [AppointmentStatus.Cancelled] = [AppointmentStatus.Confirmed],
    };

    /// <summary>Doctors may only record what happened in the room.</summary>
    public static IReadOnlySet<AppointmentStatus> DoctorTargets { get; } =
        new HashSet<AppointmentStatus> { AppointmentStatus.CheckedIn, AppointmentStatus.Done, AppointmentStatus.NoShow };

    public static TransitionResult CanTransition(RuleAppointment appt, AppointmentStatus to, RuleContext ctx, bool checkOverlap = true)
    {
        ArgumentNullException.ThrowIfNull(appt);
        ArgumentNullException.ThrowIfNull(ctx);
        const string NotToday = "Only today's appointments can be checked in.";
        var from = appt.Status;
        if (!Table[from].Contains(to)) return new(false, "not_allowed", "That status change isn't allowed right now.");
        var isToday = appt.Date == ctx.Today;
        var started = BookingRules.HasStarted(appt.Date, appt.Start, ctx.Today, ctx.NowMin);
        if (from == AppointmentStatus.Confirmed && to == AppointmentStatus.CheckedIn && !isToday) return new(false, "not_today", NotToday);
        if (from == AppointmentStatus.Confirmed && to is AppointmentStatus.Done or AppointmentStatus.NoShow && !started)
        {
            return new(false, "not_started", "This appointment hasn't started yet.");
        }
        if (from == AppointmentStatus.NoShow && to == AppointmentStatus.CheckedIn && !isToday) return new(false, "not_today", NotToday);
        if (from == AppointmentStatus.Cancelled && to == AppointmentStatus.Confirmed && started)
        {
            return new(false, "started", "Can't restore: this time has already passed.");
        }
        if (checkOverlap && to.IsBlocking && !from.IsBlocking && BookingRules.FindConflict(appt with { Status = to }, ctx.Appointments) is not null)
        {
            var doctor = Catalog.FindDoctor(appt.DoctorId)?.ShortName ?? "the doctor";
            return new(false, "overlap", $"Can't change status: {doctor} is already booked then.");
        }
        return TransitionResult.Allowed;
    }

    /// <summary>Targets allowed now for this role (overlaps ignored; the actual change re-checks them).</summary>
    public static IReadOnlyList<AppointmentStatus> Allowed(RuleAppointment appt, RuleContext ctx, StaffRole role)
    {
        ArgumentNullException.ThrowIfNull(appt);
        return [.. Table[appt.Status].Where(to => (role != StaffRole.Doctor || DoctorTargets.Contains(to)) && CanTransition(appt, to, ctx, checkOverlap: false).Ok)];
    }

    /// <summary>One-click action on the schedule: Check in (confirmed, today) or Done (checked in).</summary>
    public static MainAction? MainActionFor(AppointmentStatus status, DateOnly date, DateOnly today) => status switch
    {
        AppointmentStatus.Confirmed when date == today => new(AppointmentStatus.CheckedIn, "Check in"),
        AppointmentStatus.CheckedIn => new(AppointmentStatus.Done, "Done"),
        _ => null,
    };
}
