using System.Collections.Concurrent;

namespace Clinic.Api.Infrastructure;

/// <summary>
/// Brute-force guard for sign-in: at most 5 failed attempts per minute for one email from one client IP.
/// Keyed by email + IP so one attacker can't lock everyone out (behind a proxy all users share an address)
/// and one user's typos don't block the whole clinic.
/// </summary>
public sealed class LoginThrottle(TimeProvider time)
{
    public const int MaxFailures = 5;
    private static readonly TimeSpan Window = TimeSpan.FromMinutes(1);
    private readonly ConcurrentDictionary<string, List<DateTimeOffset>> _failures = new(StringComparer.Ordinal);

    private static string Key(string email, string? ip) => $"{email}|{ip ?? "?"}";

    public bool IsBlocked(string email, string? ip)
    {
        if (!_failures.TryGetValue(Key(email, ip), out var list)) return false;
        var cutoff = time.GetUtcNow() - Window;
        lock (list)
        {
            list.RemoveAll(t => t < cutoff);
            return list.Count >= MaxFailures;
        }
    }

    public void RecordFailure(string email, string? ip)
    {
        var list = _failures.GetOrAdd(Key(email, ip), _ => []);
        lock (list) list.Add(time.GetUtcNow());
    }

    public void Reset(string email, string? ip) => _failures.TryRemove(Key(email, ip), out _);
}
