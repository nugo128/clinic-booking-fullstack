using System.Globalization;

namespace Clinic.Domain;

/// <summary>Opening hours, 'YYYY-MM-DD' / 'HH:mm' parsing. Times are clinic-local minutes from midnight.</summary>
public static class ClinicCalendar
{
    /// <summary>Mon–Fri 08:00–18:00, Sat–Sun 09:00–14:00.</summary>
    public static (int Open, int Close) HoursFor(DateOnly date) =>
        date.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday ? (9 * 60, 14 * 60) : (8 * 60, 18 * 60);

    /// <summary>Strict 'YYYY-MM-DD'; rejects impossible dates such as 2026-02-30.</summary>
    public static bool TryParseDate(string? s, out DateOnly date) =>
        DateOnly.TryParseExact(s, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date);

    /// <summary>Strict 24-hour 'HH:mm' to minutes, or null.</summary>
    public static int? ParseHm(string? s)
    {
        if (s is not { Length: 5 } || s[2] != ':' || !char.IsAsciiDigit(s[0]) || !char.IsAsciiDigit(s[1]) || !char.IsAsciiDigit(s[3]) || !char.IsAsciiDigit(s[4]))
        {
            return null;
        }
        var h = ((s[0] - '0') * 10) + (s[1] - '0');
        var m = ((s[3] - '0') * 10) + (s[4] - '0');
        return h < 24 && m < 60 ? (h * 60) + m : null;
    }

    /// <summary>Minutes to 'HH:mm'.</summary>
    public static string Hm(int minutes) => $"{minutes / 60:00}:{minutes % 60:00}";

    public static string IsoDate(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    /// <summary>Clinic-local date + minutes as a DateTime (Kind = Unspecified); minutes may roll the day.</summary>
    public static DateTime At(DateOnly date, int minutes) => date.ToDateTime(TimeOnly.MinValue).AddMinutes(minutes);

    /// <summary>'YYYY-MM-DDTHH:mm' (clinic-local), the format used in DTOs and test vectors.</summary>
    public static string LocalStamp(DateTime local) => local.ToString("yyyy-MM-dd'T'HH:mm", CultureInfo.InvariantCulture);

    public static DateTime ParseLocalStamp(string s) =>
        DateTime.ParseExact(s, "yyyy-MM-dd'T'HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None);
}
