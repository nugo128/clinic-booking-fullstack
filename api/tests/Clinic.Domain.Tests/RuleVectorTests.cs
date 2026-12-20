using System.Globalization;
using System.Text.Json;
using static Clinic.Domain.Tests.SharedVectors;

namespace Clinic.Domain.Tests;

/// <summary>Every vector in shared/rule-cases.json, run against the C# domain (Vitest runs the same file against TS).</summary>
public sealed class RuleVectorTests
{
    public static TheoryData<string> ValidateCases => Names("validate");
    public static TheoryData<string> TransitionCases => Names("transitions");
    public static TheoryData<string> OverlapCases => Names("overlaps");

    [Theory]
    [MemberData(nameof(ValidateCases))]
    public void ValidateBooking(string name)
    {
        var c = Find("validate", "name", name);
        var expected = c.GetProperty("errors").EnumerateArray()
            .Select(e => new RuleError(Str(e, "field")!, Str(e, "code")!, Str(e, "message")!)).ToList();
        var actual = BookingRules.Validate(Draft(c.GetProperty("draft")), Context);
        Assert.Equal(expected, actual);
    }

    [Theory]
    [MemberData(nameof(TransitionCases))]
    public void CanTransition(string name)
    {
        var c = Find("transitions", "name", name);
        var r = StatusTransitions.CanTransition(AppointmentById(c.GetProperty("appointmentId").GetInt32()), AppointmentStatusNames.Parse(Str(c, "to")!), Context);
        Assert.Equal(new TransitionResult(c.GetProperty("ok").GetBoolean(), Str(c, "code"), Str(c, "message")), r);
    }

    [Fact]
    public void AllowedTransitionsPerRole()
    {
        foreach (var c in Root.GetProperty("allowedTransitions").EnumerateArray())
        {
            var role = Enum.Parse<StaffRole>(Str(c, "role")!);
            var expected = c.GetProperty("expected").EnumerateArray().Select(x => x.GetString()!).ToList();
            var actual = StatusTransitions.Allowed(AppointmentById(c.GetProperty("appointmentId").GetInt32()), Context, role).Select(s => s.Wire).ToList();
            Assert.Equal(expected, actual);
        }
    }

    [Fact]
    public void MainAction()
    {
        foreach (var c in Root.GetProperty("mainAction").EnumerateArray())
        {
            var a = AppointmentById(c.GetProperty("appointmentId").GetInt32());
            var actual = StatusTransitions.MainActionFor(a.Status, a.Date, Context.Today);
            var e = c.GetProperty("expected");
            if (e.ValueKind == JsonValueKind.Null)
            {
                Assert.Null(actual);
            }
            else
            {
                Assert.Equal(new MainAction(AppointmentStatusNames.Parse(Str(e, "to")!), Str(e, "label")!), actual);
            }
        }
    }

    [Theory]
    [MemberData(nameof(OverlapCases))]
    public void Overlaps(string name)
    {
        var c = Find("overlaps", "name", name);
        var a = Appointment(c.GetProperty("a"));
        var b = Appointment(c.GetProperty("b"));
        var expected = c.GetProperty("expected").GetBoolean();
        Assert.Equal(expected, BookingRules.Overlaps(a, b));
        Assert.Equal(expected, BookingRules.Overlaps(b, a));
    }

    [Fact]
    public void OpeningHours()
    {
        foreach (var c in Root.GetProperty("hours").EnumerateArray())
        {
            var date = DateOnly.ParseExact(Str(c, "date")!, "yyyy-MM-dd", CultureInfo.InvariantCulture);
            Assert.Equal((c.GetProperty("open").GetInt32(), c.GetProperty("close").GetInt32()), ClinicCalendar.HoursFor(date));
        }
    }

    [Fact]
    public void Formatting()
    {
        var f = Root.GetProperty("format");
        static DateOnly D(JsonElement e) => DateOnly.ParseExact(e.GetString()!, "yyyy-MM-dd", CultureInfo.InvariantCulture);
        foreach (var r in f.GetProperty("range").EnumerateArray()) Assert.Equal(r[2].GetString(), ClinicFormat.Range(r[0].GetInt32(), r[1].GetInt32()));
        foreach (var r in f.GetProperty("time").EnumerateArray()) Assert.Equal(r[1].GetString(), ClinicFormat.Time(r[0].GetInt32()));
        foreach (var r in f.GetProperty("dateShort").EnumerateArray()) Assert.Equal(r[1].GetString(), ClinicFormat.DateShort(D(r[0])));
        foreach (var r in f.GetProperty("dateLong").EnumerateArray()) Assert.Equal(r[1].GetString(), ClinicFormat.DateLong(D(r[0])));
        foreach (var r in f.GetProperty("addDays").EnumerateArray()) Assert.Equal(D(r[2]), D(r[0]).AddDays(r[1].GetInt32()));
        foreach (var r in f.GetProperty("money").EnumerateArray()) Assert.Equal(r[1].GetString(), ClinicFormat.Money(r[0].GetInt64()));
    }

    [Fact]
    public void Reminders()
    {
        var rem = Root.GetProperty("reminders");
        foreach (var c in rem.GetProperty("text").EnumerateArray())
        {
            var date = DateOnly.ParseExact(Str(c, "date")!, "yyyy-MM-dd", CultureInfo.InvariantCulture);
            Assert.Equal(Str(c, "expected"), ReminderPolicy.Text(Str(c, "firstName")!, Str(c, "serviceId")!, Str(c, "doctorId")!, date, c.GetProperty("start").GetInt32()));
        }
        foreach (var c in rem.GetProperty("schedule").EnumerateArray())
        {
            var date = DateOnly.ParseExact(Str(c, "date")!, "yyyy-MM-dd", CultureInfo.InvariantCulture);
            var at = ReminderPolicy.ScheduledAt(date, c.GetProperty("start").GetInt32(), ClinicCalendar.ParseLocalStamp(Str(c, "now")!));
            Assert.Equal(Str(c, "expected"), ClinicCalendar.LocalStamp(at));
        }
        foreach (var c in rem.GetProperty("retry").EnumerateArray())
        {
            Assert.Equal(Int(c, "expected"), ReminderPolicy.RetryDelayMinutes(c.GetProperty("attempts").GetInt32(), c.GetProperty("permanent").GetBoolean()));
        }
    }

    [Fact]
    public void WeeklyStats()
    {
        var s = Root.GetProperty("stats");
        static DateOnly D(string v) => DateOnly.ParseExact(v, "yyyy-MM-dd", CultureInfo.InvariantCulture);
        foreach (var w in s.GetProperty("weeks").EnumerateArray())
        {
            Assert.Equal((D(Str(w, "from")!), D(Str(w, "to")!)), StatsCalculator.WeekRange(D(Str(w, "today")!), Str(w, "which") == "last"));
        }
        var appts = s.GetProperty("appointments").EnumerateArray().Select(a => new StatsAppointment(
            D(Str(a, "date")!), a.GetProperty("start").GetInt32(), Str(a, "serviceId")!, a.GetProperty("priceCents").GetInt32(),
            AppointmentStatusNames.Parse(Str(a, "status")!))).ToList();
        foreach (var c in s.GetProperty("cases").EnumerateArray())
        {
            var r = StatsCalculator.Compute(appts, D(Str(c, "from")!), D(Str(c, "to")!));
            var e = c.GetProperty("expected");
            Assert.Equal(e.GetProperty("bookings").GetInt32(), r.Bookings);
            Assert.Equal(e.GetProperty("cancellations").GetInt32(), r.Cancellations);
            Assert.Equal(e.GetProperty("noShows").GetInt32(), r.NoShows);
            Assert.Equal(e.GetProperty("doneCount").GetInt32(), r.DoneCount);
            Assert.Equal(e.GetProperty("noShowRate").ValueKind == JsonValueKind.Null ? null : e.GetProperty("noShowRate").GetDouble(), r.NoShowRate);
            Assert.Equal(e.GetProperty("revenueDoneCents").GetInt64(), r.RevenueDoneCents);
            Assert.Equal(e.GetProperty("revenueProjectedCents").GetInt64(), r.RevenueProjectedCents);
            Assert.Equal(e.GetProperty("days").EnumerateArray().Select(x => x.GetInt32()), r.Days.Select(x => x.Count));
            Assert.Equal(e.GetProperty("hours").EnumerateArray().Select(x => x.GetInt32()), r.Hours.Select(x => x.Count));
            Assert.Equal(
                e.GetProperty("services").EnumerateArray().Select(x => $"{Str(x, "id")}:{x.GetProperty("doneCents").GetInt64()}:{x.GetProperty("projectedCents").GetInt64()}"),
                r.Services.Select(x => $"{x.Id}:{x.DoneCents}:{x.ProjectedCents}"));
        }
    }
}
