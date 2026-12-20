using Clinic.Domain;
using Microsoft.AspNetCore.Identity;

namespace Clinic.Infrastructure;

/// <summary>Demo-only staff accounts (README + sign-in page). Seeded only when Demo:Seed is true.</summary>
public static class DemoAccounts
{
    /// <summary>Printed in the README on purpose: sample data, no real users. Never use outside the demo.</summary>
    public const string Password = "Demo123!";

    public static IReadOnlyList<(string Id, string Email, string Name, StaffRole Role, string? DoctorId)> All { get; } =
    [
        ("u-frontdesk", "frontdesk@linden.demo", "Front desk", StaffRole.FrontDesk, null),
        ("u-okafor", "dr.okafor@linden.demo", "Dr. Maya Okafor", StaffRole.Doctor, "d1"),
        ("u-reyes", "dr.reyes@linden.demo", "Dr. Daniel Reyes", StaffRole.Doctor, "d2"),
        ("u-lindqvist", "dr.lindqvist@linden.demo", "Dr. Hannah Lindqvist", StaffRole.Doctor, "d3"),
        ("u-brooks", "dr.brooks@linden.demo", "Dr. Samuel Brooks", StaffRole.Doctor, "d4"),
        ("u-admin", "admin@linden.demo", "Clinic admin", StaffRole.Admin, null),
    ];

    public static List<UserRecord> Create(IPasswordHasher<UserRecord> hasher)
    {
        ArgumentNullException.ThrowIfNull(hasher);
        return [.. All.Select(a =>
        {
            var u = new UserRecord { Id = a.Id, Email = a.Email, DisplayName = a.Name, Role = a.Role, DoctorId = a.DoctorId, PasswordHash = "" };
            u.PasswordHash = hasher.HashPassword(u, Password);
            return u;
        })];
    }
}
