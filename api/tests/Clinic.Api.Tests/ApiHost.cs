using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Clinic.Infrastructure;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;

namespace Clinic.Api.Tests;

/// <summary>A controllable clock: starts Monday 21 Dec 2026 10:30 in Los Angeles; tests move it explicitly.</summary>
public sealed class ManualTime : TimeProvider
{
    private DateTimeOffset _now = new(2026, 12, 21, 18, 30, 0, TimeSpan.Zero); // 10:30 PST
    public override DateTimeOffset GetUtcNow() => _now;
    public void Advance(TimeSpan by) => _now += by;
}

/// <summary>SMS provider double: succeeds unless the test queues failures.</summary>
public sealed class ScriptedSms : ISmsSender
{
    public Queue<SmsResult> Next { get; } = new();
    public List<string> Sent { get; } = [];

    public Task<SmsResult> SendAsync(string phone, string text, CancellationToken ct)
    {
        if (Next.TryDequeue(out var r)) return Task.FromResult(r);
        if (ClinicRulesShim.Digits(phone) < 10) return Task.FromResult(new SmsResult(false, null, "Invalid phone number", true));
        Sent.Add(text);
        return Task.FromResult(new SmsResult(true, "test-1", null, false));
    }
}

internal static class ClinicRulesShim
{
    public static int Digits(string s) => s.Count(char.IsAsciiDigit);
}

/// <summary>
/// The real API (same composition root as Program) on a random localhost port, in-memory store, seeded sample clinic.
/// Plays the role of WebApplicationFactory without the Microsoft.AspNetCore.Mvc.Testing package.
/// </summary>
public sealed class ApiHost : IAsyncDisposable
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly WebApplication _app;
    public ManualTime Time { get; }
    public ScriptedSms Sms { get; }
    public HttpClient Http { get; }

    private ApiHost(WebApplication app, HttpClient http, ManualTime time, ScriptedSms sms) { _app = app; Http = http; Time = time; Sms = sms; }

    public IServiceProvider Services => _app.Services;

    public static async Task<ApiHost> StartAsync()
    {
        var time = new ManualTime();
        var sms = new ScriptedSms();
        var app = ClinicApp.Build(
            ["--urls", "http://127.0.0.1:0", "--environment", "Testing", "--Store:DataFile=", "--Demo:Seed=true", "--Demo:AllowReset=true", "--Reminders:Enabled=false",
             "--Logging:LogLevel:Default=Warning", "--Clinic:TimeZone=America/Los_Angeles"],
            b =>
            {
                b.WebHost.UseSetting("detailedErrors", "false");
                b.Services.AddSingleton<TimeProvider>(time);
                b.Services.AddSingleton<ISmsSender>(sms);
            });
        await app.Services.GetRequiredService<DataSeeder>().EnsureSeededAsync();
        await app.StartAsync();
        var http = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };
        return new ApiHost(app, http, time, sms);
    }

    /// <summary>A client signed in as the given demo user.</summary>
    public async Task<HttpClient> As(string email)
    {
        var res = await Http.PostAsJsonAsync("/api/auth/login", new { email, password = DemoAccounts.Password });
        res.EnsureSuccessStatusCode();
        var login = (await res.Content.ReadFromJsonAsync<LoginResponse>(Json))!;
        var c = new HttpClient { BaseAddress = Http.BaseAddress };
        c.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login.AccessToken);
        return c;
    }

    public Task<HttpClient> FrontDesk() => As("frontdesk@linden.demo");
    public Task<HttpClient> Admin() => As("admin@linden.demo");
    public Task<HttpClient> DoctorOkafor() => As("dr.okafor@linden.demo");

    public async ValueTask DisposeAsync()
    {
        Http.Dispose();
        await _app.StopAsync();
        await _app.DisposeAsync();
    }
}
