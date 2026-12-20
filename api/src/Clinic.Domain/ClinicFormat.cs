using System.Globalization;

namespace Clinic.Domain;

/// <summary>
/// en-US display text written out by hand so it is byte-identical to web/src/app/domain/format.ts
/// (no culture data, works under InvariantGlobalization).
/// </summary>
public static class ClinicFormat
{
    private static readonly string[] Weekdays = ["Sunday", "Monday", "Tuesday", "Wednesday", "Thursday", "Friday", "Saturday"];
    private static readonly string[] Months = ["January", "February", "March", "April", "May", "June", "July", "August", "September", "October", "November", "December"];

    private static (int H, int M, string Ap, string Hm) Parts(int minutes)
    {
        var h24 = minutes / 60 % 24;
        var m = minutes % 60;
        var ap = h24 < 12 ? "AM" : "PM";
        var h = h24 % 12 == 0 ? 12 : h24 % 12;
        return (h, m, ap, $"{h}:{m:00}");
    }

    /// <summary>"9:30 AM"</summary>
    public static string Time(int minutes) { var p = Parts(minutes); return $"{p.Hm} {p.Ap}"; }

    /// <summary>"9:30–10:15 AM" or "11:30 AM–12:15 PM".</summary>
    public static string Range(int start, int end)
    {
        var a = Parts(start);
        var b = Parts(end);
        return a.Ap == b.Ap ? $"{a.Hm}–{b.Hm} {b.Ap}" : $"{a.Hm} {a.Ap}–{b.Hm} {b.Ap}";
    }

    /// <summary>"Monday"</summary>
    public static string Weekday(DateOnly d) => Weekdays[(int)d.DayOfWeek];

    /// <summary>"Dec 21"</summary>
    public static string MonthDay(DateOnly d) => $"{Months[d.Month - 1][..3]} {d.Day}";

    /// <summary>"Mon, Dec 21"</summary>
    public static string DateShort(DateOnly d) => $"{Weekday(d)[..3]}, {MonthDay(d)}";

    /// <summary>"Monday, December 21, 2026"</summary>
    public static string DateLong(DateOnly d) => $"{Weekday(d)}, {Months[d.Month - 1]} {d.Day}, {d.Year}";

    /// <summary>Whole dollars from cents: "$1,005".</summary>
    public static string Money(long cents) =>
        "$" + Math.Round(cents / 100m, MidpointRounding.AwayFromZero).ToString("#,0", CultureInfo.InvariantCulture);
}
