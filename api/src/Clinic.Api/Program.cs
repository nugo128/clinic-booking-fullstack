using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using Clinic.Api;
using Clinic.Api.Features;
using Clinic.Api.Infrastructure;
using Clinic.Infrastructure;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Identity;

// Container health probe without curl in the image: `dotnet Clinic.Api.dll --healthcheck`.
if (args.Contains("--healthcheck"))
{
    using var probe = new HttpClient { Timeout = TimeSpan.FromSeconds(3) };
    var port = Environment.GetEnvironmentVariable("ASPNETCORE_HTTP_PORTS")?.Split(';')[0] ?? "8080";
    try { return (await probe.GetAsync(new Uri($"http://127.0.0.1:{port}/health/ready"))).IsSuccessStatusCode ? 0 : 1; }
    catch (HttpRequestException) { return 1; }
    catch (TaskCanceledException) { return 1; }
}

var app = ClinicApp.Build(args);
await app.RunAsync();
return 0;

/// <summary>Entry point type, public so integration tests can use WebApplicationFactory&lt;Program&gt;.</summary>
public partial class Program;

namespace Clinic.Api
{
    /// <summary>Composition root, shared by Program and the integration tests.</summary>
    public static class ClinicApp
    {
        public static WebApplication Build(string[] args, Action<WebApplicationBuilder>? configure = null)
        {
            var builder = WebApplication.CreateBuilder(args);
            var s = builder.Services;
            var cfg = builder.Configuration;

            s.Configure<ClinicOptions>(cfg.GetSection("Clinic"));
            s.Configure<DemoOptions>(cfg.GetSection("Demo"));
            s.Configure<DatabaseOptions>(cfg.GetSection("Database"));
            s.Configure<SmsOptions>(cfg.GetSection("Sms"));
            s.Configure<ReminderJobOptions>(cfg.GetSection("Reminders"));

            s.AddSingleton(TimeProvider.System);
            s.AddSingleton<LoginThrottle>();
            s.AddSingleton<ClinicClock>();
            s.AddClinicDatabase();
            s.AddSingleton<IPasswordHasher<UserRecord>, PasswordHasher<UserRecord>>();
            s.AddSingleton<ISmsSender, FakeSmsSender>();
            s.AddScoped<DataSeeder>();
            s.AddScoped<AccountService>();
            s.AddScoped<AppointmentService>();
            s.AddScoped<ClientService>();
            s.AddScoped<ReminderService>();
            s.AddScoped<ReportService>();
            s.AddSingleton<ReminderDispatcher>();
            s.AddHostedService(sp => sp.GetRequiredService<ReminderDispatcher>());

            s.ConfigureHttpJsonOptions(o =>
            {
                o.SerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
                o.SerializerOptions.DefaultIgnoreCondition = JsonIgnoreCondition.Never;
            });
            s.AddClinicProblemDetails();
            s.AddClinicAuth();
            s.AddRateLimiter(o =>
            {
                o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
                // Coarse flood guard per client IP; the per-account limit (5 failures/min) is LoginThrottle.
                o.AddPolicy("login", http => RateLimitPartition.GetFixedWindowLimiter(
                    http.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                    _ => new FixedWindowRateLimiterOptions { PermitLimit = 30, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
                o.OnRejected = async (ctx, ct) =>
                {
                    var problems = ctx.HttpContext.RequestServices.GetRequiredService<IProblemDetailsService>();
                    await problems.WriteAsync(new()
                    {
                        HttpContext = ctx.HttpContext,
                        ProblemDetails = { Status = 429, Title = "Too Many Requests", Detail = "Too many sign-in attempts. Wait a minute and try again." },
                    });
                };
            });
            // Client IP from X-Forwarded-For, but only when the request comes from a trusted proxy
            // (loopback by default; the Docker network is added via Proxy:TrustedNetworks).
            s.Configure<ForwardedHeadersOptions>(o =>
            {
                o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
                foreach (var cidr in cfg.GetSection("Proxy:TrustedNetworks").Get<string[]>() ?? []) o.KnownIPNetworks.Add(System.Net.IPNetwork.Parse(cidr));
            });
            // Token encryption keys survive restarts when a key folder is configured (a volume in Docker).
            var dp = s.AddDataProtection().SetApplicationName("clinic-booking");
            if (cfg["DataProtection:KeysPath"] is { Length: > 0 } keys) dp.PersistKeysToFileSystem(new DirectoryInfo(keys));
            s.AddHealthChecks().AddCheck<DatabaseHealthCheck>("database");
            s.AddClinicOpenApi();
            s.AddCors(o => o.AddPolicy("dev", p => p.WithOrigins(cfg.GetSection("Cors:Origins").Get<string[]>() ?? ["http://localhost:4200"])
                .AllowAnyHeader().AllowAnyMethod()));

            configure?.Invoke(builder);

            var app = builder.Build();
            app.UseForwardedHeaders();
            app.UseExceptionHandler();
            app.UseStatusCodePages();
            if (!app.Environment.IsDevelopment()) app.UseHsts();
            app.UseCors("dev");
            // Optional: serve the built Angular app from the API (one process, no nginx) — `Web:Root` = web/dist/web/browser.
            // Static files run before authentication: the app shell is public, the data behind /api is not.
            var webRoot = cfg["Web:Root"] is { Length: > 0 } r ? Path.GetFullPath(r, app.Environment.ContentRootPath) : null;
            var webFiles = webRoot is not null && Directory.Exists(webRoot) ? new Microsoft.Extensions.FileProviders.PhysicalFileProvider(webRoot) : null;
            if (webFiles is not null)
            {
                app.UseDefaultFiles(new DefaultFilesOptions { FileProvider = webFiles });
                app.UseStaticFiles(new StaticFileOptions { FileProvider = webFiles });
            }
            app.UseAuthentication();
            app.UseRateLimiter();
            app.UseAuthorization();
            app.MapClinicApi();
            app.MapClinicOpenApi();
            // Unknown API paths stay API errors (404 problem details), never the SPA's index.html.
            app.MapFallback("/api/{**rest}", () => Results.Problem(statusCode: StatusCodes.Status404NotFound, title: "Not Found", detail: "No such API endpoint.")).AllowAnonymous();
            if (webFiles is not null) app.MapFallbackToFile("index.html", new StaticFileOptions { FileProvider = webFiles }).AllowAnonymous();
            return app;
        }
    }
}
