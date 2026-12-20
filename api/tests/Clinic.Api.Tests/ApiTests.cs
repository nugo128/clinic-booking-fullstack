using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Clinic.Api.Infrastructure;
using Clinic.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.EntityFrameworkCore;
using static Clinic.Api.Tests.ClinicApiFactory;

namespace Clinic.Api.Tests;

/// <summary>Integration tests through the full HTTP pipeline against PostgreSQL (auth, roles, rules, ProblemDetails, audit, job).</summary>
public sealed class ApiTests
{
    private static async Task<JsonElement> Problem(HttpResponseMessage res) => await res.Content.ReadFromJsonAsync<JsonElement>(Json);

    private static async Task<string> FreeSlot(HttpClient c, string doctor, string date, string service, string before = "99:99")
    {
        var av = (await c.GetFromJsonAsync<AvailabilityDto>($"/api/availability?doctorId={doctor}&date={date}&serviceId={service}", Json))!;
        return av.Slots.First(s => !s.Busy && !s.Past && string.CompareOrdinal(s.Start, before) < 0).Start;
    }

    private static object Booking(int clientId, string doctor, string service, string date, string start) =>
        new { clientId, serviceId = service, doctorId = doctor, date, start, notes = "" };

    [Fact]
    public async Task Login_returns_a_token_and_rejects_bad_passwords_with_problem_details()
    {
        await using var api = new ClinicApiFactory();
        var ok = await api.CreateClient().PostAsJsonAsync("/api/auth/login", new { email = "FrontDesk@linden.demo", password = DemoAccounts.Password });
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        var body = (await ok.Content.ReadFromJsonAsync<LoginResponse>(Json))!;
        Assert.Equal("FrontDesk", body.User.Role);
        Assert.True(body.AccessToken.Length > 40);

        var bad = await api.CreateClient().PostAsJsonAsync("/api/auth/login", new { email = "frontdesk@linden.demo", password = "wrong" });
        Assert.Equal(HttpStatusCode.Unauthorized, bad.StatusCode);
        var p = await Problem(bad);
        Assert.Equal("Email or password is incorrect.", p.GetProperty("detail").GetString());
        Assert.True(p.TryGetProperty("traceId", out _));
    }

    [Fact]
    public async Task Login_allows_5_failures_per_account_and_IP_per_minute()
    {
        await using var api = new ClinicApiFactory();
        HttpResponseMessage? last = null;
        for (var i = 0; i < 6; i++) last = await api.CreateClient().PostAsJsonAsync("/api/auth/login", new { email = "frontdesk@linden.demo", password = "nope" });
        Assert.Equal(HttpStatusCode.TooManyRequests, last!.StatusCode);
        Assert.Equal("Too many sign-in attempts. Wait a minute and try again.", (await Problem(last)).GetProperty("detail").GetString());
        // Other accounts from the same address are not locked out.
        var other = await api.CreateClient().PostAsJsonAsync("/api/auth/login", new { email = "admin@linden.demo", password = DemoAccounts.Password });
        Assert.Equal(HttpStatusCode.OK, other.StatusCode);
        // After a minute the account can try again.
        api.Time.Advance(TimeSpan.FromMinutes(1.1));
        var again = await api.CreateClient().PostAsJsonAsync("/api/auth/login", new { email = "frontdesk@linden.demo", password = DemoAccounts.Password });
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
    }

    [Fact]
    public async Task Everything_under_api_requires_a_token()
    {
        await using var api = new ClinicApiFactory();
        Assert.Equal(HttpStatusCode.Unauthorized, (await api.CreateClient().GetAsync("/api/meta")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await api.CreateClient().GetAsync("/health/ready")).StatusCode);
    }

    [Fact]
    public async Task Role_matrix_is_enforced_server_side()
    {
        await using var api = new ClinicApiFactory();
        var (fd, doc, admin) = (await api.FrontDesk(), await api.DoctorOkafor(), await api.Admin());
        (string Url, HttpStatusCode FrontDesk, HttpStatusCode Doctor, HttpStatusCode Admin)[] matrix =
        [
            ("/api/meta", HttpStatusCode.OK, HttpStatusCode.OK, HttpStatusCode.OK),
            ("/api/appointments?date=2026-12-21", HttpStatusCode.OK, HttpStatusCode.OK, HttpStatusCode.OK),
            ("/api/clients?q=ortiz", HttpStatusCode.OK, HttpStatusCode.OK, HttpStatusCode.OK),
            ("/api/availability?doctorId=d1&date=2026-12-22&serviceId=s1", HttpStatusCode.OK, HttpStatusCode.Forbidden, HttpStatusCode.OK),
            ("/api/reminders?status=pending", HttpStatusCode.OK, HttpStatusCode.Forbidden, HttpStatusCode.OK),
            ("/api/stats/week?start=2026-12-21", HttpStatusCode.OK, HttpStatusCode.Forbidden, HttpStatusCode.OK),
            ("/api/audit", HttpStatusCode.Forbidden, HttpStatusCode.Forbidden, HttpStatusCode.OK),
        ];
        foreach (var (url, f, d, a) in matrix)
        {
            Assert.Equal((url, f), (url, (await fd.GetAsync(url)).StatusCode));
            Assert.Equal((url, d), (url, (await doc.GetAsync(url)).StatusCode));
            Assert.Equal((url, a), (url, (await admin.GetAsync(url)).StatusCode));
        }
        var booking = await doc.PostAsJsonAsync("/api/appointments", Booking(1, "d1", "s1", "2026-12-23", "14:00"));
        Assert.Equal(HttpStatusCode.Forbidden, booking.StatusCode);
    }

    [Fact]
    public async Task Doctors_only_ever_see_their_own_appointments()
    {
        await using var api = new ClinicApiFactory();
        var doc = await api.DoctorOkafor();
        var list = (await doc.GetFromJsonAsync<List<AppointmentDto>>("/api/appointments?date=2026-12-21&doctorId=d2", Json))!;
        Assert.True(list.Count > 0);
        Assert.True(list.All(a => a.DoctorId == "d1"));
        var other = (await (await api.FrontDesk()).GetFromJsonAsync<List<AppointmentDto>>("/api/appointments?date=2026-12-21&doctorId=d2", Json))![0];
        Assert.Equal(HttpStatusCode.NotFound, (await doc.GetAsync($"/api/appointments/{other.Id}")).StatusCode);
    }

    [Fact]
    public async Task Doctors_only_see_their_own_patients_in_the_client_list()
    {
        await using var api = new ClinicApiFactory();
        var all = (await (await api.FrontDesk()).GetFromJsonAsync<Paged<ClientSummaryDto>>("/api/clients?pageSize=200", Json))!;
        var doc = await api.DoctorOkafor();
        var mine = (await doc.GetFromJsonAsync<Paged<ClientSummaryDto>>("/api/clients?pageSize=200", Json))!;
        Assert.True(mine.Total > 0 && mine.Total < all.Total, $"doctor sees {mine.Total} of {all.Total}");
        var todays = (await doc.GetFromJsonAsync<List<AppointmentDto>>("/api/appointments?date=2026-12-21", Json))!;
        Assert.True(todays.All(a => mine.Items.Any(c => c.Id == a.ClientId)), "every patient on the doctor's schedule is in their list");
        var stranger = all.Items.First(c => !mine.Items.Any(m => m.Id == c.Id));
        Assert.Equal(HttpStatusCode.NotFound, (await doc.GetAsync($"/api/clients/{stranger.Id}")).StatusCode);
    }

    [Fact]
    public async Task Unknown_api_paths_are_404_problem_details_and_bad_dates_say_so()
    {
        await using var api = new ClinicApiFactory();
        var fd = await api.FrontDesk();
        Assert.Equal(HttpStatusCode.NotFound, (await fd.GetAsync("/api/nope")).StatusCode);
        var bad = await fd.GetAsync("/api/appointments?date=21-12-2026");
        Assert.Equal("invalid", (await Problem(bad)).GetProperty("codes").GetProperty("date")[0].GetString());
    }

    [Fact]
    public async Task Booking_creates_a_reminder_and_an_audit_entry()
    {
        await using var api = new ClinicApiFactory();
        var fd = await api.FrontDesk();
        var start = await FreeSlot(fd, "d3", "2026-12-23", "s6");
        var res = await fd.PostAsJsonAsync("/api/appointments", Booking(1, "d3", "s6", "2026-12-23", start));
        Assert.Equal(HttpStatusCode.Created, res.StatusCode);
        var a = (await res.Content.ReadFromJsonAsync<AppointmentDto>(Json))!;
        Assert.Equal("Jane Ortiz", a.ClientName);
        Assert.Equal(["cancelled"], a.AllowedTransitions);
        var pending = (await fd.GetFromJsonAsync<Paged<ReminderDto>>("/api/reminders?status=pending&pageSize=200", Json))!;
        Assert.Contains(pending.Items, r => r.AppointmentId == a.Id && r.ScheduledAt == "2026-12-22T" + start);
        var audit = (await (await api.Admin()).GetFromJsonAsync<Paged<AuditEntryDto>>("/api/audit?action=appointment.created", Json))!;
        Assert.Contains("Booked Jane Ortiz · Wed, Dec 23", audit.Items[0].Summary);
        Assert.Equal("frontdesk@linden.demo", audit.Items[0].ActorEmail);
    }

    [Fact]
    public async Task Overlap_is_rejected_with_the_exact_message_and_code()
    {
        await using var api = new ClinicApiFactory();
        var fd = await api.FrontDesk();
        var start = await FreeSlot(fd, "d3", "2026-12-23", "s6");
        (await fd.PostAsJsonAsync("/api/appointments", Booking(1, "d3", "s6", "2026-12-23", start))).EnsureSuccessStatusCode();
        var res = await fd.PostAsJsonAsync("/api/appointments", Booking(2, "d3", "s6", "2026-12-23", start));
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        var p = await Problem(res);
        var msg = p.GetProperty("errors").GetProperty("start")[0].GetString()!;
        Assert.Contains("Dr. Hannah Lindqvist is already booked ", msg);
        Assert.Contains(" with Jane Ortiz.", msg);
        Assert.Equal("overlap", p.GetProperty("codes").GetProperty("start")[0].GetString());
        Assert.True(p.TryGetProperty("traceId", out _));
    }

    [Fact]
    public async Task Ten_parallel_bookings_of_one_slot_produce_exactly_one_appointment()
    {
        await using var api = new ClinicApiFactory();
        var fd = await api.FrontDesk();
        var start = await FreeSlot(fd, "d4", "2026-12-24", "s1");
        var results = await Task.WhenAll(Enumerable.Range(1, 10).Select(i => fd.PostAsJsonAsync("/api/appointments", Booking(i, "d4", "s1", "2026-12-24", start))));
        Assert.Equal(1, results.Count(r => r.StatusCode == HttpStatusCode.Created));
        Assert.Equal(9, results.Count(r => r.StatusCode == HttpStatusCode.BadRequest));
    }

    [Fact]
    public async Task Stale_versions_get_409_and_moves_reschedule_the_reminder()
    {
        await using var api = new ClinicApiFactory();
        var fd = await api.FrontDesk();
        var start = await FreeSlot(fd, "d3", "2026-12-23", "s6");
        var a = (await (await fd.PostAsJsonAsync("/api/appointments", Booking(1, "d3", "s6", "2026-12-23", start))).Content.ReadFromJsonAsync<AppointmentDto>(Json))!;
        var to = await FreeSlot(fd, "d3", "2026-12-24", "s6");
        var moved = await fd.PutAsJsonAsync($"/api/appointments/{a.Id}", new { serviceId = "s6", doctorId = "d3", date = "2026-12-24", start = to, notes = "", version = 1 });
        Assert.Equal(HttpStatusCode.OK, moved.StatusCode);
        var stale = await fd.PostAsJsonAsync($"/api/appointments/{a.Id}/status", new { status = "cancelled", version = 1 });
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        Assert.Equal("/problems/concurrency", (await Problem(stale)).GetProperty("type").GetString());
        var pending = (await fd.GetFromJsonAsync<Paged<ReminderDto>>("/api/reminders?status=pending&pageSize=200", Json))!;
        Assert.Contains(pending.Items, r => r.AppointmentId == a.Id && r.ScheduledAt == "2026-12-23T" + to);
    }

    [Fact]
    public async Task Status_rules_are_enforced_and_doctors_are_limited_to_in_room_changes()
    {
        await using var api = new ClinicApiFactory();
        var fd = await api.FrontDesk();
        var start = await FreeSlot(fd, "d1", "2026-12-23", "s1");
        var a = (await (await fd.PostAsJsonAsync("/api/appointments", Booking(1, "d1", "s1", "2026-12-23", start))).Content.ReadFromJsonAsync<AppointmentDto>(Json))!;
        var early = await fd.PostAsJsonAsync($"/api/appointments/{a.Id}/status", new { status = "checked_in", version = 1 });
        Assert.Equal("Only today's appointments can be checked in.", (await Problem(early)).GetProperty("errors").GetProperty("status")[0].GetString());
        var doc = await api.DoctorOkafor();
        Assert.Equal(HttpStatusCode.Forbidden, (await doc.PostAsJsonAsync($"/api/appointments/{a.Id}/status", new { status = "cancelled", version = 1 })).StatusCode);
    }

    [Fact]
    public async Task Reminder_job_sends_due_reminders_and_retries_transient_failures()
    {
        await using var api = new ClinicApiFactory();
        var fd = await api.FrontDesk();
        var start = await FreeSlot(fd, "d4", "2026-12-22", "s1", before: "10:30"); // within 24 h → due now
        var a = (await (await fd.PostAsJsonAsync("/api/appointments", Booking(1, "d4", "s1", "2026-12-22", start))).Content.ReadFromJsonAsync<AppointmentDto>(Json))!;
        var job = api.Services.GetRequiredService<ReminderDispatcher>();

        api.Sms.Next.Enqueue(new SmsResult(false, null, "Carrier rejected message", false));
        await job.TickAsync(CancellationToken.None);
        async Task<ReminderDto> Mine() => (await fd.GetFromJsonAsync<Paged<ReminderDto>>("/api/reminders?status=all&pageSize=200", Json))!.Items.Single(r => r.AppointmentId == a.Id);
        var r1 = await Mine();
        Assert.Equal(("pending", 1, "Carrier rejected message"), (r1.Status, r1.Attempts, r1.Error));
        Assert.Equal("2026-12-21T10:31", r1.ScheduledAt);

        api.Time.Advance(TimeSpan.FromMinutes(1));
        await job.TickAsync(CancellationToken.None);
        var r2 = await Mine();
        Assert.Equal(("sent", 2), (r2.Status, r2.Attempts));
        Assert.Contains("Hi Jane, this is a reminder of your GP consultation with Dr. Brooks on Tue, Dec 22", r2.MessageText);
    }

    [Fact]
    public async Task Invalid_phones_fail_permanently_and_manual_retry_fails_again()
    {
        await using var api = new ClinicApiFactory();
        var fd = await api.FrontDesk();
        var start = await FreeSlot(fd, "d1", "2026-12-22", "s1", before: "10:30");
        var a = (await (await fd.PostAsJsonAsync("/api/appointments", Booking(5, "d1", "s1", "2026-12-22", start))).Content.ReadFromJsonAsync<AppointmentDto>(Json))!;
        await api.Services.GetRequiredService<ReminderDispatcher>().TickAsync(CancellationToken.None);
        var failed = (await fd.GetFromJsonAsync<Paged<ReminderDto>>("/api/reminders?status=failed&pageSize=200", Json))!.Items.Single(r => r.AppointmentId == a.Id);
        Assert.Equal(("Invalid phone number", true), (failed.Error, failed.CanSend));
        var retry = (await (await fd.PostAsync($"/api/reminders/{failed.Id}/send", null)).Content.ReadFromJsonAsync<ReminderDto>(Json))!;
        Assert.Equal(("failed", 2), (retry.Status, retry.Attempts));
    }

    [Fact]
    public async Task Demo_reset_is_admin_only_and_restarts_the_audit_log()
    {
        await using var api = new ClinicApiFactory();
        Assert.Equal(HttpStatusCode.Forbidden, (await (await api.FrontDesk()).PostAsync("/api/admin/demo-reset", null)).StatusCode);
        var admin = await api.Admin();
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsync("/api/admin/demo-reset", null)).StatusCode);
        var audit = (await admin.GetFromJsonAsync<Paged<AuditEntryDto>>("/api/audit", Json))!;
        Assert.Equal(["demo.reset"], audit.Items.Select(e => e.Action));
    }

    [Fact]
    public async Task OpenApi_document_describes_every_endpoint()
    {
        await using var api = new ClinicApiFactory();
        var doc = await api.CreateClient().GetFromJsonAsync<JsonElement>("/openapi/v1.json");
        var paths = doc.GetProperty("paths");
        foreach (var p in new[] { "/api/auth/login", "/api/appointments", "/api/appointments/{id}/status", "/api/reminders/{id}/send", "/api/audit" })
        {
            Assert.True(paths.TryGetProperty(p, out _), $"missing {p}");
        }
        Assert.True(doc.GetProperty("components").GetProperty("schemas").TryGetProperty("AppointmentDto", out _));
    }

    [Fact]
    public async Task Database_rejects_overlapping_bookings_even_without_the_api_rules()
    {
        await using var api = new ClinicApiFactory();
        _ = api.CreateClient(); // start the host: migrate + seed
        using var scope = api.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ClinicDbContext>();
        var existing = await db.Appointments.AsNoTracking().FirstAsync(a => a.Status == Clinic.Domain.AppointmentStatus.Confirmed);
        db.Appointments.Add(new AppointmentRecord
        {
            ClientId = existing.ClientId, DoctorId = existing.DoctorId, ServiceId = existing.ServiceId, Date = existing.Date,
            StartMin = existing.StartMin, DurationMin = existing.DurationMin, PriceCents = existing.PriceCents,
            Status = Clinic.Domain.AppointmentStatus.Confirmed, CreatedAt = new DateTime(2026, 12, 1), UpdatedAt = new DateTime(2026, 12, 1),
        });
        var ex = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        Assert.True(ClinicDatabase.IsOverlapViolation(ex), ex.InnerException?.Message);
    }

    [Fact]
    public async Task Audit_log_is_append_only_in_the_database()
    {
        await using var api = new ClinicApiFactory();
        _ = api.CreateClient();
        using var scope = api.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ClinicDbContext>();
        var ex = await Assert.ThrowsAnyAsync<Exception>(() => db.Database.ExecuteSqlRawAsync("UPDATE audit_log SET summary = 'edited'"));
        Assert.Contains("append-only", ex.Message);
        await Assert.ThrowsAnyAsync<Exception>(() => db.Database.ExecuteSqlRawAsync("DELETE FROM audit_log"));
    }
}
