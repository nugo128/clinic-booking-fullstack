using System.Text.Json;

namespace Clinic.Domain.Tests;

/// <summary>Loads shared/rule-cases.json and the generator snapshot (the same files the Angular tests use).</summary>
internal static class SharedVectors
{
    private static readonly Lazy<JsonElement> Cases = new(() => Load("rule-cases.json"));
    private static readonly Lazy<JsonElement> Snapshot = new(() => Load("sample-data.2026-12-21T10-30.json"));

    public static JsonElement Root => Cases.Value;

    public static JsonElement SampleSnapshot => Snapshot.Value;

    public static RuleContext Context { get; } = BuildContext();

    private static JsonElement Load(string file)
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var path = Path.Combine(dir.FullName, "shared", file);
            if (File.Exists(path))
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(path));
                return doc.RootElement.Clone();
            }
        }
        throw new FileNotFoundException($"shared/{file} not found above {AppContext.BaseDirectory}");
    }

    private static RuleContext BuildContext()
    {
        var c = Root.GetProperty("context");
        var appts = c.GetProperty("appointments").EnumerateArray().Select(Appointment).ToList();
        var clients = c.GetProperty("clients").EnumerateArray()
            .Select(x => new RuleClient(x.GetProperty("id").GetInt32(), Str(x, "firstName")!, Str(x, "lastName")!, Str(x, "phone")!))
            .ToList();
        return new RuleContext(appts, clients, DateOnly.Parse(Str(c, "today")!, System.Globalization.CultureInfo.InvariantCulture), c.GetProperty("nowMin").GetInt32());
    }

    public static RuleAppointment Appointment(JsonElement x) => new(
        x.GetProperty("id").GetInt32(), x.GetProperty("clientId").GetInt32(), Str(x, "doctorId")!,
        DateOnly.ParseExact(Str(x, "date")!, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
        x.GetProperty("start").GetInt32(), x.GetProperty("duration").GetInt32(),
        AppointmentStatusNames.Parse(Str(x, "status")!));

    public static RuleAppointment AppointmentById(int id) => Context.Appointments.Single(a => a.Id == id);

    public static string? Str(JsonElement x, string name) =>
        x.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    public static int? Int(JsonElement x, string name) =>
        x.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt32() : null;

    public static JsonElement Find(string section, string key, string value) =>
        Root.GetProperty(section).EnumerateArray().Single(e => Str(e, key) == value);

    public static TheoryData<string> Names(string section, string key = "name")
    {
        var data = new TheoryData<string>();
        foreach (var e in Root.GetProperty(section).EnumerateArray()) data.Add(Str(e, key)!);
        return data;
    }

    public static BookingDraft Draft(JsonElement d)
    {
        NewClientDraft? nc = d.TryGetProperty("newClient", out var n) && n.ValueKind == JsonValueKind.Object
            ? new NewClientDraft(Str(n, "firstName"), Str(n, "lastName"), Str(n, "phone"))
            : null;
        return new BookingDraft(Int(d, "id"), Int(d, "clientId"), nc, Str(d, "serviceId"), Str(d, "doctorId"), Str(d, "date"), Str(d, "start"), Str(d, "notes"));
    }
}
