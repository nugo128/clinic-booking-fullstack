using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Clinic.Domain;
using Clinic.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Npgsql;

namespace Clinic.Api.Tests;

/// <summary>SMS provider double: succeeds unless the test queues failures; numbers shorter than 10 digits fail permanently.</summary>
public sealed class ScriptedSms : ISmsSender
{
    public Queue<SmsResult> Next { get; } = new();

    public Task<SmsResult> SendAsync(string phone, string text, CancellationToken ct)
    {
        if (Next.TryDequeue(out var r)) return Task.FromResult(r);
        return Task.FromResult(ClientRules.DigitsOnly(phone).Length < 10
            ? new SmsResult(false, null, "Invalid phone number", true)
            : new SmsResult(true, "test-1", null, false));
    }
}

/// <summary>
/// The real API in memory (WebApplicationFactory) against a fresh PostgreSQL database per test: migrations applied,
/// sample clinic seeded, clock pinned to Monday 21 Dec 2026 10:30 in Los Angeles.
/// PostgreSQL comes from TEST_PG (default: localhost, user/password clinic).
/// </summary>
public sealed class ClinicApiFactory : WebApplicationFactory<Program>
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly string PgServer = Environment.GetEnvironmentVariable("TEST_PG") ?? "Host=localhost;Port=5432;Username=clinic;Password=clinic";
    private readonly string _database = "clinic_test_" + Guid.NewGuid().ToString("N")[..12];

    public FakeTimeProvider Time { get; } = new(new DateTimeOffset(2026, 12, 21, 18, 30, 0, TimeSpan.Zero)); // 10:30 PST
    public ScriptedSms Sms { get; } = new();

    public string ConnectionString => new NpgsqlConnectionStringBuilder(PgServer) { Database = _database }.ConnectionString;

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:Clinic", ConnectionString);
        builder.UseSetting("Database:Provider", "Postgres");
        builder.UseSetting("Demo:Seed", "true");
        builder.UseSetting("Demo:AllowReset", "true");
        builder.UseSetting("Reminders:Enabled", "false");
        builder.UseSetting("Clinic:TimeZone", "America/Los_Angeles");
        builder.UseSetting("Logging:LogLevel:Default", "Warning");
        builder.UseSetting("Logging:LogLevel:Microsoft.EntityFrameworkCore", "None");
        builder.ConfigureTestServices(s =>
        {
            s.AddSingleton<TimeProvider>(Time);
            s.AddSingleton<ISmsSender>(Sms);
        });
    }

    /// <summary>A client signed in as the given demo user.</summary>
    public async Task<HttpClient> As(string email)
    {
        var http = CreateClient();
        var res = await http.PostAsJsonAsync("/api/auth/login", new { email, password = DemoAccounts.Password });
        res.EnsureSuccessStatusCode();
        var login = (await res.Content.ReadFromJsonAsync<LoginResponse>(Json))!;
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login.AccessToken);
        return http;
    }

    public Task<HttpClient> FrontDesk() => As("frontdesk@linden.demo");
    public Task<HttpClient> Admin() => As("admin@linden.demo");
    public Task<HttpClient> DoctorOkafor() => As("dr.okafor@linden.demo");

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        NpgsqlConnection.ClearAllPools();
        // Connect to the maintenance database: TEST_PG may name no database (or the one being dropped).
        await using var conn = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(PgServer) { Database = "postgres" }.ConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand($"DROP DATABASE IF EXISTS {_database} WITH (FORCE)", conn);
        await cmd.ExecuteNonQueryAsync();
        GC.SuppressFinalize(this);
    }
}
