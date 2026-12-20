using Clinic.Domain;
using Microsoft.Extensions.Options;

namespace Clinic.Infrastructure;

public sealed record SmsResult(bool Success, string? ProviderMessageId, string? Error, bool IsPermanent);

/// <summary>Where a real provider (Twilio, Vonage, AWS SNS) plugs in.</summary>
public interface ISmsSender
{
    Task<SmsResult> SendAsync(string phone, string text, CancellationToken ct);
}

public sealed class SmsOptions
{
    /// <summary>Share of sends that fail with a transient "Carrier rejected message" (0.04 in the demo, 0 in tests).</summary>
    public double FakeFailureRate { get; set; } = 0.04;

    /// <summary>Simulated provider latency range in ms.</summary>
    public int MinDelayMs { get; set; } = 300;
    public int MaxDelayMs { get; set; } = 700;
}

/// <summary>Simulated provider: never sends anything. Invalid numbers fail permanently; some sends fail transiently.</summary>
public sealed class FakeSmsSender(IOptions<SmsOptions> options, TimeProvider time) : ISmsSender
{
    private readonly SmsOptions _o = options.Value;

    public async Task<SmsResult> SendAsync(string phone, string text, CancellationToken ct)
    {
        if (_o.MaxDelayMs > 0)
        {
            var ms = Random.Shared.Next(_o.MinDelayMs, Math.Max(_o.MinDelayMs, _o.MaxDelayMs) + 1);
            await Task.Delay(TimeSpan.FromMilliseconds(ms), time, ct).ConfigureAwait(false);
        }
        if (ClientRules.DigitsOnly(phone).Length < 10) return new(false, null, "Invalid phone number", IsPermanent: true);
        if (Random.Shared.NextDouble() < _o.FakeFailureRate) return new(false, null, "Carrier rejected message", IsPermanent: false);
        return new(true, "fake-" + Guid.NewGuid().ToString("N")[..12], null, false);
    }
}
