using System.Text.Json;
using Clinic.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Clinic.Infrastructure;

/// <summary>
/// EF Core model. PostgreSQL is the main provider (migrations in Migrations/, exclusion constraint and append-only
/// audit trigger added in raw SQL); SQLite is a zero-setup option for local runs (schema via EnsureCreated).
/// </summary>
public sealed class ClinicDbContext(DbContextOptions<ClinicDbContext> options) : DbContext(options)
{
    public DbSet<UserRecord> Users => Set<UserRecord>();
    public DbSet<ClientRecord> Clients => Set<ClientRecord>();
    public DbSet<AppointmentRecord> Appointments => Set<AppointmentRecord>();
    public DbSet<ReminderRecord> Reminders => Set<ReminderRecord>();
    public DbSet<AuditRecord> AuditLog => Set<AuditRecord>();
    public DbSet<AppSetting> Settings => Set<AppSetting>();

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        var b = modelBuilder;
        var status = new ValueConverter<AppointmentStatus, string>(s => ToWire(s), s => AppointmentStatusNames.Parse(s));

        b.Entity<UserRecord>(e =>
        {
            e.ToTable("users");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasMaxLength(40);
            e.Property(x => x.Email).HasMaxLength(200);
            e.HasIndex(x => x.Email).IsUnique();
            e.Property(x => x.DisplayName).HasMaxLength(120);
            e.Property(x => x.Role).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.DoctorId).HasMaxLength(8);
        });

        b.Entity<ClientRecord>(e =>
        {
            e.ToTable("clients");
            e.HasKey(x => x.Id);
            e.Property(x => x.FirstName).HasMaxLength(60);
            e.Property(x => x.LastName).HasMaxLength(60);
            e.Property(x => x.Phone).HasMaxLength(30);
            e.Property(x => x.PhoneDigits).HasMaxLength(15);
            e.HasIndex(x => x.PhoneDigits).IsUnique();
            e.Property(x => x.Email).HasMaxLength(200);
            e.Property(x => x.SearchKey).HasMaxLength(130);
            e.HasIndex(x => x.SearchKey);
            e.Property(x => x.SortKey).HasMaxLength(130);
            e.HasIndex(x => x.SortKey);
        });

        b.Entity<AppointmentRecord>(e =>
        {
            e.ToTable("appointments", t =>
            {
                t.HasCheckConstraint("ck_appointments_start_slot", "start_min % 15 = 0 AND start_min >= 0 AND start_min < 1440");
                t.HasCheckConstraint("ck_appointments_status", "status IN ('confirmed','checked_in','done','no_show','cancelled')");
            });
            e.HasKey(x => x.Id);
            e.Property(x => x.DoctorId).HasMaxLength(8);
            e.Property(x => x.ServiceId).HasMaxLength(8);
            e.Property(x => x.Status).HasConversion(status).HasMaxLength(12);
            e.Property(x => x.Notes).HasMaxLength(300);
            e.Property(x => x.CreatedBy).HasMaxLength(200);
            e.Property(x => x.UpdatedBy).HasMaxLength(200);
            e.Property(x => x.Version).IsConcurrencyToken();
            e.HasOne<ClientRecord>().WithMany().HasForeignKey(x => x.ClientId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.Date, x.DoctorId });
            e.HasIndex(x => new { x.ClientId, x.Date });
        });

        b.Entity<ReminderRecord>(e =>
        {
            e.ToTable("reminders");
            e.HasKey(x => x.Id);
            e.Property(x => x.Channel).HasMaxLength(10);
            e.Property(x => x.Status).HasConversion(v => v.ToString().ToLowerInvariant(), v => Enum.Parse<ReminderState>(v, true)).HasMaxLength(10);
            e.Property(x => x.Error).HasMaxLength(200);
            e.Property(x => x.ProviderMessageId).HasMaxLength(80);
            e.Property(x => x.MessageText).HasMaxLength(400);
            e.HasOne<AppointmentRecord>().WithMany().HasForeignKey(x => x.AppointmentId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => new { x.AppointmentId, x.Channel }).IsUnique();
            e.HasIndex(x => new { x.Status, x.ScheduledAt });
        });

        b.Entity<AuditRecord>(e =>
        {
            e.ToTable("audit_log");
            e.HasKey(x => x.Id);
            e.Property(x => x.ActorUserId).HasMaxLength(40);
            e.Property(x => x.ActorEmail).HasMaxLength(200);
            e.Property(x => x.ActorRole).HasMaxLength(20);
            e.Property(x => x.Action).HasMaxLength(60);
            e.Property(x => x.EntityType).HasMaxLength(30);
            e.Property(x => x.EntityId).HasMaxLength(40);
            e.Property(x => x.Summary).HasMaxLength(400);
            e.Property(x => x.Ip).HasMaxLength(64);
            e.Property(x => x.TraceId).HasMaxLength(64);
            e.Property(x => x.Changes).HasConversion(
                v => v == null ? null : JsonSerializer.Serialize(v, Json),
                v => v == null ? null : JsonSerializer.Deserialize<Dictionary<string, AuditChange>>(v, Json),
                new ValueComparer<Dictionary<string, AuditChange>?>(
                    (a, c) => JsonSerializer.Serialize(a, Json) == JsonSerializer.Serialize(c, Json),
                    v => v == null ? 0 : JsonSerializer.Serialize(v, Json).GetHashCode(StringComparison.Ordinal),
                    v => v == null ? null : new Dictionary<string, AuditChange>(v)));
            e.HasIndex(x => x.At);
            e.HasIndex(x => new { x.EntityType, x.EntityId });
        });

        b.Entity<AppSetting>(e =>
        {
            e.ToTable("app_settings");
            e.HasKey(x => x.Key);
            e.Property(x => x.Key).HasMaxLength(60);
            e.Property(x => x.Value).HasMaxLength(200);
        });

        // snake_case columns on every provider; DateTime values are clinic-local wall times, so no time zone.
        foreach (var entity in b.Model.GetEntityTypes())
        {
            foreach (var p in entity.GetProperties())
            {
                p.SetColumnName(SnakeCase(p.Name));
                if (p.ClrType == typeof(DateTime) || p.ClrType == typeof(DateTime?)) p.SetColumnType("timestamp without time zone");
            }
        }
    }

    private static string ToWire(AppointmentStatus s) => s.Wire;

    private static string SnakeCase(string name) =>
        string.Concat(name.Select((c, i) => i > 0 && char.IsUpper(c) ? "_" + char.ToLowerInvariant(c) : char.ToLowerInvariant(c).ToString()));
}

/// <summary>Lets `dotnet ef migrations add` build the model without starting the API.</summary>
public sealed class DesignTimeFactory : IDesignTimeDbContextFactory<ClinicDbContext>
{
    public ClinicDbContext CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<ClinicDbContext>().UseNpgsql("Host=localhost;Database=clinic_design;Username=clinic;Password=clinic").Options);
}
