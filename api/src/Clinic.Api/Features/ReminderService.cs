using System.Globalization;
using Clinic.Api.Infrastructure;
using Clinic.Domain;
using Clinic.Infrastructure;

namespace Clinic.Api.Features;

/// <summary>
/// Reminder queue + sending. The background job and "Send now"/"Retry" share one path:
/// claim (lease) → call the SMS provider outside the lock → record the result in a new unit of work.
/// </summary>
public sealed class ReminderService(IClinicStore store, ClinicClock clock, ISmsSender sms)
{
    private static readonly TimeSpan Lease = TimeSpan.FromMinutes(2);

    private sealed record Row(ReminderRecord R, AppointmentRecord A, ClientRecord C);

    private static Dictionary<string, List<Row>> Grouped(ClinicData d)
    {
        var appts = d.Appointments.ToDictionary(a => a.Id);
        var clients = d.Clients.ToDictionary(c => c.Id);
        var rows = d.Reminders
            .Where(r => appts.ContainsKey(r.AppointmentId))
            .Select(r => new Row(r, appts[r.AppointmentId], clients[appts[r.AppointmentId].ClientId]))
            .Where(x => !(x.R.Status is ReminderState.Pending or ReminderState.Sending && x.A.Status == AppointmentStatus.Cancelled))
            .ToList();
        static DateTime Newest(Row x) => x.R.SentAt ?? x.R.AttemptedAt ?? x.R.ScheduledAt;
        var pending = rows.Where(x => x.R.Status is ReminderState.Pending or ReminderState.Sending).OrderBy(x => x.R.ScheduledAt).ThenBy(x => x.R.Id).ToList();
        var failed = rows.Where(x => x.R.Status == ReminderState.Failed).OrderByDescending(Newest).ThenByDescending(x => x.R.Id).ToList();
        var sent = rows.Where(x => x.R.Status == ReminderState.Sent).OrderByDescending(Newest).ThenByDescending(x => x.R.Id).ToList();
        return new() { ["pending"] = pending, ["failed"] = failed, ["sent"] = sent, ["all"] = [.. failed, .. pending, .. sent] };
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
            r.Id, a.Id, ClientRules.Name(c.FirstName, c.LastName), c.Phone, a.Date.Iso(), ClinicCalendar.Hm(a.StartMin),
            Catalog.FindDoctor(a.DoctorId)!.ShortName, r.Status.ToString().ToLowerInvariant(), r.ScheduledAt.Stamp(), r.SentAt?.Stamp(),
            r.AttemptedAt?.Stamp(), r.Attempts, r.Error, r.MessageText ?? ReminderPolicy.Text(c.FirstName, a.ServiceId, a.DoctorId, a.Date, a.StartMin),
            canSend, note);
    }

    public Task<Paged<ReminderDto>> ListAsync(string? status, int? page, int? pageSize, CancellationToken ct) =>
        store.ReadAsync(d =>
        {
            var g = Grouped(d);
            return Mapping.Page(g.TryGetValue(status ?? "pending", out var rows) ? rows : g["pending"], page, pageSize, ToDto);
        }, ct);

    public Task<ReminderCountsDto> CountsAsync(CancellationToken ct) =>
        store.ReadAsync(d =>
        {
            var g = Grouped(d);
            return new ReminderCountsDto(g["pending"].Count, g["failed"].Count, g["sent"].Count, g["all"].Count);
        }, ct);

    /// <summary>"Send now" / "Retry": synchronous through the same sender the job uses; the result is final (no auto-retry).</summary>
    public async Task<ReminderDto> SendNowAsync(CurrentUser user, int id, CancellationToken ct)
    {
        var claim = await store.WriteAsync(d =>
        {
            var x = Grouped(d)["all"].FirstOrDefault(r => r.R.Id == id) ?? throw ApiProblemException.NotFound("Reminder", id);
            var dto = ToDto(x);
            if (!dto.CanSend) throw ApiProblemException.Field("reminder", "cannot_send", dto.Note ?? "This reminder was already sent.");
            return Claim(x);
        }, ct).ConfigureAwait(false);
        await DeliverAsync(claim, user.Actor(), manual: true, ct).ConfigureAwait(false);
        return await store.ReadAsync(d => ToDto(Grouped(d)["all"].First(r => r.R.Id == id)), ct).ConfigureAwait(false);
    }

    /// <summary>One run of the job: claim up to <paramref name="batch"/> due reminders of confirmed, upcoming visits and send them.</summary>
    public async Task<int> DispatchDueAsync(int batch, CancellationToken ct)
    {
        var claims = await store.WriteAsync(d =>
        {
            var now = clock.NowMinute;
            var appts = d.Appointments.ToDictionary(a => a.Id);
            var clients = d.Clients.ToDictionary(c => c.Id);
            return d.Reminders
                .Where(r => (r.Status == ReminderState.Pending || (r.Status == ReminderState.Sending && r.LockedUntil < now)) && r.ScheduledAt <= now)
                .Select(r => (R: r, A: appts.GetValueOrDefault(r.AppointmentId)))
                .Where(x => x.A is { Status: AppointmentStatus.Confirmed } a && ClinicCalendar.At(a.Date, a.StartMin) > now)
                .OrderBy(x => x.R.ScheduledAt).Take(batch)
                .Select(x => Claim(new Row(x.R, x.A!, clients[x.A!.ClientId])))
                .ToList();
        }, ct).ConfigureAwait(false);
        foreach (var c in claims) await DeliverAsync(c, null, manual: false, ct).ConfigureAwait(false);
        return claims.Count;
    }

    private sealed record ClaimTicket(int ReminderId, string Phone, string Text, string ClientName);

    private ClaimTicket Claim(Row x)
    {
        x.R.Status = ReminderState.Sending;
        x.R.LockedUntil = clock.NowMinute + Lease;
        return new ClaimTicket(x.R.Id, x.C.Phone, ReminderPolicy.Text(x.C.FirstName, x.A.ServiceId, x.A.DoctorId, x.A.Date, x.A.StartMin),
            ClientRules.Name(x.C.FirstName, x.C.LastName));
    }

    private async Task DeliverAsync(ClaimTicket c, AuditActor? actor, bool manual, CancellationToken ct)
    {
        SmsResult result;
        try { result = await sms.SendAsync(c.Phone, c.Text, ct).ConfigureAwait(false); }
        catch (Exception ex) when (ex is HttpRequestException or TimeoutException) { result = new SmsResult(false, null, "Provider unavailable", false); }

        await store.WriteAsync(d =>
        {
            var r = d.Reminders.First(x => x.Id == c.ReminderId);
            var now = clock.NowMinute;
            var id = r.Id.ToString(CultureInfo.InvariantCulture);
            r.Attempts++;
            r.AttemptedAt = now;
            r.LockedUntil = null;
            r.MessageText = c.Text;
            if (result.Success)
            {
                r.Status = ReminderState.Sent; r.SentAt = now; r.Error = null; r.ProviderMessageId = result.ProviderMessageId;
                AuditWriter.Append(d, clock, actor, manual ? "reminder.sent_manually" : "reminder.sent", "reminder", id, $"Reminder sent to {c.ClientName}");
                return 0;
            }
            r.Error = result.Error;
            var delay = manual ? null : ReminderPolicy.RetryDelayMinutes(r.Attempts, result.IsPermanent);
            if (delay is null)
            {
                r.Status = ReminderState.Failed;
                AuditWriter.Append(d, clock, actor, "reminder.failed", "reminder", id, $"Reminder to {c.ClientName} failed: {result.Error}");
            }
            else
            {
                r.Status = ReminderState.Pending;
                r.ScheduledAt = now.AddMinutes(delay.Value);
                AuditWriter.Append(d, clock, actor, "reminder.retry_scheduled", "reminder", id, $"Reminder to {c.ClientName} failed ({result.Error}); retry in {delay} min");
            }
            return 0;
        }, CancellationToken.None).ConfigureAwait(false); // record the outcome even if the request was aborted
    }
}
