namespace Clinic.Domain;

/// <summary>SMS reminder template, schedule and retry backoff. Mirror of web/src/app/domain/reminders.ts.</summary>
public static class ReminderPolicy
{
    /// <summary>Waits after a transient failure: the first try plus 3 retries, then the reminder is marked failed.</summary>
    public static IReadOnlyList<int> RetryDelaysMinutes { get; } = [1, 5, 15];

    public static int MaxAttempts => RetryDelaysMinutes.Count + 1;

    public static string Text(string firstName, string serviceId, string doctorId, DateOnly date, int start)
    {
        var what = Catalog.FindService(serviceId)?.SmsName ?? "appointment";
        var who = Catalog.FindDoctor(doctorId) is { } d ? $"Dr. {d.LastName}" : "your doctor";
        return $"Hi {firstName}, this is a reminder of your {what} with {who} on {ClinicFormat.DateShort(date)} at {ClinicFormat.Time(start)}. " +
               $"Reply C to confirm or call {Catalog.ClinicPhone}. Linden Street Clinic";
    }

    /// <summary>24 hours before the visit, but never earlier than now (clinic-local times).</summary>
    public static DateTime ScheduledAt(DateOnly date, int start, DateTime nowLocal)
    {
        var at = ClinicCalendar.At(date.AddDays(-1), start);
        return at > nowLocal ? at : nowLocal;
    }

    /// <summary>Minutes before the next try after <paramref name="attempts"/> failed tries, or null to mark it failed.</summary>
    public static int? RetryDelayMinutes(int attempts, bool permanent) =>
        permanent || attempts >= MaxAttempts ? null : RetryDelaysMinutes[Math.Max(0, attempts - 1)];
}
