namespace Clinic.Domain;

public sealed record StatsAppointment(DateOnly Date, int Start, string ServiceId, int PriceCents, AppointmentStatus Status);

public sealed record DayCount(DateOnly Date, int Count);

public sealed record HourCount(int Hour, int Count);

public sealed record ServiceRevenue(string Id, string Name, long DoneCents, long ProjectedCents);

public sealed record WeekStats(
    DateOnly From, DateOnly To, int Bookings, int Cancellations, int NoShows, int DoneCount,
    double? NoShowRate, long RevenueDoneCents, long RevenueProjectedCents,
    IReadOnlyList<DayCount> Days, IReadOnlyList<HourCount> Hours, IReadOnlyList<ServiceRevenue> Services);

/// <summary>Weekly KPIs and chart series. Mirror of web/src/app/domain/stats.ts.</summary>
public static class StatsCalculator
{
    /// <summary>Monday–Sunday week containing today, or today − 7 for the previous week.</summary>
    public static (DateOnly From, DateOnly To) WeekRange(DateOnly today, bool lastWeek)
    {
        var b = lastWeek ? today.AddDays(-7) : today;
        var monday = b.AddDays(-(((int)b.DayOfWeek + 6) % 7));
        return (monday, monday.AddDays(6));
    }

    public static WeekStats Compute(IEnumerable<StatsAppointment> all, DateOnly from, DateOnly to)
    {
        var week = all.Where(a => a.Date >= from && a.Date <= to).ToList();
        var live = week.Where(a => a.Status != AppointmentStatus.Cancelled).ToList();
        var done = week.Where(a => a.Status == AppointmentStatus.Done).ToList();
        var noShows = week.Count(a => a.Status == AppointmentStatus.NoShow);
        var projected = week.Where(a => a.Status is AppointmentStatus.Done or AppointmentStatus.CheckedIn or AppointmentStatus.Confirmed).ToList();

        var days = Enumerable.Range(0, 7).Select(i => from.AddDays(i)).Select(d => new DayCount(d, live.Count(a => a.Date == d))).ToList();
        var hours = Enumerable.Range(8, 10).Select(h => new HourCount(h, live.Count(a => a.Start / 60 == h))).ToList();
        var services = Catalog.Services
            .Select(s => new ServiceRevenue(s.Id, s.Name,
                done.Where(a => a.ServiceId == s.Id).Sum(a => (long)a.PriceCents),
                projected.Where(a => a.ServiceId == s.Id).Sum(a => (long)a.PriceCents)))
            .Where(x => x.ProjectedCents > 0)
            .OrderByDescending(x => x.ProjectedCents).ThenBy(x => x.Name, StringComparer.Ordinal)
            .ToList();
        var denominator = done.Count + noShows;
        return new WeekStats(
            from, to, live.Count, week.Count - live.Count, noShows, done.Count,
            denominator == 0 ? null : (double)noShows / denominator,
            done.Sum(a => (long)a.PriceCents), projected.Sum(a => (long)a.PriceCents),
            days, hours, services);
    }
}
