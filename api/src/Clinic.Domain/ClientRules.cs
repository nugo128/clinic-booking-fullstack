using System.Globalization;
using System.Text;

namespace Clinic.Domain;

/// <summary>Client naming, search keys and US phone normalisation.</summary>
public static class ClientRules
{
    public static string Name(string firstName, string lastName) => $"{firstName} {lastName}";

    // Latin letters with diacritics and their base letter (Latin-1 Supplement + Latin Extended-A), generated from Unicode NFD.
    // A table instead of string.Normalize keeps search identical under InvariantGlobalization (no ICU in the container).
    private const string Accented = "ÀÁÂÃÄÅÇÈÉÊËÌÍÎÏÑÒÓÔÕÖÙÚÛÜÝàáâãäåçèéêëìíîïñòóôõöùúûüýÿĀāĂăĄąĆćĈĉĊċČčĎďĒēĔĕĖėĘęĚěĜĝĞğĠġĢģĤĥĨĩĪīĬĭĮįİĴĵĶķĹĺĻļĽľŃńŅņŇňŌōŎŏŐőŔŕŖŗŘřŚśŜŝŞşŠšŢţŤťŨũŪūŬŭŮůŰűŲųŴŵŶŷŸŹźŻżŽž";
    private const string Plain = "AAAAAACEEEEIIIINOOOOOUUUUYaaaaaaceeeeiiiinooooouuuuyyAaAaAaCcCcCcCcDdEeEeEeEeEeGgGgGgGgHhIiIiIiIiIJjKkLlLlLlNnNnNnOoOoOoRrRrRrSsSsSsSsTtTtUuUuUuUuUuUuWwYyYZzZzZz";

    /// <summary>Lower-case, trimmed, accents removed: "Zoë Muñoz" → "zoe munoz". Stored as clients.search_key.</summary>
    public static string SearchKey(string? s)
    {
        if (string.IsNullOrEmpty(s))
        {
            return "";
        }
        var sb = new StringBuilder(s.Length);
        foreach (var ch in s)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark)
            {
                continue; // already-decomposed input
            }
            var i = ch < 0xC0 ? -1 : Accented.IndexOf(ch, StringComparison.Ordinal);
            sb.Append(char.ToLowerInvariant(i < 0 ? ch : Plain[i]));
        }
        return sb.ToString().Trim();
    }

    /// <summary>Sort key "last first" (accent- and case-insensitive), as the client list is ordered.</summary>
    public static string SortKey(string firstName, string lastName) => $"{SearchKey(lastName)} {SearchKey(firstName)}";

    public static string DigitsOnly(string? s) => s is null ? "" : string.Concat(s.Where(char.IsAsciiDigit));

    /// <summary>The 10 digits of a US phone (a leading country code 1 is dropped), or null.</summary>
    public static string? NormalizePhone(string? s)
    {
        var d = DigitsOnly(s);
        if (d.Length == 11 && d[0] == '1')
        {
            d = d[1..];
        }
        return d.Length == 10 ? d : null;
    }

    /// <summary>(415) 555-0142</summary>
    public static string FormatPhone(string digits) => $"({digits[..3]}) {digits[3..6]}-{digits[6..]}";
}
