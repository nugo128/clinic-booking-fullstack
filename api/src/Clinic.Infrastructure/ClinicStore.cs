using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Clinic.Infrastructure;

/// <summary>
/// Unit-of-work access to clinic data. Every write runs alone (serialised), so "check overlap, then insert" is atomic —
/// the in-process equivalent of the PostgreSQL exclusion constraint used by the EF Core store.
/// </summary>
public interface IClinicStore
{
    Task<T> ReadAsync<T>(Func<ClinicData, T> query, CancellationToken ct = default);

    /// <summary>Runs <paramref name="change"/> exclusively and persists if it returns without throwing.</summary>
    Task<T> WriteAsync<T>(Func<ClinicData, T> change, CancellationToken ct = default);
}

public sealed class ClinicStoreOptions
{
    /// <summary>JSON file path; empty = memory only (tests).</summary>
    public string? DataFile { get; set; }
}

public sealed class JsonFileClinicStore : IClinicStore, IDisposable
{
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = false,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseLower) },
    };

    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly string? _file;
    private readonly ILogger<JsonFileClinicStore> _log;
    private ClinicData _data;

    public JsonFileClinicStore(IOptions<ClinicStoreOptions> options, ILogger<JsonFileClinicStore> log)
    {
        ArgumentNullException.ThrowIfNull(options);
        _file = string.IsNullOrWhiteSpace(options.Value.DataFile) ? null : Path.GetFullPath(options.Value.DataFile);
        _log = log;
        _data = Load();
    }

    private ClinicData Load()
    {
        if (_file is null || !File.Exists(_file)) return new ClinicData();
        try
        {
            return JsonSerializer.Deserialize<ClinicData>(File.ReadAllBytes(_file), Json) ?? new ClinicData();
        }
        catch (JsonException ex)
        {
            Log.DataFileUnreadable(_log, ex, _file);
            return new ClinicData();
        }
    }

    public async Task<T> ReadAsync<T>(Func<ClinicData, T> query, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try { return query(_data); }
        finally { _gate.Release(); }
    }

    public async Task<T> WriteAsync<T>(Func<ClinicData, T> change, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(change);
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            // Work on a copy so a rule failure halfway through leaves nothing behind (like a rolled-back transaction).
            var copy = Clone(_data);
            var result = change(copy);
            _data = copy;
            await SaveAsync(ct).ConfigureAwait(false);
            return result;
        }
        finally { _gate.Release(); }
    }

    private static ClinicData Clone(ClinicData d) =>
        JsonSerializer.Deserialize<ClinicData>(JsonSerializer.SerializeToUtf8Bytes(d, Json), Json)!;

    private async Task SaveAsync(CancellationToken ct)
    {
        if (_file is null) return;
        Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
        var tmp = _file + ".tmp";
        await File.WriteAllBytesAsync(tmp, JsonSerializer.SerializeToUtf8Bytes(_data, Json), ct).ConfigureAwait(false);
        File.Move(tmp, _file, overwrite: true); // atomic replace: a crash never leaves half a file
    }

    public void Dispose() => _gate.Dispose();
}
