using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace Clinic.Infrastructure;

public sealed class DatabaseOptions
{
    /// <summary>"Postgres" (default) or "Sqlite" (zero-setup local runs).</summary>
    public string Provider { get; set; } = "Postgres";

    /// <summary>Apply migrations (PostgreSQL) or create the schema (SQLite) when the API starts.</summary>
    public bool MigrateOnStartup { get; set; } = true;
}

/// <summary>Database registration and the few provider-specific helpers the services need.</summary>
public static class ClinicDatabase
{
    /// <summary>
    /// Registers <see cref="ClinicDbContext"/>. Provider and connection string are read when the context is created,
    /// so test hosts can override configuration.
    /// </summary>
    public static IServiceCollection AddClinicDatabase(this IServiceCollection services)
    {
        services.AddDbContext<ClinicDbContext>((sp, o) =>
        {
            var cfg = sp.GetRequiredService<IConfiguration>();
            var cs = cfg.GetConnectionString("Clinic") ?? throw new InvalidOperationException("ConnectionStrings:Clinic is not set.");
            if (IsSqlite(cfg)) o.UseSqlite(cs);
            else o.UseNpgsql(cs);
            // A raced booking is an expected outcome (the service turns it into a 400), so EF's own error events
            // for failed commands are logged at Debug. Errors the services don't handle still reach the exception
            // handler, which logs them as errors.
            o.ConfigureWarnings(w => w.Log(
                (CoreEventId.SaveChangesFailed, LogLevel.Debug),
                (RelationalEventId.CommandError, LogLevel.Debug),
                (RelationalEventId.ConnectionError, LogLevel.Debug)));
        });
        services.AddSingleton<WriteGate>();
        services.AddHostedService<DatabaseInitializer>();
        return services;
    }

    public static bool IsSqlite(IConfiguration cfg) =>
        string.Equals(cfg?["Database:Provider"], "Sqlite", StringComparison.OrdinalIgnoreCase);

    public static bool IsPostgres(this ClinicDbContext db)
    {
        ArgumentNullException.ThrowIfNull(db);
        return db.Database.IsNpgsql();
    }

    /// <summary>True when PostgreSQL's no-double-booking exclusion constraint rejected the write.</summary>
    public static bool IsOverlapViolation(DbUpdateException ex) =>
        ex?.InnerException is PostgresException { SqlState: PostgresErrorCodes.ExclusionViolation };

    /// <summary>True for a unique-index violation (e.g. two requests creating a client with the same phone).</summary>
    public static bool IsUniqueViolation(DbUpdateException ex) =>
        ex?.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation }
        || ex?.InnerException is Microsoft.Data.Sqlite.SqliteException { SqliteErrorCode: 19 };
}

/// <summary>
/// SQLite has no exclusion constraint, so writes that check-then-insert are serialised in-process there.
/// On PostgreSQL the database enforces it and this gate is a no-op.
/// </summary>
public sealed class WriteGate : IDisposable
{
    private readonly SemaphoreSlim _gate = new(1, 1);

    public async Task<IAsyncDisposable> EnterAsync(ClinicDbContext db, CancellationToken ct)
    {
        if (db.IsPostgres()) return NoopLease.Instance;
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        return new Lease(_gate);
    }

    public void Dispose() => _gate.Dispose();

    private sealed class Lease(SemaphoreSlim gate) : IAsyncDisposable
    {
        public ValueTask DisposeAsync() { gate.Release(); return ValueTask.CompletedTask; }
    }

    private sealed class NoopLease : IAsyncDisposable
    {
        public static readonly NoopLease Instance = new();
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}

/// <summary>Migrates (or creates) the schema and seeds demo data before the API starts serving.</summary>
public sealed class DatabaseInitializer(IServiceScopeFactory scopes, Microsoft.Extensions.Options.IOptions<DatabaseOptions> options) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ClinicDbContext>();
        if (options.Value.MigrateOnStartup)
        {
            if (db.IsPostgres()) await db.Database.MigrateAsync(cancellationToken).ConfigureAwait(false);
            else await db.Database.EnsureCreatedAsync(cancellationToken).ConfigureAwait(false);
        }
        await scope.ServiceProvider.GetRequiredService<DataSeeder>().EnsureSeededAsync(cancellationToken).ConfigureAwait(false);
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
