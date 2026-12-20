using System.Globalization;
using Clinic.Api.Infrastructure;
using Clinic.Domain;
using Clinic.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using NpgsqlTypes;

namespace Clinic.Api.Features;

/// <summary>
/// Reminder queue + sending. The background job and "Send now"/"Retry" share one path:
/// claim (lease) → call the SMS provider outside any transaction → record the result.
/// On PostgreSQL the job claims rows with FOR UPDATE SKIP LOCKED, so several API instances never send twice.
/// </summary>
public sealed class ReminderService(ClinicDbContext db, ClinicClock clock, ISmsSender sms, WriteGate gate)
{
    private static readonly TimeSpan Lease = TimeSpan.FromMinutes(2);

    private sealed record Row(ReminderRecord R, AppointmentRecord A, ClientRecord C);

    /// <summary>Visible rows for a tab (pending reminders of cancelled visits are hidden), in the order the UI shows them.</summary>
    private async Task<List<Row>> RowsAsync(string tab, CancellationToken ct)
    {
        var q = from r in db.Reminders.AsNoTracking()
                join a in db.Appointments.AsNoTracking() on r.AppointmentId equals a.Id
                join c in db.Clients.AsNoTracking() on a.ClientId equals c.Id
                where !((r.Status == ReminderState.Pending || r.Status == ReminderState.Sending) && a.Status == AppointmentStatus.Cancelled)
                select new { r, a, c };
        q = tab switch
        {
            "failed" => q.Where(x => x.r.Status == ReminderState.Failed),
            "sent" => q.Where(x => x.r.Status == ReminderState.Sent),
            "all" => q,
            _ => q.Where(x => x.r.Status == ReminderState.Pending || x.r.Status == ReminderState.Sending),
        };
        var rows = (await q.ToListAsync(ct).ConfigureAwait(false)).Select(x => new Row(x.r, x.a, x.c)).ToList();
        static int Rank(Row x) => x.R.Status switch { ReminderState.Failed => 0, ReminderState.Pending or ReminderState.Sending => 1, _ => 2 };
        static DateTime Newest(Row x) => x.R.SentAt ?? x.R.AttemptedAt ?? x.R.ScheduledAt;
        return [.. rows.OrderBy(Rank)
            .ThenBy(x => Rank(x) == 1 ? x.R.ScheduledAt.Ticks : -Newest(x).Ticks)
            .ThenBy(x => Rank(x) == 1 ? x.R.Id : -x.R.Id)];
    }

    private ReminderDto ToDto(Row x)
    {
        var (r, a, c) = x;
        var now = clock.NowMinute;
        var ahead = ClinicCalendar.At(a.Date, a.StartMin) > now;
        var canSend = r.Status is ReminderState.Pending or ReminderState.Failed && a.Status != AppointmentStatus.Cancelled && ahead;
        string? note = canSend || r.Status is ReminderState.Sent or ReminderState.Sending ? null
            : a.Status == AppointmentStatus.Cancelled ? "Visit cancelled, nothing to send" : "Visit already started, too late to send";
        return new ReminderDto(
            r.Id, a.Id, c.Name(), c.Phone, a.Date.Iso(), ClinicCalendar.Hm(a.StartMin),
            Catalog.FindDoctor(a.DoctorId)!.ShortName, r.Status.ToString().ToLowerInvariant(), r.ScheduledAt.Stamp(), r.SentAt?.Stamp(),
            r.AttemptedAt?.Stamp(), r.Attempts, r.Error, r.MessageText ?? ReminderPolicy.Text(c.FirstName, a.ServiceId, a.DoctorId, a.Date, a.StartMin),
            canSend, note);
    }

    public async Task<Paged<ReminderDto>> ListAsync(string? status, int? page, int? pageSize, CancellationToken ct) =>
        Mapping.Page(await RowsAsync(status ?? "pending", ct).ConfigureAwait(false), page, pageSize, ToDto);

    public async Task<ReminderCountsDto> CountsAsync(CancellationToken ct)
    {
        var counts = await (from r in db.Reminders
                            join a in db.Appointments on r.AppointmentId equals a.Id
                            where !((r.Status == ReminderState.Pending || r.Status == ReminderState.Sending) && a.Status == AppointmentStatus.Cancelled)
                            group r by r.Status into g
                            select new { g.Key, Count = g.Count() }).ToListAsync(ct).ConfigureAwait(false);
        int Of(params ReminderState[] s) => counts.Where(x => s.Contains(x.Key)).Sum(x => x.Count);
        var pending = Of(ReminderState.Pending, ReminderState.Sending);
        var failed = Of(ReminderState.Failed);
        var sent = Of(ReminderState.Sent);
        return new ReminderCountsDto(pending, failed, sent, pending + failed + sent);
    }

    /// <summary>"Send now" / "Retry": synchronous through the same sender the job uses; the result is final (no auto-retry).</summary>
    public async Task<ReminderDto> SendNowAsync(CurrentUser user, int id, CancellationToken ct)
    {
        ClaimTicket ticket;
        await using (await gate.EnterAsync(db, ct).ConfigureAwait(false))
        {
            var x = (await RowsAsync("all", ct).ConfigureAwait(false)).FirstOrDefault(r => r.R.Id == id) ?? throw ApiProblemException.NotFound("Reminder", id);
            var dto = ToDto(x);
            if (!dto.CanSend) throw ApiProblemException.Field("reminder", "cannot_send", dto.Note ?? "This reminder was already sent.");
            // Conditional update = claim: only one request (or job run) can move it to "sending".
            var lockedUntil = clock.NowMinute + Lease;
            var claimed = await db.Reminders
                .Where(r => r.Id == id && (r.Status == ReminderState.Pending || r.Status == ReminderState.Failed))
                .ExecuteUpdateAsync(u => u.SetProperty(r => r.Status, ReminderState.Sending).SetProperty(r => r.LockedUntil, lockedUntil), ct)
                .ConfigureAwait(false);
            if (claimed == 0) throw ApiProblemException.Field("reminder", "cannot_send", "This reminder is already being sent.");
            ticket = Ticket(x);
        }
        await DeliverAsync(ticket, user.Actor(), manual: true, ct).ConfigureAwait(false);
        return ToDto((await RowsAsync("all", ct).ConfigureAwait(false)).First(r => r.R.Id == id));
    }

    /// <summary>One run of the job: claim up to <paramref name="batch"/> due reminders of confirmed, upcoming visits and send them.</summary>
    public async Task<int> DispatchDueAsync(int batch, CancellationToken ct)
    {
        var now = clock.NowMinute;
        var (today, nowMin) = (clock.Today, clock.NowMin);
        var lockedUntil = now + Lease;
        List<int> ids;
        if (db.IsPostgres())
        {
            // Clinic-local times are 'timestamp without time zone'; say so explicitly for raw SQL parameters.
            NpgsqlParameter Ts(string name, DateTime value) => new(name, NpgsqlDbType.Timestamp) { Value = value };
            var (pNow, pNow2, pLock) = (Ts("now", now), Ts("now2", now), Ts("locked", lockedUntil));
            ids = await db.Database.SqlQuery<int>($"""
                UPDATE reminders SET status = 'sending', locked_until = {pLock}
                WHERE id IN (
                    SELECT r.id FROM reminders r JOIN appointments a ON a.id = r.appointment_id
                    WHERE (r.status = 'pending' OR (r.status = 'sending' AND r.locked_until < {pNow}))
                      AND r.scheduled_at <= {pNow2} AND a.status = 'confirmed'
                      AND (a.date > {today} OR (a.date = {today} AND a.start_min > {nowMin}))
                    ORDER BY r.scheduled_at LIMIT {batch}
                    FOR UPDATE OF r SKIP LOCKED)
                RETURNING id AS "Value"
                """).ToListAsync(ct).ConfigureAwait(false);
        }
        else
        {
            await using var lease = await gate.EnterAsync(db, ct).ConfigureAwait(false);
            ids = await (from r in db.Reminders
                         join a in db.Appointments on r.AppointmentId equals a.Id
                         where (r.Status == ReminderState.Pending || (r.Status == ReminderState.Sending && r.LockedUntil < now))
                               && r.ScheduledAt <= now && a.Status == AppointmentStatus.Confirmed
                               && (a.Date > today || (a.Date == today && a.StartMin > nowMin))
                         orderby r.ScheduledAt
                         select r.Id).Take(batch).ToListAsync(ct).ConfigureAwait(false);
            await db.Reminders.Where(r => ids.Contains(r.Id))
                .ExecuteUpdateAsync(u => u.SetProperty(r => r.Status, ReminderState.Sending).SetProperty(r => r.LockedUntil, lockedUntil), ct).ConfigureAwait(false);
        }
        var rows = await (from r in db.Reminders.AsNoTracking()
                          join a in db.Appointments.AsNoTracking() on r.AppointmentId equals a.Id
                          join c in db.Clients.AsNoTracking() on a.ClientId equals c.Id
                          where ids.Contains(r.Id)
                          select new { r, a, c }).ToListAsync(ct).ConfigureAwait(false);
        foreach (var x in rows.OrderBy(x => x.r.ScheduledAt)) await DeliverAsync(Ticket(new Row(x.r, x.a, x.c)), null, manual: false, ct).ConfigureAwait(false);
        return rows.Count;
    }

    private sealed record ClaimTicket(int ReminderId, string Phone, string Text, string ClientName);

    private static ClaimTicket Ticket(Row x) =>
        new(x.R.Id, x.C.Phone, ReminderPolicy.Text(x.C.FirstName, x.A.ServiceId, x.A.DoctorId, x.A.Date, x.A.StartMin), x.C.Name());

    private async Task DeliverAsync(ClaimTicket c, AuditActor? actor, bool manual, CancellationToken ct)
    {
        SmsResult result;
        try { result = await sms.SendAsync(c.Phone, c.Text, ct).ConfigureAwait(false); }
        catch (Exception ex) when (ex is HttpRequestException or TimeoutException) { result = new SmsResult(false, null, "Provider unavailable", false); }

        // Record the outcome even if the request was aborted.
        var r = await db.Reminders.FirstAsync(x => x.Id == c.ReminderId, CancellationToken.None).ConfigureAwait(false);
        var now = clock.NowMinute;
        var id = r.Id.ToString(CultureInfo.InvariantCulture);
        r.Attempts++;
        r.AttemptedAt = now;
        r.LockedUntil = null;
        r.MessageText = c.Text;
        if (result.Success)
        {
            r.Status = ReminderState.Sent; r.SentAt = now; r.Error = null; r.ProviderMessageId = result.ProviderMessageId;
            AuditWriter.Append(db, clock, actor, manual ? "reminder.sent_manually" : "reminder.sent", "reminder", id, $"Reminder sent to {c.ClientName}");
        }
        else
        {
            r.Error = result.Error;
            var delay = manual ? null : ReminderPolicy.RetryDelayMinutes(r.Attempts, result.IsPermanent);
            if (delay is null)
            {
                r.Status = ReminderState.Failed;
                AuditWriter.Append(db, clock, actor, "reminder.failed", "reminder", id, $"Reminder to {c.ClientName} failed: {result.Error}");
            }
            else
            {
                r.Status = ReminderState.Pending;
                r.ScheduledAt = now.AddMinutes(delay.Value);
                AuditWriter.Append(db, clock, actor, "reminder.retry_scheduled", "reminder", id, $"Reminder to {c.ClientName} failed ({result.Error}); retry in {delay} min");
            }
        }
        await db.SaveChangesAsync(CancellationToken.None).ConfigureAwait(false);
    }
}
