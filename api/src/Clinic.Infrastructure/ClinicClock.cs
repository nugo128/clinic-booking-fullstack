using System.Globalization;
using Clinic.Domain;
using Microsoft.Extensions.Options;

namespace Clinic.Infrastructure;

public sealed class ClinicOptions
{
    /// <summary>IANA zone the clinic works in; all dates/times in the API are wall-clock times there.</summary>
    public string TimeZone { get; set; } = "America/Los_Angeles";

    /// <summary>Optional "YYYY-MM-DDTHH:mm" start time for demos and e2e (the clock keeps running from there).</summary>
    public string? FixedNow { get; set; }
}

/// <summary>The clinic's "now". Nothing else reads the system clock; tests swap the TimeProvider.</summary>
public sealed class ClinicClock
{
    private readonly TimeProvider _time;
    private readonly TimeZoneInfo _zone;
    private readonly TimeSpan _shift;

    public ClinicClock(TimeProvider time, IOptions<ClinicOptions> options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _time = time;
        _zone = TimeZoneInfo.FindSystemTimeZoneById(options.Value.TimeZone);
        if (!string.IsNullOrWhiteSpace(options.Value.FixedNow))
        {
            var target = DateTime.ParseExact(options.Value.FixedNow, "yyyy-MM-dd'T'HH:mm", CultureInfo.InvariantCulture);
            _shift = target - TimeZoneInfo.ConvertTime(time.GetUtcNow(), _zone).DateTime;
        }
    }

    public string TimeZoneId => _zone.Id;

    public DateTimeOffset UtcNow => _time.GetUtcNow() + _shift;

    /// <summary>Clinic-local wall time (Kind = Unspecified).</summary>
    public DateTime Now => DateTime.SpecifyKind(TimeZoneInfo.ConvertTime(_time.GetUtcNow(), _zone).DateTime + _shift, DateTimeKind.Unspecified);

    public DateOnly Today => DateOnly.FromDateTime(Now);

    public int NowMin => (Now.Hour * 60) + Now.Minute;

    /// <summary>Clinic-local minute precision, as the rules use it.</summary>
    public DateTime NowMinute => ClinicCalendar.At(Today, NowMin);
}
