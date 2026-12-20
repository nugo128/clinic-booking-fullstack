using System.Security.Claims;
using Clinic.Domain;
using Microsoft.AspNetCore.Authentication.BearerToken;

namespace Clinic.Api.Infrastructure;

/// <summary>
/// Auth with ASP.NET Core's built-in bearer tokens (BearerTokenHandler, Data Protection-encrypted, 60 min).
/// Same "Authorization: Bearer …" contract the JwtBearer version uses, so the web app doesn't change.
/// </summary>
public static class Auth
{
    public const string Scheme = BearerTokenDefaults.AuthenticationScheme;
    public const string CanBook = nameof(CanBook);
    public const string CanManage = nameof(CanManage);
    public const string AdminOnly = nameof(AdminOnly);
    public const string Staff = nameof(Staff);
    public const string DoctorIdClaim = "doctor_id";
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(60);

    public static IServiceCollection AddClinicAuth(this IServiceCollection services)
    {
        services.AddAuthentication(Scheme).AddBearerToken(Scheme, o => o.BearerTokenExpiration = Lifetime);
        services.AddAuthorizationBuilder()
            .AddPolicy(Staff, p => p.RequireAuthenticatedUser())
            .AddPolicy(CanBook, p => p.RequireRole(nameof(StaffRole.FrontDesk), nameof(StaffRole.Admin)))
            .AddPolicy(CanManage, p => p.RequireRole(nameof(StaffRole.FrontDesk), nameof(StaffRole.Admin)))
            .AddPolicy(AdminOnly, p => p.RequireRole(nameof(StaffRole.Admin)))
            .SetFallbackPolicy(new Microsoft.AspNetCore.Authorization.AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build());
        return services;
    }
}

/// <summary>The signed-in staff member, from the token's claims.</summary>
public sealed record CurrentUser(string Id, string Email, string Name, StaffRole Role, string? DoctorId)
{
    public static CurrentUser From(ClaimsPrincipal p)
    {
        ArgumentNullException.ThrowIfNull(p);
        return new(
            p.FindFirstValue(ClaimTypes.NameIdentifier) ?? throw new InvalidOperationException("No subject claim."),
            p.FindFirstValue(ClaimTypes.Email) ?? "",
            p.FindFirstValue(ClaimTypes.Name) ?? "",
            Enum.Parse<StaffRole>(p.FindFirstValue(ClaimTypes.Role) ?? nameof(StaffRole.FrontDesk)),
            p.FindFirstValue(Auth.DoctorIdClaim));
    }
}
