namespace Clinic.Domain;

/// <summary>Appointment status. Wire names (JSON, database) are snake_case: <c>checked_in</c>, <c>no_show</c>.</summary>
public enum AppointmentStatus { Confirmed, CheckedIn, Done, NoShow, Cancelled }

/// <summary>Staff roles used by the API and the web app.</summary>
public enum StaffRole { FrontDesk, Doctor, Admin }

public static class AppointmentStatusNames
{
    private static readonly Dictionary<string, AppointmentStatus> ByWire = new(StringComparer.Ordinal)
    {
        ["confirmed"] = AppointmentStatus.Confirmed,
        ["checked_in"] = AppointmentStatus.CheckedIn,
        ["done"] = AppointmentStatus.Done,
        ["no_show"] = AppointmentStatus.NoShow,
        ["cancelled"] = AppointmentStatus.Cancelled,
    };

    /// <summary>Parses a wire name; false for anything else.</summary>
    public static bool TryParse(string? wire, out AppointmentStatus status) => ByWire.TryGetValue(wire ?? "", out status);

    public static AppointmentStatus Parse(string wire) =>
        TryParse(wire, out var s) ? s : throw new ArgumentOutOfRangeException(nameof(wire), wire, "Unknown appointment status.");

    // C# 14 extension members: status.Wire, status.Label, status.IsBlocking read like properties.
    extension(AppointmentStatus status)
    {
        /// <summary>snake_case name used in JSON and the database.</summary>
        public string Wire => status switch
        {
            AppointmentStatus.Confirmed => "confirmed",
            AppointmentStatus.CheckedIn => "checked_in",
            AppointmentStatus.Done => "done",
            AppointmentStatus.NoShow => "no_show",
            AppointmentStatus.Cancelled => "cancelled",
            _ => throw new ArgumentOutOfRangeException(nameof(status)),
        };

        /// <summary>Label shown in the UI ("Checked in", "No-show").</summary>
        public string Label => status switch
        {
            AppointmentStatus.Confirmed => "Confirmed",
            AppointmentStatus.CheckedIn => "Checked in",
            AppointmentStatus.Done => "Done",
            AppointmentStatus.NoShow => "No-show",
            AppointmentStatus.Cancelled => "Cancelled",
            _ => throw new ArgumentOutOfRangeException(nameof(status)),
        };

        /// <summary>Confirmed, checked-in and done occupy their slot; no-show and cancelled free it.</summary>
        public bool IsBlocking => status is AppointmentStatus.Confirmed or AppointmentStatus.CheckedIn or AppointmentStatus.Done;
    }
}

public sealed record Doctor(string Id, string Name, string ShortName, string LastName, string Specialty, IReadOnlyList<string> ServiceIds);

public sealed record Service(string Id, string Name, string SmsName, int DurationMin, int PriceCents);

/// <summary>Clinic reference data (seeded into the database, mirrored in web/src/app/domain/constants.ts).</summary>
public static class Catalog
{
    public const int SlotMinutes = 15;
    public const int NameMax = 60;
    public const int NotesMax = 300;
    public const string ClinicPhone = "(415) 555-0100";

    public static IReadOnlyList<Doctor> Doctors { get; } =
    [
        new("d1", "Dr. Maya Okafor", "Dr. Okafor", "Okafor", "Family medicine", ["s1", "s2", "s3", "s5"]),
        new("d2", "Dr. Daniel Reyes", "Dr. Reyes", "Reyes", "Pediatrics", ["s1", "s2", "s4", "s5"]),
        new("d3", "Dr. Hannah Lindqvist", "Dr. Lindqvist", "Lindqvist", "Dermatology", ["s2", "s6", "s7"]),
        new("d4", "Dr. Samuel Brooks", "Dr. Brooks", "Brooks", "Sports medicine", ["s1", "s2", "s8"]),
    ];

    public static IReadOnlyList<Service> Services { get; } =
    [
        new("s1", "GP consultation", "GP consultation", 30, 8500),
        new("s2", "Follow-up visit", "follow-up visit", 15, 4500),
        new("s3", "Annual physical", "annual physical", 60, 18000),
        new("s4", "Child wellness check", "child wellness check", 30, 9500),
        new("s5", "Vaccination", "vaccination", 15, 4000),
        new("s6", "Skin check", "skin check", 30, 12000),
        new("s7", "Mole removal", "mole removal", 45, 26000),
        new("s8", "Physio session", "physio session", 45, 11000),
    ];

    private static readonly Dictionary<string, Doctor> DoctorById = Doctors.ToDictionary(d => d.Id, StringComparer.Ordinal);
    private static readonly Dictionary<string, Service> ServiceById = Services.ToDictionary(s => s.Id, StringComparer.Ordinal);

    public static Doctor? FindDoctor(string? id) => id is not null && DoctorById.TryGetValue(id, out var d) ? d : null;

    public static Service? FindService(string? id) => id is not null && ServiceById.TryGetValue(id, out var s) ? s : null;
}
