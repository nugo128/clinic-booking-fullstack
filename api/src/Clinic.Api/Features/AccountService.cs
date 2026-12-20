using System.Security.Claims;
using Clinic.Api.Infrastructure;
using Clinic.Domain;
using Clinic.Infrastructure;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.BearerToken;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Clinic.Api.Features;

/// <summary>Sign-in (PBKDF2 password hashes via PasswordHasher, failures audited) and token issuing.</summary>
public sealed class AccountService(ClinicDbContext db, ClinicClock clock, IPasswordHasher<UserRecord> hasher, IOptionsMonitor<BearerTokenOptions> bearer, TimeProvider time, LoginThrottle throttle)
{
    public async Task<LoginResponse> LoginAsync(LoginRequest req, string? ip, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(req);
        var email = (req.Email ?? "").Trim().ToLowerInvariant();
        if (throttle.IsBlocked(email, ip))
        {
            throw new ApiProblemException(StatusCodes.Status429TooManyRequests, "Too Many Requests", "Too many sign-in attempts. Wait a minute and try again.");
        }
        var u = await db.Users.FirstOrDefaultAsync(x => x.IsActive && x.Email == email, ct).ConfigureAwait(false);
        var ok = u is not null && hasher.VerifyHashedPassword(u, u.PasswordHash, req.Password ?? "") != PasswordVerificationResult.Failed;
        UserRecord? user = null;
        if (!ok)
        {
            AuditWriter.Append(db, clock, null, "auth.login_failed", "user", u?.Id, $"Failed sign-in for {(email.Length > 0 ? email : "(empty email)")}", ip: ip);
        }
        else
        {
            user = u!;
            user.LastLoginAt = clock.NowMinute;
            AuditWriter.Append(db, clock, new AuditActor(user.Id, user.Email, user.Role.ToString()), "auth.login", "user", user.Id, $"{user.DisplayName} signed in", ip: ip);
        }
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        // Same answer for unknown email and wrong password, so accounts can't be enumerated.
        if (user is null) throttle.RecordFailure(email, ip);
        else throttle.Reset(email, ip);
        if (user is null) throw new ApiProblemException(StatusCodes.Status401Unauthorized, "Unauthorized", "Email or password is incorrect.");

        var identity = new ClaimsIdentity(
        [
            new Claim(ClaimTypes.NameIdentifier, user.Id), new Claim(ClaimTypes.Email, user.Email),
            new Claim(ClaimTypes.Name, user.DisplayName), new Claim(ClaimTypes.Role, user.Role.ToString()),
            .. user.DoctorId is null ? Array.Empty<Claim>() : [new Claim(Auth.DoctorIdClaim, user.DoctorId)],
        ], Auth.Scheme);
        var issued = time.GetUtcNow();
        var expires = issued + Auth.Lifetime;
        var ticket = new AuthenticationTicket(new ClaimsPrincipal(identity), new AuthenticationProperties { IssuedUtc = issued, ExpiresUtc = expires }, Auth.Scheme);
        var token = bearer.Get(Auth.Scheme).BearerTokenProtector.Protect(ticket);
        return new LoginResponse(token, expires, ToDto(user));
    }

    public static UserDto ToDto(UserRecord u) => new(u.Id, u.Email, u.DisplayName, u.Role.ToString(), u.DoctorId);

    public static UserDto ToDto(CurrentUser u) => new(u.Id, u.Email, u.Name, u.Role.ToString(), u.DoctorId);

    public MetaDto Meta() => new(
        "Linden Street Clinic", clock.TimeZoneId, clock.Today.Iso(), clock.NowMin,
        [.. Catalog.Doctors.Select(d => new DoctorDto(d.Id, d.Name, d.ShortName, d.Specialty, d.ServiceIds))],
        [.. Catalog.Services.Select(s => new ServiceDto(s.Id, s.Name, s.DurationMin, s.PriceCents))]);
}
