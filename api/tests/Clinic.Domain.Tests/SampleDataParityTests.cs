using System.Globalization;

namespace Clinic.Domain.Tests;

/// <summary>The C# generator must reproduce the TypeScript generator row for row (shared snapshot).</summary>
public sealed class SampleDataParityTests
{
    private static string Line(params object?[] parts) => string.Join('|', parts.Select(p => p switch
    {
        null => "",
        DateOnly d => ClinicCalendar.IsoDate(d),
        DateTime t => ClinicCalendar.LocalStamp(t),
        AppointmentStatus s => s.Wire,
        SampleReminderStatus r => r.ToString().ToLowerInvariant(),
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        _ => p.ToString(),
    }));

    [Fact]
    public void MatchesTypeScriptSnapshot()
    {
        var data = SampleDataGenerator.Generate(new DateOnly(2026, 12, 21), 630);
        var actual = data.Clients.Select(c => Line("c", c.Id, c.FirstName, c.LastName, c.Phone, c.Email, c.BirthYear, c.CreatedAt))
            .Concat(data.Appointments.Select(a => Line("a", a.Id, a.ClientId, a.DoctorId, a.ServiceId, a.Date, a.Start, a.Duration, a.PriceCents, a.Status, a.ArrivedAt, a.Notes, a.CreatedAt)))
            .Concat(data.Reminders.Select(r => Line("r", r.Id, r.AppointmentId, r.Status, r.ScheduledAt, r.Attempts, r.SentAt, r.AttemptedAt, r.Error)))
            .ToList();
        var expected = SharedVectors.SampleSnapshot.GetProperty("lines").EnumerateArray().Select(x => x.GetString()).ToList();
        Assert.Equal(expected.Count, actual.Count);
        for (var i = 0; i < expected.Count; i++) Assert.Equal(expected[i], actual[i]);
    }

    [Fact]
    public void HasTheExpectedShape()
    {
        var data = SampleDataGenerator.Generate(new DateOnly(2026, 12, 21), 630);
        Assert.Equal(120, data.Clients.Count);
        Assert.Equal(2, data.Clients.Count(c => ClientRules.NormalizePhone(c.Phone) is null));
        var blocking = data.Appointments.Where(a => a.Status.IsBlocking)
            .Select(a => new RuleAppointment(a.Id, a.ClientId, a.DoctorId, a.Date, a.Start, a.Duration, a.Status)).ToList();
        Assert.DoesNotContain(blocking, a => blocking.Any(b => BookingRules.Overlaps(a, b)));
    }
}
