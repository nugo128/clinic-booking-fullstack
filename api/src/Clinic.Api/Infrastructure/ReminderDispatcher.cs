using Clinic.Api.Features;

namespace Clinic.Api.Infrastructure;

public sealed class ReminderJobOptions
{
    public int PollSeconds { get; set; } = 30;
    public int BatchSize { get; set; } = 20;
    /// <summary>Off in tests, which call <see cref="ReminderDispatcher.TickAsync"/> themselves.</summary>
    public bool Enabled { get; set; } = true;
}

/// <summary>Background reminder job: every PollSeconds, send what is due. One failure never stops the loop.</summary>
public sealed partial class ReminderDispatcher(IServiceScopeFactory scopes, Microsoft.Extensions.Options.IOptions<ReminderJobOptions> options, TimeProvider time, ILogger<ReminderDispatcher> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.Enabled) return;
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(options.Value.PollSeconds), time);
        do
        {
            try
            {
                var sent = await TickAsync(stoppingToken).ConfigureAwait(false);
                if (sent > 0) LogDispatched(log, sent);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogTickFailed(log, ex);
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false));
    }

    public async Task<int> TickAsync(CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<ReminderService>().DispatchDueAsync(options.Value.BatchSize, ct).ConfigureAwait(false);
    }

    [LoggerMessage(2001, LogLevel.Information, "Reminder job processed {Count} reminder(s)")]
    private static partial void LogDispatched(ILogger logger, int count);

    [LoggerMessage(2002, LogLevel.Error, "Reminder job tick failed")]
    private static partial void LogTickFailed(ILogger logger, Exception ex);
}
