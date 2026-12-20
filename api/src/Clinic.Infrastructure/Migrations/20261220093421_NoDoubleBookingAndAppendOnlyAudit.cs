using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Clinic.Infrastructure.Migrations
{
    /// <summary>
    /// PostgreSQL-only guarantees the model can't express:
    /// 1. no two blocking appointments (confirmed, checked in, done) for one doctor may overlap — an exclusion
    ///    constraint over [start, end) ranges, so double booking is impossible even with concurrent requests;
    /// 2. the audit log is append-only — UPDATE and DELETE are rejected by a trigger (the demo reset uses TRUNCATE).
    /// </summary>
    public partial class NoDoubleBookingAndAppendOnlyAudit : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("CREATE EXTENSION IF NOT EXISTS btree_gist;");
            migrationBuilder.Sql("""
                ALTER TABLE appointments ADD CONSTRAINT ex_appointments_no_overlap
                EXCLUDE USING gist (
                    doctor_id WITH =,
                    date WITH =,
                    int4range(start_min, start_min + duration_min) WITH &&
                ) WHERE (status IN ('confirmed', 'checked_in', 'done'));
                """);
            migrationBuilder.Sql("""
                CREATE FUNCTION audit_log_append_only() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    RAISE EXCEPTION 'audit_log is append-only (% is not allowed)', TG_OP USING ERRCODE = 'insufficient_privilege';
                END $$;
                CREATE TRIGGER trg_audit_log_append_only BEFORE UPDATE OR DELETE ON audit_log
                    FOR EACH ROW EXECUTE FUNCTION audit_log_append_only();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS trg_audit_log_append_only ON audit_log; DROP FUNCTION IF EXISTS audit_log_append_only();");
            migrationBuilder.Sql("ALTER TABLE appointments DROP CONSTRAINT IF EXISTS ex_appointments_no_overlap;");
        }
    }
}
