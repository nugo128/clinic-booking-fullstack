namespace Clinic.Domain;

public sealed record SampleClient(int Id, string FirstName, string LastName, string Phone, string Email, int BirthYear, DateOnly CreatedAt);

public sealed class SampleAppointment
{
    public int Id { get; set; }
    public required int ClientId { get; init; }
    public required string DoctorId { get; init; }
    public required string ServiceId { get; init; }
    public required DateOnly Date { get; init; }
    public required int Start { get; init; }
    public required int Duration { get; init; }
    public required int PriceCents { get; init; }
    public AppointmentStatus Status { get; set; } = AppointmentStatus.Confirmed;
    public string Notes { get; init; } = "";
    public int? ArrivedAt { get; set; }
    public required DateTime CreatedAt { get; init; }
}

public enum SampleReminderStatus { Pending, Sent, Failed }

public sealed record SampleReminder(
    int Id, int AppointmentId, SampleReminderStatus Status, DateTime ScheduledAt, int Attempts,
    DateTime? SentAt, DateTime? AttemptedAt, string? Error, string? MessageText);

public sealed record SampleData(IReadOnlyList<SampleClient> Clients, IReadOnlyList<SampleAppointment> Appointments, IReadOnlyList<SampleReminder> Reminders);

/// <summary>
/// Deterministic sample data: mulberry32(20261220), today − 14 … today + 7, shaped around "now".
/// Same random call order as web/src/app/domain/generator.ts, so the API and the browser demo show the same clinic.
/// </summary>
public static class SampleDataGenerator
{
    private static readonly string[] FirstNames = ["Olivia", "Liam", "Emma", "Noah", "Ava", "Ethan", "Sophia", "Mason", "Isabella", "Lucas", "Mia", "Logan",
        "Amelia", "Elijah", "Harper", "Aiden", "Evelyn", "Daniel", "Abigail", "Henry", "Emily", "Jackson", "Ella", "Sebastian",
        "Grace", "Mateo", "Chloé", "Leo", "Owen", "Nora", "Samuel", "Lily", "Gabriel", "Hannah", "Julian", "Aria", "Isaac",
        "Layla", "Wyatt", "Riley", "Ezra", "Stella", "Caleb", "Hazel", "Nathan", "Aurora", "Adrian", "Violet", "Andrés", "Lucía",
        "José", "Renée", "Kenji", "Priya", "Arjun", "Mei", "Wei", "Fatima", "Omar", "Amara", "Kwame", "Ingrid", "Björn", "Rosa",
        "Diego", "Naomi", "Theo", "Camila", "Marcus", "Elena", "Tomás", "Sara", "Malik", "Yuki", "Rachel", "Peter", "Linda",
        "Robert", "Susan", "David", "Karen", "Michael", "Patricia", "Thomas", "Margaret", "Hugo", "Iris", "Felix", "June"];

    private static readonly string[] LastNames = ["Nguyen", "Patel", "Kim", "Johnson", "Williams", "Brown", "Garcia", "Martinez", "Lee", "Walker", "Hall",
        "Young", "Allen", "King", "Wright", "Lopez", "Hill", "Scott", "Green", "Adams", "Baker", "Nelson", "Carter", "Mitchell",
        "Pérez", "Roberts", "Turner", "Phillips", "Campbell", "Parker", "Evans", "Edwards", "Collins", "Stewart", "Morris",
        "Rogers", "Reed", "Cook", "Morgan", "Bell", "Murphy", "Bailey", "Rivera", "Cooper", "Richardson", "Cox", "Howard",
        "Ward", "Torres", "Peterson", "Gray", "Ramírez", "Watson", "Haddad", "Kowalski", "Novak", "Sato", "Tanaka", "Okonkwo",
        "Fischer", "Schmidt", "Rossi", "Dubois", "Larsen", "Gonzalez", "Herrera", "Castillo", "Vargas", "Singh", "Shah",
        "O'Brien", "Sullivan", "Becker", "Hoffman", "Chen", "Ortiz", "Muñoz", "Nakamura", "Ibrahim", "Jensen", "Lindgren"];

    private static readonly string[] NoteTexts = ["Prefers morning calls", "Bring previous lab results", "Allergic to latex", "Interpreter requested (Spanish)",
        "Prefers text over calls", "Running a few minutes late — called ahead", "New insurance card on file",
        "Recheck blood pressure", "Uses a wheelchair — ground-floor room", "Wants the earliest slot next time",
        "Parent or guardian will attend", "Bring list of current medications"];

    /// <summary>mulberry32 PRNG, bit-for-bit the JavaScript version (uint arithmetic wraps like Math.imul).</summary>
    public sealed class Mulberry32(uint seed)
    {
        private uint _a = seed;

        public double Next()
        {
            unchecked
            {
                _a += 0x6D2B79F5;
                var t = (_a ^ (_a >> 15)) * (1 | _a);
                t = (t + ((t ^ (t >> 7)) * (61 | t))) ^ t;
                return (t ^ (t >> 14)) / 4294967296.0;
            }
        }
    }

    public static SampleData Generate(DateOnly today, int nowMin)
    {
        var rng = new Mulberry32(20261220);
        int RInt(int a, int b) => a + (int)Math.Floor(rng.Next() * (b - a + 1));
        T Pick<T>(IReadOnlyList<T> arr) => arr[(int)Math.Floor(rng.Next() * arr.Count)];
        List<T> Shuffle<T>(List<T> arr)
        {
            for (var i = arr.Count - 1; i > 0; i--)
            {
                var j = (int)Math.Floor(rng.Next() * (i + 1));
                (arr[i], arr[j]) = (arr[j], arr[i]);
            }
            return arr;
        }
        var thisYear = today.Year;

        // clients
        var phonePool = new List<string>();
        foreach (var ac in new[] { "415", "628", "510" })
        {
            for (var n = 101; n <= 199; n++) phonePool.Add($"({ac}) 555-0{n}");
        }
        Shuffle(phonePool);
        var usedPhones = new HashSet<string> { "(415) 555-0123" };
        string NextPhone()
        {
            string p;
            do { p = phonePool[^1]; phonePool.RemoveAt(phonePool.Count - 1); } while (usedPhones.Contains(p));
            usedPhones.Add(p);
            return p;
        }
        var names = new List<(string First, string Last)> { ("Jane", "Ortiz"), ("Zoë", "Chen"), ("Luis", "Muñoz") };
        var usedNames = names.Select(n => $"{n.First} {n.Last}").ToHashSet();
        while (names.Count < 120)
        {
            var f = Pick(FirstNames);
            var l = Pick(LastNames);
            if (usedNames.Add($"{f} {l}")) names.Add((f, l));
        }
        static string Slug(string x) => string.Concat(ClientRules.SearchKey(x).Where(c => c is >= 'a' and <= 'z'));
        var clients = new List<SampleClient>(names.Count);
        for (var i = 0; i < names.Count; i++)
        {
            var (first, last) = names[i];
            var child = i >= 3 && rng.Next() < 0.22;
            var birthYear = child ? RInt(thisYear - 16, thisYear - 2) : RInt(1944, thisYear - 20);
            var phone = i == 0 ? "(415) 555-0123" : i == 4 ? "(415) 555-01" : i == 57 ? "(510) 555-01" : NextPhone();
            var email = rng.Next() < 0.75
                ? $"{Slug(first)}.{Slug(last)}@example.com"
                : $"{Slug(first)[..1]}{Slug(last)}{RInt(1, 99)}@example.net";
            clients.Add(new SampleClient(i + 1, first, last, phone, email, birthYear, today.AddDays(-RInt(30, 900))));
        }
        var kids = clients.Where(c => c.BirthYear > thisYear - 18).ToList();
        var adults = clients.Where(c => c.BirthYear <= thisYear - 18).ToList();
        Func<SampleClient> Weighted(List<SampleClient> pool, int regulars, int weight)
        {
            var order = Shuffle(pool.ToList());
            var reg = order.Take(regulars).Select(c => c.Id).ToHashSet();
            reg.Add(1);
            reg.Add(5);
            var items = pool.Select(c => (Client: c, W: reg.Contains(c.Id) ? weight : 1)).ToList();
            var total = items.Sum(x => x.W);
            return () =>
            {
                var r = rng.Next() * total;
                foreach (var it in items)
                {
                    r -= it.W;
                    if (r < 0) return it.Client;
                }
                return items[^1].Client;
            };
        }
        var pickAdult = Weighted(adults, 15, 7);
        var pickKid = Weighted(kids.Count > 0 ? kids : adults, 5, 4);

        // appointments
        var appts = new List<SampleAppointment>();
        var clientDays = new HashSet<(int, DateOnly)>();
        (int Gap, int Weight)[] gaps = [(0, 45), (15, 30), (30, 15), (60, 10)];
        int PickGap()
        {
            var r = rng.Next() * 100;
            foreach (var (g, w) in gaps)
            {
                r -= w;
                if (r < 0) return g;
            }
            return 0;
        }
        for (var off = -14; off <= 7; off++)
        {
            var date = today.AddDays(off);
            var weekend = date.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday;
            var (open, close) = ClinicCalendar.HoursFor(date);
            var scale = off <= 0 ? 1 : 0.9 - ((off - 1) * (0.5 / 6));
            foreach (var doc in Catalog.Doctors)
            {
                var b = weekend ? RInt(3, 5) : RInt(7, 10);
                var target = Math.Max(1, (int)Math.Floor((b * scale) + 0.5)); // JS Math.round
                int t = open, count = 0, guard = 0;
                while (count < target && guard++ < 40)
                {
                    t += PickGap();
                    var svc = Catalog.FindService(Pick(doc.ServiceIds))!;
                    if (t + svc.DurationMin > close) break;
                    SampleClient? client = null;
                    for (var k = 0; k < 6; k++)
                    {
                        var c = doc.Id == "d2" ? pickKid() : pickAdult();
                        if (!clientDays.Contains((c.Id, date))) { client = c; break; }
                    }
                    if (client is not null)
                    {
                        clientDays.Add((client.Id, date));
                        var created = ClinicCalendar.At(date.AddDays(-RInt(1, 21)), RInt(32, 70) * 15);
                        appts.Add(new SampleAppointment
                        {
                            ClientId = client.Id, DoctorId = doc.Id, ServiceId = svc.Id, Date = date, Start = t,
                            Duration = svc.DurationMin, PriceCents = svc.PriceCents,
                            Notes = rng.Next() < 0.15 ? Pick(NoteTexts) : "", CreatedAt = created,
                        });
                        count++;
                    }
                    t += svc.DurationMin;
                }
            }
        }
        appts = [.. appts.OrderBy(a => a.Date).ThenBy(a => a.DoctorId, StringComparer.Ordinal).ThenBy(a => a.Start)];
        for (var i = 0; i < appts.Count; i++) appts[i].Id = i + 1;

        // statuses
        var todays = new List<SampleAppointment>();
        foreach (var a in appts)
        {
            if (a.Date < today)
            {
                var r = rng.Next();
                a.Status = r < 0.85 ? AppointmentStatus.Done : r < 0.91 ? AppointmentStatus.NoShow : AppointmentStatus.Cancelled;
                if (a.Status == AppointmentStatus.Done) a.ArrivedAt = a.Start - RInt(2, 12);
            }
            else if (a.Date > today)
            {
                a.Status = rng.Next() < 0.92 ? AppointmentStatus.Confirmed : AppointmentStatus.Cancelled;
            }
            else
            {
                todays.Add(a);
            }
        }
        todays = [.. todays.OrderBy(a => a.Start).ThenBy(a => a.DoctorId, StringComparer.Ordinal)];
        var ended = todays.Where(a => a.Start + a.Duration <= nowMin).ToList();
        var inProgress = todays.Where(a => a.Start <= nowMin && nowMin < a.Start + a.Duration).ToList();
        var later = todays.Where(a => a.Start > nowMin).ToList();
        foreach (var a in ended)
        {
            a.Status = rng.Next() < 0.06 ? AppointmentStatus.NoShow : AppointmentStatus.Done;
            if (a.Status == AppointmentStatus.Done) a.ArrivedAt = a.Start - RInt(2, 12);
        }
        if (ended.Count > 0 && !ended.Any(a => a.Status == AppointmentStatus.NoShow))
        {
            var a = ended[(int)Math.Floor(rng.Next() * ended.Count)];
            a.Status = AppointmentStatus.NoShow;
            a.ArrivedAt = null;
        }
        foreach (var a in inProgress)
        {
            a.Status = AppointmentStatus.CheckedIn;
            a.ArrivedAt = a.Start - 5;
        }
        foreach (var a in later) a.Status = AppointmentStatus.Confirmed;
        if (later.Count > 0 && later[0].Start <= nowMin + 30)
        {
            later[0].Status = AppointmentStatus.CheckedIn;
            later[0].ArrivedAt = Math.Max(0, Math.Min(later[0].Start - 5, nowMin - 3));
        }
        var cancelPool = later.Where(a => a.Status == AppointmentStatus.Confirmed).ToList();
        var cx = cancelPool.Count > 0 ? cancelPool : ended.Where(a => a.Status == AppointmentStatus.Done).ToList();
        if (cx.Count > 0)
        {
            var a = cx[(int)Math.Floor(rng.Next() * cx.Count)];
            a.Status = AppointmentStatus.Cancelled;
            a.ArrivedAt = null;
        }

        // reminders
        var byId = clients.ToDictionary(c => c.Id);
        var reminders = new List<SampleReminder>();
        var now = ClinicCalendar.At(today, nowMin);
        DateOnly from = today.AddDays(-3), to = today.AddDays(7);
        foreach (var a in appts)
        {
            if (a.Status == AppointmentStatus.Cancelled || a.Date < from || a.Date > to) continue;
            var client = byId[a.ClientId];
            var scheduledAt = ClinicCalendar.At(a.Date.AddDays(-1), a.Start);
            var id = reminders.Count + 1;
            if (scheduledAt > now)
            {
                reminders.Add(new SampleReminder(id, a.Id, SampleReminderStatus.Pending, scheduledAt, 0, null, null, null, null));
                continue;
            }
            var text = ReminderPolicy.Text(client.FirstName, a.ServiceId, a.DoctorId, a.Date, a.Start);
            var bad = ClientRules.DigitsOnly(client.Phone).Length < 10;
            if (bad || rng.Next() < 0.04)
            {
                reminders.Add(new SampleReminder(id, a.Id, SampleReminderStatus.Failed, scheduledAt, 1, null, scheduledAt,
                    bad ? "Invalid phone number" : "Carrier rejected message", text));
            }
            else
            {
                var sentAt = scheduledAt.AddMinutes(1);
                reminders.Add(new SampleReminder(id, a.Id, SampleReminderStatus.Sent, scheduledAt, 1, sentAt, sentAt, null, text));
            }
        }
        return new SampleData(clients, appts, reminders);
    }
}
